import { useFocusEffect, useNavigation } from '@react-navigation/native';
import { useBottomTabBarHeight } from '@react-navigation/bottom-tabs';
import type { NativeStackNavigationProp } from '@react-navigation/native-stack';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import {
  AppState,
  Platform,
  View,
} from 'react-native';
import { Pressable } from '../components/Pressable';
import { usePullToRefresh } from '../components/PullRefreshControl';
import { ThemedTextInput } from '../components/ThemedTextInput';
import { TabScreenSafeArea } from '../components/TabScreenSafeArea';
import { ApiError } from '../api/ApiError';
import { isTermsRequiredError } from '../safety/termsGate';
import { useAuthenticatedApi } from '../api/useAuthenticatedApi';
import { CenteredEmptyState } from '../components/CenteredEmptyState';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { isDefinitiveLoadError, LoadFailureState } from '../components/LoadFailureState';
import { useAppToast } from '../components/AppToast';
import { useToastBottomAnchor } from '../components/useToastBottomAnchor';
import { SavedLinkRow } from '../components/SavedLinkRow';
import { LINK_CONTROLS_BOTTOM_GAP, savedLinkLayout } from '../components/savedLinkLayout';
import { SavedLinkGridCell, useSavedLinkGridCellStyle } from '../components/SavedLinkGridCard';
import { gridListKey, useSavedLinkColumns } from '../layout/responsiveGrid';
import { SavedLinkGridCardSkeleton, SavedLinkRowSkeleton } from '../components/SavedLinkSkeleton';
import {
  chunkIntoImageLines,
  SAVED_LINK_IMAGE_FIRST_PAGE_SKELETON_LINES,
  SAVED_LINK_IMAGE_NEXT_PAGE_SKELETON_LINES,
  SavedLinkImageRow,
  type SavedLinkImageSwipeActions,
  SavedLinkImageRowSkeleton,
} from '../components/SavedLinkImageTile';
import { ViewModeToggle } from '../components/ViewModeToggle';
import { NotificationBellButton } from '../notifications/NotificationBellButton';
import { SwipeableItemRow } from '../components/SwipeableItemRow';
import { closeOpenRow, subscribeRowOpened, useSwipeAwareScrollEnabled } from '../components/swipeableRowCoordinator';
import { SubscriptionExpiredNotice } from '../billing/SubscriptionExpiredNotice';
import { HintBanner } from '../hints/HintBanner';
import { useOneTimeHint } from '../hints/useOneTimeHint';
import { getSavedLinkSwipeActions, hasSavedLinkSwipeActions } from '../items/savedLinkSwipeActions';
import { SearchIcon } from '../icons/SearchIcon';
import { LinkIcon } from '../icons/LinkIcon';
import {
  deleteItem,
  getItemHistory,
  getItemHistoryCount,
  restoreItem,
  type ItemHistoryEntry,
} from '../items/api/itemsApi';
import { formatDateOnly } from '../items/dateOnly';
import { onItemListChanged } from '../items/itemListChanges';
import { shareItem } from '../items/shareItem';
import { useItemCardOpen } from '../items/useItemCardOpen';
import { useSavedLinkActions } from '../items/useSavedLinkActions';
import { useSavedLinkSelection } from '../items/useSavedLinkSelection';
import type { RootStackParamList } from '../navigation/RootStack';
import { isHttpUrl } from '../share/resolveIncomingShare';
import { parseCollectionShareUrl } from '../share/collectionShareUrl';
import { extractFirstHttpUrl } from '../share/sharedTextParser';
import { BRAND_PRIMARY, cardShadow, colors, ltrTextStyle, minTouchTarget, radii, spacing, themedStyles } from '../theme/tokens';
import { TOUR_TARGETS } from '../tour/tourGuides';
import { useTourTarget } from '../tour/tourTargets';
import { useViewModePreference } from '../settings/viewModePreference';
import { JupleBrandMark } from '../components/JupleBrandMark';
import { SCREEN_TITLE_ICON_SIZE } from '../components/ScreenTitle';
import { SectionHeaderRow } from '../components/SectionHeaderRow';
import { AnimatedFlatList, CollapsibleHeaderLayout } from '../components/CollapsibleHeaderLayout';
import { ClockIcon } from '../icons/ClockIcon';
import { isHandledSubscriptionRefusal } from '../billing/subscriptionRequired';
import { GridRowWidthProvider, useScreenGridRowWidth } from '../layout/gridRowWidth';

/** Image view's line of up to three links (see chunkIntoImageLines) - one row of the Home list. */
interface ImageLine {
  readonly lineKey: string;
  readonly items: readonly ItemHistoryEntry[];
}

function isImageLine(entry: ItemHistoryEntry | ImageLine): entry is ImageLine {
  return 'lineKey' in entry;
}

/** Links per request - a screenful or two; the rest of the day comes a page at a time. */
export const HOME_PAGE_SIZE = 25;
/** The server's page limit - a refresh never asks for more rows than this in one request. */
const MAX_PAGE_LIMIT = 100;
/** One resting height on both platforms - Android's touch target plus breathing room (iOS used to keep a taller 78pt from its
 * former multiline field). The icon, placeholder and magnifier are centered in it; font scaling can still grow the row.
 */
const URL_INPUT_MIN_HEIGHT = minTouchTarget + spacing.md;
/** Skeleton rows while the first page loads, and under the loaded rows while a next one does. */
export const HOME_FIRST_PAGE_SKELETON_ROWS = 6;
export const HOME_NEXT_PAGE_SKELETON_ROWS = 2;

/**
 * Today's window as the device sees it right now: from its own local midnight (as a UTC instant),
 * open-ended - the same "today" History's own 오늘 used to be decided by on the device, never a
 * server-stored timezone that can go stale (see GET items/history's fromUtc/toUtc).
 */
function todayWindowStartUtc(now: Date): string {
  return new Date(now.getFullYear(), now.getMonth(), now.getDate()).toISOString();
}

function getInboxErrorMessage(error: unknown, isSave: boolean, t: TFunction): string {
  // The subscription and Terms refusals are explained by their own screens; what was typed stays as it is.
  if (isHandledSubscriptionRefusal(error) || isTermsRequiredError(error)) {
    return '';
  }
  if (error instanceof ApiError) {
    if (error.kind === 'badRequest') {
      return t('inbox.errorBadRequest');
    }

    if (error.kind === 'forbidden') {
      return t('inbox.errorForbidden');
    }

    if (error.kind === 'conflict') {
      return t('errors.accountNotReady');
    }

    if (error.kind === 'unauthorized') {
      return t('errors.unauthorized');
    }
  }

  return isSave ? t('inbox.errorSaveFallback') : t('inbox.errorLoadFallback');
}

function getDeleteErrorMessage(error: unknown, t: TFunction): string {
  // The subscription and Terms refusals are explained by their own screens; what was typed stays as it is.
  if (isHandledSubscriptionRefusal(error) || isTermsRequiredError(error)) {
    return '';
  }
  if (error instanceof ApiError && error.kind === 'unauthorized') {
    return t('errors.unauthorized');
  }
  return t('inbox.errorDeleteFallback');
}

/** Share.share only ever rejects on a genuine native module failure - a user dismissing/canceling the sheet resolves normally, never here. */
function getShareErrorMessage(t: TFunction): string {
  return t('item.shareError');
}


/**
 * Home ("오늘 저장한 링크"): every URL the user saved today (SavedAtUtc, local calendar date),
 * regardless of current Inbox/Wishlist/Archived state - not a state-based triage view. A save that
 * is later moved to Wishlist or Archived stays visible here for the rest of the day, matching
 * History's own "오늘" section exactly (both derive from the same SavedAtUtc-local-date concept -
 * see GET /api/v1/items/history/date). Wishlist/Archive-moving actions are therefore not offered
 * from this screen; only viewing (tap -> ItemDetails), sharing, and deleting remain (share/delete
 * live behind a row swipe - see SwipeableItemRow - not as always-visible buttons).
 *
 * A day's worth of saves is unbounded: the server returns only today's window (from the device's
 * own local midnight - see todayWindowStartUtc), HOME_PAGE_SIZE links at a time, and the rest is
 * fetched via onEndReached/loadMore as the list scrolls, never all at once. The header count is the
 * whole day's exact total (GET items/history/count over the same window), not how many are loaded.
 * Returning to Home (e.g. from ItemDetails) reloads what was already shown in place - the same
 * number of rows - so edits appear without the list collapsing back to its first page.
 */
export function DailyInboxScreen() {
  const swipeScrollEnabled = useSwipeAwareScrollEnabled();
  const { t } = useTranslation();
  const inputTarget = useTourTarget(TOUR_TARGETS.homeInput, { radius: radii.lg });
  const checkTarget = useTourTarget(TOUR_TARGETS.homeCheck, { radius: radii.lg });
  const authenticatedRequest = useAuthenticatedApi();
  const navigation = useNavigation<NativeStackNavigationProp<RootStackParamList>>();
  const { showUndoToast } = useAppToast();
  const { viewMode, changeViewMode } = useViewModePreference('homeViewMode');
  // Responsive Grid: more columns on a wider window (phone: 2 cards / 3 image tiles, as always) - see layout/responsiveGrid.
  const columns = useSavedLinkColumns();
  // The grid's row width - the content width less this list's padding - for the cards and the fillers alike (see gridRowWidth).
  const gridRowWidth = useScreenGridRowWidth(styles.content);
  const gridCellStyle = useSavedLinkGridCellStyle(gridRowWidth);
  // AppToastHost renders above NavigationContainer (root coordinate space), so unlike a
  // screen-local Toast this needs the actual bottom tab bar height, not 0 - otherwise the Toast
  // sits under the tab bar, over the Android system navigation area.
  const tabBarHeight = useBottomTabBarHeight();
  useToastBottomAnchor(tabBarHeight);
  const [date, setDate] = useState<string | null>(null);
  // The window the shown rows (and their cursor) belong to - a next page never leaves it.
  const [windowStartUtc, setWindowStartUtc] = useState<string | null>(null);
  const [items, setItems] = useState<readonly ItemHistoryEntry[]>([]);
  // The whole day's exact total (null until known, or if only the count request failed).
  const [todayCount, setTodayCount] = useState<number | null>(null);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [url, setUrl] = useState('');
  const [isLoading, setIsLoading] = useState(true);
  const [isRefreshing, setIsRefreshing] = useState(false);
  const [isLoadingMore, setIsLoadingMore] = useState(false);
  // A failed LOAD of what Home lists (a centered state, offline or load failed) - never the result of an action (those are dialogs).
  const [error, setError] = useState<{ readonly cause: unknown; readonly message: string } | null>(null);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [actionInFlightItemId, setActionInFlightItemId] = useState<number | null>(null);
  // Delete confirmation is a declarative ConfirmDialog keyed off this - null means closed, an id
  // means the dialog is open for that item. Mirrors the old isDeleteConfirmationOpenRef guard: a
  // second delete tap while one is already open is a no-op instead of opening a second dialog.
  const [pendingDeleteItemId, setPendingDeleteItemId] = useState<number | null>(null);

  // Mirrors of the latest state/refs for use inside the Delete confirmation callbacks, which are
  // constructed once when the dialog opens and must not read stale values captured at that moment
  // - a delete can be re-attempted while the dialog is still on screen.
  const itemsRef = useRef(items);
  const actionInFlightItemIdRef = useRef(actionInFlightItemId);
  const isRefreshingRef = useRef(isRefreshing);
  // Guards onEndReached firing multiple times before state updates are visible to new calls.
  const loadingMoreRef = useRef(false);
  // Discards a stale in-flight initial/refresh load's result if a newer one has since started
  // (e.g. rapid focus changes), and lets the first focus use the full-screen spinner while later
  // focuses (such as returning from ItemDetails after an edit) use the lighter refresh indicator.
  const loadRequestIdRef = useRef(0);
  const hasLoadedOnceRef = useRef(false);
  // Guards a rapid double-tap of the Check button from pushing NewLinkReview twice - navigate()
  // alone isn't enough since two synchronous presses can both fire before React Navigation's own
  // state update makes the first one visible. Reset on every focus (below), so returning to Home
  // without saving (or after saving) never leaves the button stuck disabled.
  const isNavigatingToReviewRef = useRef(false);

  useEffect(() => {
    itemsRef.current = items;
  }, [items]);

  const dateRef = useRef(date);
  dateRef.current = date;

  useEffect(() => {
    actionInFlightItemIdRef.current = actionInFlightItemId;
  }, [actionInFlightItemId]);

  useEffect(() => {
    isRefreshingRef.current = isRefreshing;
  }, [isRefreshing]);

  const loadToday = useCallback(
    async (mode: 'initial' | 'refresh') => {
      const requestId = ++loadRequestIdRef.current;
      if (mode === 'refresh') {
        setIsRefreshing(true);
      } else {
        setIsLoading(true);
      }
      setError(null);

      try {
        // Recomputed on every load (not cached in state) so the app staying open across local
        // midnight picks up the new day on its next focus/refresh instead of continuing to show
        // yesterday's date. Always the device's own live local date, never the server's stored
        // TimeZoneId (which can go stale and silently exclude items that are unambiguously "today"
        // on the device right now).
        const now = new Date();
        const today = formatDateOnly(now);
        const fromUtc = todayWindowStartUtc(now);
        // A refresh of the same day reloads as many rows as are shown (in place); a new day starts over.
        const shown = today === dateRef.current ? itemsRef.current.length : 0;
        const limit = Math.min(Math.max(shown, HOME_PAGE_SIZE), MAX_PAGE_LIMIT);
        const [page, count] = await Promise.all([
          getItemHistory(authenticatedRequest, { limit, fromUtc }),
          // Best-effort: without it the header shows how many are loaded.
          getItemHistoryCount(authenticatedRequest, { fromUtc }).catch(() => null),
        ]);
        if (loadRequestIdRef.current !== requestId) {
          return;
        }
        setDate(today);
        setWindowStartUtc(fromUtc);
        setItems(page.items);
        setNextCursor(page.nextCursor);
        setTodayCount(count);
      } catch (caughtError) {
        if (loadRequestIdRef.current !== requestId) {
          return;
        }
        // Failure keeps whatever Home already shows - only the error text changes.
        setError({ cause: caughtError, message: getInboxErrorMessage(caughtError, false, t) });
      } finally {
        if (loadRequestIdRef.current === requestId) {
          hasLoadedOnceRef.current = true;
          setIsLoading(false);
          setIsRefreshing(false);
        }
      }
    },
    [authenticatedRequest, t],
  );

  const loadMore = useCallback((limit: number = HOME_PAGE_SIZE) => {
    if (loadingMoreRef.current || isLoading || isRefreshing || !nextCursor || !windowStartUtc) {
      return;
    }

    const requestId = loadRequestIdRef.current;
    loadingMoreRef.current = true;
    setIsLoadingMore(true);

    (async () => {
      try {
        const page = await getItemHistory(authenticatedRequest, { limit, cursor: nextCursor, fromUtc: windowStartUtc });
        if (loadRequestIdRef.current !== requestId) {
          return;
        }
        setItems(previousItems => {
          const seenIds = new Set(previousItems.map(item => item.id));
          const additionalItems = page.items.filter(item => !seenIds.has(item.id));
          return [...previousItems, ...additionalItems];
        });
        setNextCursor(page.nextCursor);
      } catch (caughtError) {
        if (loadRequestIdRef.current === requestId) {
          setError({ cause: caughtError, message: getInboxErrorMessage(caughtError, false, t) });
        }
      } finally {
        loadingMoreRef.current = false;
        setIsLoadingMore(false);
      }
    })();
  }, [authenticatedRequest, windowStartUtc, nextCursor, isLoading, isRefreshing, t]);

  // A link deleted / restored (Undo) from its Item Details sheet after this tab is already focused again.
  useEffect(() => onItemListChanged(() => loadToday('refresh')), [loadToday]);

  // Refetches every time the Home tab regains focus (including returning from ItemDetails after
  // an edit), matching the same focus-driven refresh already used for Wishlist/Archive.
  useFocusEffect(
    useCallback(() => {
      isNavigatingToReviewRef.current = false;
      loadToday(hasLoadedOnceRef.current ? 'refresh' : 'initial');
    }, [loadToday]),
  );

  // Refetches when the app itself comes back from the background/inactive (e.g. the user shared a
  // URL to Juple from another app, then switched back) - useFocusEffect alone only catches
  // in-app navigation, not the app being backgrounded while the Home tab stays focused. Only
  // fires on an actual background/inactive -> active transition (mirrors the same AppState
  // precedent in useIncomingShare.ts), never on initial mount, so it never duplicates the
  // useFocusEffect load above. loadToday's own request-generation guard (loadRequestIdRef)
  // already discards whichever of the two concurrent calls resolves second.
  const appStateRef = useRef(AppState.currentState);
  useEffect(() => {
    const subscription = AppState.addEventListener('change', nextAppState => {
      if (appStateRef.current?.match(/inactive|background/) && nextAppState === 'active') {
        loadToday('refresh');
      }
      appStateRef.current = nextAppState;
    });

    return () => subscription.remove();
  }, [loadToday]);

  /**
   * Home's Check button no longer saves anything itself - it only validates and hands the URL off
   * to NewLinkReviewScreen (the same review screen Incoming Share/Quick Save OFF already uses),
   * where the user actually reviews/edits the resolved metadata and taps Save. This used to call
   * saveInboxEntry immediately (title-less) and best-effort enrich it afterward, which meant a
   * slow/failed metadata resolve could leave a bare, title-less, image-less Item in History with
   * no chance to fix it before it was already saved - see this round's "Check 버튼을 눌러도 즉시
   * 저장하지 않는다" requirement. No Item is created here at all; NewLinkReview's own Save button
   * is now the only place a URL pasted into Home actually becomes an Item.
   */
  const openReview = () => {
    if (isNavigatingToReviewRef.current) {
      return;
    }

    const trimmedUrl = url.trim();
    if (!trimmedUrl) {
      return;
    }

    // A user pasting a share-copied clipboard value (e.g. "당근에서 이 글을 확인해보세요!
    // https://...") gets the exact same "description text discarded, URL alone kept" treatment
    // Incoming Share already applies (see sharedTextParser.ts's own remarks) - the same helper, so
    // Home/Incoming-Share/Quick-Save never disagree about what the "real" URL is. isHttpUrl(trimmedUrl)
    // already covers the common "already a bare URL" case for free (extractFirstHttpUrl only ever
    // needs to additionally handle text that ISN'T already a bare URL).
    const normalizedUrl = isHttpUrl(trimmedUrl) ? trimmedUrl : extractFirstHttpUrl(trimmedUrl);
    if (!normalizedUrl) {
      // Same message the server's own badRequest validation used to produce for this case -
      // checked client-side now since Check no longer calls the server at all.
      setSaveError(t('inbox.errorBadRequest'));
      return;
    }

    // A Juple Collection share link is never saved as an ordinary link: it opens the Collection (its public page,
    // where it can be joined / copied) instead.
    const sharedCollectionId = parseCollectionShareUrl(normalizedUrl);
    if (sharedCollectionId !== null) {
      isNavigatingToReviewRef.current = true;
      setSaveError(null);
      setUrl('');
      navigation.navigate('SharedCollection', { publicId: sharedCollectionId });
      return;
    }

    isNavigatingToReviewRef.current = true;
    setSaveError(null);
    setUrl('');
    // NewLinkReview's own url field is prefilled with the cleaned URL, not the raw pasted text -
    // this is where the user actually sees/confirms what will be saved (this round's explicit
    // "사용자가 실제 저장되는 값을 볼 수 있게 한다" requirement); Home's own input is cleared
    // immediately after, same as before, since the screen navigates away regardless.
    navigation.navigate('NewLinkReview', {
      url: normalizedUrl,
      initialTitle: null,
      preselectedCollectionId: null,
    });
  };

  const runDelete = async (itemId: number) => {
    if (
      actionInFlightItemIdRef.current !== null ||
      isRefreshingRef.current ||
      !itemsRef.current.some(entry => entry.id === itemId)
    ) {
      return;
    }

    setActionInFlightItemId(itemId);
    try {
      await deleteItem(authenticatedRequest, itemId);
      const deletedItem = itemsRef.current.find(item => item.id === itemId);
      setItems(previousItems => previousItems.filter(item => item.id !== itemId));
      if (deletedItem) {
        setTodayCount(previous => (previous === null ? previous : Math.max(0, previous - 1)));
        showUndoToast({ actionLabel: t('toast.undoAction'), message: t('toast.deleteSuccess'), noticeTitle: t('common.notice'), confirmLabel: t('common.confirm'), undoErrorMessage: t('toast.undoDeleteError'), onUndo: async () => {
          await restoreItem(authenticatedRequest, deletedItem.id);
          // A refresh that already brought it back (and counted it) needs nothing more.
          if (!itemsRef.current.some(item => item.id === deletedItem.id)) {
            setItems(previous => previous.some(item => item.id === deletedItem.id) ? previous : [deletedItem, ...previous]);
            setTodayCount(count => (count === null ? count : count + 1));
          }
        } });
      }
    } catch (caughtError) {
      setSaveError(getDeleteErrorMessage(caughtError, t));
    } finally {
      setActionInFlightItemId(null);
    }
  };

  const runShare = async (item: ItemHistoryEntry) => {
    if (item.isCollectionLocked) { return; }
    if (actionInFlightItemIdRef.current !== null || isRefreshingRef.current) {
      return;
    }

    setActionInFlightItemId(item.id);
    try {
      await shareItem(item.url, item.title);
    } catch {
      setSaveError(getShareErrorMessage(t));
    } finally {
      setActionInFlightItemId(null);
    }
  };

  const confirmDelete = (itemId: number) => {
    setPendingDeleteItemId(previous => previous ?? itemId);
  };
  const itemCardOpen = useItemCardOpen(
    (itemId, openContext) => navigation.navigate('ItemDetails', { itemId, openContext }),
    () => { loadToday('refresh'); },
  );
  // Long-press on a link card starts multi-selection (shared with History - see useSavedLinkSelection): the bottom bar then offers
  // 컬렉션 변경, 삭제 and 더보기 for the chosen links. The long-press is wired through a ref because the selection needs the card
  // wiring's openLink and the card wiring needs the selection's start.
  const startSelectionRef = useRef<(item: ItemHistoryEntry) => void>(() => undefined);
  const linkActions = useSavedLinkActions({ onLongPress: item => startSelectionRef.current(item as ItemHistoryEntry) });
  const linkSelection = useSavedLinkSelection({
    items,
    onEdit: item => { itemCardOpen.open(item).catch(() => undefined); },
    onOpenOriginal: item => { linkActions.openLink(item).catch(() => undefined); },
    onDeleted: ids => {
      const gone = new Set(ids);
      setItems(previous => previous.filter(entry => !gone.has(entry.id)));
      setTodayCount(previous => (previous === null ? previous : Math.max(0, previous - ids.length)));
    },
    onChanged: () => { loadToday('refresh'); },
    isLoading: isLoading || isRefreshing,
  });
  startSelectionRef.current = linkSelection.startSelection;
  const onImageLongPress = useCallback((item: ItemHistoryEntry) => startSelectionRef.current(item), []);

  // Always the server's own order - newest saved first (saved time, then id) - paging in as the list scrolls. There is no
  // other order to pick.
  const displayedItems = items;
  // The swipe hint: only where a swipeable row (List / Grid) is on screen and its swipe really reveals an action. One
  // completion key is shared with the Archive, and swiping any row is the taught gesture.
  const swipeHint = useOneTimeHint('savedLinkSwipe', viewMode !== 'image' && displayedItems.some(hasSavedLinkSwipeActions));
  const { markPerformed: markSwipePerformed } = swipeHint;
  useEffect(() => subscribeRowOpened(markSwipePerformed), [markSwipePerformed]);

  // Image view: the same loaded links as lines of three squares (one virtualized list, no nested lists).
  const imageLines = useMemo<readonly ImageLine[]>(
    () => (viewMode === 'image' ? chunkIntoImageLines(displayedItems, columns.image).map(items => ({ lineKey: `m:${items[0].id}`, items })) : []),
    [columns.image, displayedItems, viewMode],
  );
  // One stable open callback for every tile (the tiles are memoized).
  const itemCardOpenRef = useRef(itemCardOpen);
  itemCardOpenRef.current = itemCardOpen;
  const openItem = useCallback((item: ItemHistoryEntry) => { itemCardOpenRef.current.open(item).catch(() => undefined); }, []);
  // The image tiles' swipe (memoized tiles: one stable object, the handlers of the latest render behind it).
  const imageSwipeHandlersRef = useRef({ confirmDelete, runShare });
  imageSwipeHandlersRef.current = { confirmDelete, runShare };
  const imageSwipeActions = useMemo<SavedLinkImageSwipeActions>(() => ({
    onDelete: item => imageSwipeHandlersRef.current.confirmDelete(item.id),
    onShare: item => { imageSwipeHandlersRef.current.runShare(item).catch(() => undefined); },
  }), []);

  // Where links are about to appear - only while that request is actually on its way.
  const renderSkeletons = (count: number, testID: string) =>
    viewMode === 'image' ? (
      <View testID={testID}>
        {Array.from({ length: count === HOME_FIRST_PAGE_SKELETON_ROWS ? SAVED_LINK_IMAGE_FIRST_PAGE_SKELETON_LINES : SAVED_LINK_IMAGE_NEXT_PAGE_SKELETON_LINES }, (_, index) => (
          <SavedLinkImageRowSkeleton key={index} testID="home-skeleton" />
        ))}
      </View>
    ) : viewMode === 'grid' ? (
      <View style={styles.gridSkeletons} testID={testID}>
        {Array.from({ length: count }, (_, index) => (
          <View key={index} style={gridCellStyle}>
            <SavedLinkGridCardSkeleton testID="home-skeleton" />
          </View>
        ))}
      </View>
    ) : (
      <View testID={testID}>
        {Array.from({ length: count }, (_, index) => (
          <View key={index} style={[savedLinkLayout.card, styles.skeletonCard]}>
            <SavedLinkRowSkeleton testID="home-skeleton" />
          </View>
        ))}
      </View>
    );

  const pullToRefresh = usePullToRefresh(isRefreshing, () => {
    if (actionInFlightItemId !== null) {
      return;
    }
    loadToday('refresh');
  });
  return (
    <TabScreenSafeArea style={styles.safeArea}>
      {linkSelection.topBar}
      {/* Header: the logo + bell scroll away with the links; the URL field stays at the top. The 최근 저장 row with its List / Grid / Image
          switch is the list's first row, so it scrolls away too - no second switch is ever drawn beside the URL field. Changing the view
          mode re-creates the list at its top, so the header is reset with the same key - otherwise it would stay collapsed over a list
          that starts at 0 (the gap). */}
      <GridRowWidthProvider value={gridRowWidth}>
      <CollapsibleHeaderLayout
        collapsible={
          <View style={styles.collapsibleTop}>
            <View style={styles.brandRow}>
              <JupleBrandMark size="medium" />
              {/* 알림 - Home's top end, the one place it lives (not on every screen). */}
              <NotificationBellButton onPress={() => navigation.navigate('Notifications')} />
            </View>
          </View>
        }
        pinned={
          <View style={styles.pinnedInput}>
            <View style={styles.inputLine}>
              <View style={styles.inputFlex}>
                    <View {...inputTarget} style={styles.inputWrapper}>
                      <View pointerEvents="none" style={styles.inputIconContainer}>
                        <LinkIcon color={colors.textSecondary} size={18} />
                      </View>
                      <ThemedTextInput
                        autoCapitalize="none"
                        autoCorrect={false}
                        keyboardType="url"
                        // iOS: textAlign / writingDirection give the text a paragraph style whose default line break mode is word
                        // wrapping, and a UITextField that is not being edited draws by it - a long URL broke onto a second line once the
                        // keyboard closed. Tail truncation (UITextField's own resting behavior) keeps it on one line inside the field's
                        // width ('clip' drew past the field, under the magnifier); only the drawing is shortened, never the value.
                        lineBreakModeIOS="tail"
                        onChangeText={setUrl}
                        onSubmitEditing={openReview}
                        placeholder={t('inbox.urlPlaceholder')}
                        placeholderTextColor={colors.placeholder}
                        returnKeyType="go"
                        submitBehavior="blurAndSubmit"
                        style={[styles.input, url && ltrTextStyle]}
                        value={url}
                      />
                      <Pressable
                        {...checkTarget}
                        accessibilityLabel={t('common.save')}
                        accessibilityRole="button"
                        disabled={!url.trim()}
                        onPress={openReview}
                        style={styles.saveIconButton}
                      >
                        <SearchIcon color={BRAND_PRIMARY} size={20} />
                      </Pressable>
                    </View>
              </View>
            </View>
          </View>
        }
        resetKey={gridListKey(viewMode, viewMode === 'grid', columns.grid)}
        testID="home-fixed-header"
      >
        {list => (
            <AnimatedFlatList<ItemHistoryEntry | ImageLine>
              ref={list.listRef}
              onScroll={list.onScroll}
              scrollEventThrottle={list.scrollEventThrottle}
              key={gridListKey(viewMode, viewMode === 'grid', columns.grid)}
              contentContainerStyle={[styles.content, list.contentInset(displayedItems.length > 0 || imageLines.length > 0)]}
              extraData={linkSelection.selection}
              data={viewMode === 'image' ? imageLines : displayedItems}
              keyExtractor={entry => (isImageLine(entry) ? entry.lineKey : entry.id.toString())}
              numColumns={viewMode === 'grid' ? columns.grid : 1}
              initialNumToRender={10}
              maxToRenderPerBatch={10}
              windowSize={7}
              // Android: rows scrolled far away drop their native views (and images) entirely.
              removeClippedSubviews={Platform.OS === 'android'}
              onEndReached={() => loadMore()}
              onEndReachedThreshold={0.5}
              onScrollBeginDrag={closeOpenRow}
              scrollEnabled={swipeScrollEnabled}
              refreshControl={list.withRefreshOffset(pullToRefresh.refreshControl)}
              ListHeaderComponent={
                <View>
                  {/* One line: [clock] 최근 저장 count on the start side, the List / Grid / Image switch at the end edge. It is list content: it
                      scrolls away under the pinned URL field, and the pinned field then offers the switch itself. */}
                  <SectionHeaderRow
                    count={t('inbox.recentSavedCount', { count: todayCount ?? items.length })}
                    icon={ClockIcon}
                    iconSize={SCREEN_TITLE_ICON_SIZE}
                    style={styles.recentRow}
                    testID="home-view-controls"
                    title={t('inbox.recentSaved')}
                    trailing={<ViewModeToggle onChange={changeViewMode} showImage value={viewMode} />}
                  />
                  <SubscriptionExpiredNotice />
                  {error && items.length > 0 ? (
                    // Rows are shown (a refresh or the next page failed): the failure sits above them, with a retry.
                    <LoadFailureState compact error={error.cause} notice={isDefinitiveLoadError(error.cause) ? error.message : null} onRetry={() => { loadToday('refresh'); }} testID="home-load-error" />
                  ) : null}
                  {swipeHint.isVisible ? <HintBanner message={t('hints.savedLinkSwipe')} onDismiss={swipeHint.dismiss} testID="home-swipe-hint" /> : null}
                </View>
              }
              ListEmptyComponent={
                error ? (
                  <LoadFailureState error={error.cause} notice={isDefinitiveLoadError(error.cause) ? error.message : null} onRetry={() => { loadToday('initial'); }} testID="home-load-error" />
                ) : isLoading ? renderSkeletons(HOME_FIRST_PAGE_SKELETON_ROWS, 'home-first-page-loading') : <CenteredEmptyState message={t('inbox.empty')} />
              }
              renderItem={({ item, index }) => isImageLine(item) ? (
                <SavedLinkImageRow items={item.items} onLongPress={onImageLongPress} onPress={openItem} selection={linkSelection.imageSelection} swipeActions={imageSwipeActions} swipeDisabled={actionInFlightItemId !== null || isRefreshing} testID={`home-image-line-${item.lineKey}`} />
              ) : viewMode === 'grid' ? (
                <SavedLinkGridCell
                  column={index % columns.grid}
                  disabled={actionInFlightItemId !== null || isRefreshing}
                  isActionInFlight={actionInFlightItemId === item.id}
                  item={item}
                  {...linkActions.menuProps(item)}
                  {...linkActions.originalLinkProps(item)}
                  onDelete={() => confirmDelete(item.id)}
                  onPress={() => { itemCardOpen.open(item).catch(() => undefined); }}
                  onShare={getSavedLinkSwipeActions(item).share ? () => runShare(item) : undefined}
                  selection={linkSelection.rowSelection(item)}
                  preferEffectiveThumbnail
                />
              ) : (
                <SwipeableItemRow
                  containerStyle={savedLinkLayout.card}
                  disabled={actionInFlightItemId !== null || isRefreshing}
                  {...linkActions.menuProps(item)}
                  onOpenOriginal={linkActions.originalLinkProps(item).onOpenOriginal}
                  onDelete={() => confirmDelete(item.id)}
                  onPress={() => { itemCardOpen.open(item).catch(() => undefined); }}
                  onShare={getSavedLinkSwipeActions(item).share ? () => runShare(item) : undefined}
                  selection={linkSelection.rowSelection(item)}
                >
                  <SavedLinkRow
                    isActionInFlight={actionInFlightItemId === item.id}
                    item={item}
                    {...linkActions.originalLinkProps(item)}
                    preferEffectiveThumbnail
                  />
                </SwipeableItemRow>
              )}
              ListFooterComponent={isLoadingMore ? renderSkeletons(HOME_NEXT_PAGE_SKELETON_ROWS, 'home-next-page-loading') : undefined}
            />
        )}
      </CollapsibleHeaderLayout>
      </GridRowWidthProvider>
      {itemCardOpen.dialog}
      {linkActions.element}
      {linkSelection.element}
      {saveError !== null && (
        <ConfirmDialog
          visible
          title={t('common.notice')}
          message={saveError}
          confirmLabel={t('common.confirm')}
          onConfirm={() => setSaveError(null)}
          destructive={false}
        />
      )}
      <ConfirmDialog
        cancelLabel={t('common.cancel')}
        confirmLabel={t('common.delete')}
        message={t('inbox.deleteConfirmMessage')}
        onCancel={() => setPendingDeleteItemId(null)}
        onConfirm={() => {
          const itemId = pendingDeleteItemId;
          setPendingDeleteItemId(null);
          if (itemId !== null) {
            runDelete(itemId);
          }
        }}
        title={t('inbox.deleteConfirmTitle')}
        visible={pendingDeleteItemId !== null}
      />
    </TabScreenSafeArea>
  );
}

const styles = themedStyles(() => ({
  safeArea: {
    backgroundColor: colors.background,
    flex: 1,
  },
  // This screen sits inside a bottom-tab navigator, whose scene container is already sized to
  // exclude the real, non-overlay Juple tab bar (which itself already pads for the system nav/
  // gesture-area inset - see @react-navigation/bottom-tabs' BottomTabView/BottomTabBar). So this
  // FlatList's own viewport already ends exactly above the tab bar - no tabBarHeight or
  // insets.bottom belongs here too, or the last card gets an extra, empty tab-bar-sized gap below
  // it. `padding.xl` (24) bottom is just ordinary breathing room, the same as every other side.
  collapsibleTop: { paddingHorizontal: spacing.xl, paddingTop: spacing.xl },
  // The pinned URL field: 8dp above (the same as the search field of 보관함 / 컬렉션) and 8dp below; the 최근 저장 row adds 16dp on top.
  pinnedInput: { paddingBottom: spacing.sm, paddingHorizontal: spacing.xl, paddingTop: spacing.sm },
  inputLine: { alignItems: 'center', columnGap: spacing.sm, flexDirection: 'row' },
  inputFlex: { flex: 1, minWidth: 0 },
  recentRow: { marginBottom: LINK_CONTROLS_BOTTOM_GAP, marginTop: spacing.lg },
  content: {
    flexGrow: 1,
    paddingBottom: spacing.xl,
    paddingHorizontal: spacing.xl,
  },
  brandRow: {
    alignItems: 'center',
    flexDirection: 'row',
    justifyContent: 'space-between',
    // 20dp + the pinned field's 8dp top padding = the gap the screen always had between the logo and the field.
    marginBottom: spacing.xl - spacing.xs,
  },
  inputWrapper: {
    alignItems: 'center',
    backgroundColor: colors.surface,
    borderColor: colors.inputBorder,
    borderRadius: radii.lg,
    borderWidth: 1,
    direction: 'ltr',
    flexDirection: 'row',
    minHeight: URL_INPUT_MIN_HEIGHT,
    paddingStart: spacing.md,
    ...cardShadow,
  },
  inputIconContainer: {
    alignItems: 'center',
    flexShrink: 0,
    justifyContent: 'center',
    marginEnd: spacing.sm,
    width: 18,
  },
  input: {
    color: colors.textPrimary,
    flex: 1,
    fontSize: 15,
    includeFontPadding: false,
    minHeight: URL_INPUT_MIN_HEIGHT - 2,
    // Keep long URLs inside their own column. The native single-line field scrolls horizontally,
    // and centers both the placeholder and scaled text without a fixed line height or iOS insets.
    minWidth: 0,
    paddingHorizontal: 0,
    paddingVertical: 0,
    textAlign: 'left',
    textAlignVertical: 'center',
  },
  // The field's own end corners (its radius inside the 1pt border): the button's press layer follows the field's rounded edge
  // instead of a square patch past it. The wrapper cannot clip (overflow hidden would drop its iOS shadow).
  saveIconButton: {
    alignItems: 'center',
    alignSelf: 'stretch',
    borderBottomEndRadius: radii.lg - 1,
    borderTopEndRadius: radii.lg - 1,
    flexShrink: 0,
    justifyContent: 'center',
    minHeight: minTouchTarget,
    width: minTouchTarget,
  },
  error: {
    color: colors.dangerText,
    fontSize: 14,
    marginTop: spacing.md,
  },
  skeletonCard: { overflow: 'hidden' },
  gridSkeletons: { flexDirection: 'row', flexWrap: 'wrap' },
}));
