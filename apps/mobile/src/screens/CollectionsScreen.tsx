import { subscribeJoinRequestWithdrawn } from '../collections/joinRequestChanges';
import { useFocusEffect, useNavigation, useRoute } from '@react-navigation/native';
import { useBottomTabBarHeight, type BottomTabNavigationProp } from '@react-navigation/bottom-tabs';
import type { CompositeNavigationProp } from '@react-navigation/native';
import type { NativeStackNavigationProp } from '@react-navigation/native-stack';
import type { RouteProp } from '@react-navigation/native';
import { useCallback, useEffect, useRef, useState, type ComponentRef } from 'react';
import { useMobileAttention, useAttentionSnapshot } from '../attention/attentionContext';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import {
  ActivityIndicator,
  BackHandler,
  Keyboard,
  Linking,
  Platform,
  useWindowDimensions,
  Text,
  View,
} from 'react-native';
import { Pressable } from '../components/Pressable';
import { usePullToRefresh } from '../components/PullRefreshControl';
import { TabScreenSafeArea } from '../components/TabScreenSafeArea';
import { ApiError } from '../api/ApiError';
import { useAuthenticatedApi } from '../api/useAuthenticatedApi';
import { reconcileCollectionShortcuts } from '../categories/collectionShortcutSync';
import {
  cancelMyJoinRequest,
  createCollection,
  getCollections,
  listMyJoinRequests,
  setCollectionFavorite,
  type Collection,
  type CollectionListScope,
  type MyJoinRequest,
} from '../collections/api/collectionsApi';
import { getReceivedCollectionInvitations, type ReceivedCollectionInvitation } from '../collections/api/collaborationApi';
import { isCollaborative, isCollectionLocked } from '../collections/collectionAccess';
import { useCollectionSelection } from '../collections/useCollectionSelection';
import { SelectionImageFrame, SelectionTouchLayer } from '../selection/SelectionOverlay';
import { SubscriptionExpiredNotice } from '../billing/SubscriptionExpiredNotice';
import { HintBanner } from '../hints/HintBanner';
import { useOneTimeHint } from '../hints/useOneTimeHint';
import { collectionShortcutService } from '../shortcuts/CollectionShortcutService';
import { ReceivedInvitationsSheet } from '../collections/ReceivedInvitationsSheet';
import { useLiveRefresh } from '../push/useLiveRefresh';
import { formatBadgeCount } from '../components/badgeCount';
import { CountBadge } from '../components/CountBadge';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { LoadFailureState } from '../components/LoadFailureState';
import { subscribeCollectionNewLinksRead } from '../notifications/notificationState';
import { CollectionStatusBadges } from '../collections/CollectionStatusBadges';
import { CategoryEditorDialog } from '../collections/CategoryEditorDialog';
import { CategoryIconTile } from '../collections/CategoryIconTile';
import { shareEntryTileKey } from '../collections/shareEntryTileKey';
import { CollectionCardSkeleton } from '../collections/CollectionCardSkeleton';
import { applyCollectionIconImageChange, getIconImageSaveErrorMessage, type CollectionIconImageChange } from '../collections/collectionIconImage';
import { useToastBottomAnchor } from '../components/useToastBottomAnchor';
import { ViewModeToggle } from '../components/ViewModeToggle';
import { AddIconButton } from '../components/AddIconButton';
import { AnimatedFlatList, CollapsibleHeaderLayout } from '../components/CollapsibleHeaderLayout';
import { useViewModePreference, type CollectionViewMode } from '../settings/viewModePreference';
import { DEFAULT_COLLECTION_COLOR, type CollectionColorValue } from '../collections/collectionColors';
import { DEFAULT_COLLECTION_ICON, type CollectionIconKey } from '../collections/collectionIcons';
import { CollectionNameLabel } from '../collections/CollectionNameLabel';
import { PendingActionRow } from '../components/PendingActionRow';
import { FavoriteStar, useStarTap } from '../components/FavoriteStar';
import type { MainTabParamList } from '../navigation/MainTabs';
import type { RootStackParamList } from '../navigation/RootStack';
import type { CollectionsStackParamList } from '../navigation/CollectionsStack';
import { cardShadow, collectionFilterColors, colors, minTouchTarget, radii, spacing, themedStyles } from '../theme/tokens';
import { TOUR_TARGETS } from '../tour/tourGuides';
import { useTourTarget } from '../tour/tourTargets';
import { gridListKey, useCollectionLargeColumns, useCollectionTileColumns } from '../layout/responsiveGrid';
import { CollectionParticipantStrip } from '../collections/CollectionParticipantStrip';
import type { SelfParticipant } from '../collections/participantsWithSelf';
import { getMyProfile, type UserProfile } from '../api/profileApi';
import { COLLECTION_LARGE_PEOPLE, COLLECTION_LARGE_PICTURE_RADIUS, collectionLargeCardStyles, collectionLargeCellPadding, collectionLargePictureSize } from '../collections/collectionLargeCard';
import { useLayoutWindow } from '../layout/safeAreaSides';
import { SearchField } from '../components/SearchField';
import { useAppToast } from '../components/AppToast';
import { isHttpUrl } from '../share/resolveIncomingShare';
import { CollectionSuggestionPanel } from '../collections/CollectionSuggestionPanel';
import { getSuggestionOverlayFrame, type SuggestionOverlayFrame } from '../collections/suggestionOverlay';
import { suggestionRows, type CollectionSuggestionRow } from '../collections/collectionSuggestions';
import { useCollectionSuggestions } from '../collections/useCollectionSuggestions';
import { normalizeCollectionSearch } from '../collections/collectionSearch';
import { ScreenTitle } from '../components/ScreenTitle';
import { screenIcons } from '../navigation/screenIcons';
import { isHandledSubscriptionRefusal } from '../billing/subscriptionRequired';
import { gridCellBasis, GridRowWidthProvider, useGridRowWidth, useScreenGridRowWidth } from '../layout/gridRowWidth';

// The Grid's columns are responsive (4 on a phone, as always - more on a tablet): see useCollectionTileColumns.

/** Collections per request - a few screenfuls of cards (the grid shows a row of tiles per screen width). */
export const COLLECTIONS_PAGE_SIZE = 24;
const PAGE_LIMIT = COLLECTIONS_PAGE_SIZE;
/** Typing has to pause this long before the list is read for the term. */
const SEARCH_DEBOUNCE_MS = 250;
/** The server's page limit - a refresh never asks for more cards than this in one request. */
const MAX_PAGE_LIMIT = 100;
/** Skeleton cards while a filter's first page loads, and under the cards while a next one does. */
const FIRST_PAGE_SKELETON_GRID_ROWS = 3;
const FIRST_PAGE_SKELETON_LIST_ROWS = 6;
const NEXT_PAGE_SKELETON_LIST_ROWS = 2;

/**
 * The four top-level Categories filters, all at the same level. Each is one server-side list scope
 * (see getCollections' scope) - owned vs shared is decided by the server's accessRole, never by
 * comparing ids here, and "all"/"favorites" are paged by the server as one list, never merged here.
 * 공유 컬렉션 ("shared") also lists the caller's own Collections while they are shared (members or
 * an active 모든 사용자 link) - the same row as under 내 컬렉션, never a copy: each filter keeps its
 * own list, so a Collection appears at most once per filter.
 */
type CategoryFilter = CollectionListScope;

const FILTERS: readonly CategoryFilter[] = ['all', 'favorites', 'owned', 'shared'];

/**
 * The four filters as a 2x2 grid - all at the same level, never nested. 내 승인 대기 is not a filter: a
 * full-width row under them that only shows while something waits and opens a popup of those links.
 */
const FILTER_ROWS: readonly (readonly CategoryFilter[])[] = [
  ['favorites', 'all'],
  ['owned', 'shared'],
];

/** Opening the screen lands on 즐겨찾기; a filter the user picks then stays for this screen's life. */
const DEFAULT_FILTER: CategoryFilter = 'favorites';

const FILTER_LABEL_KEYS: Record<CategoryFilter, string> = {
  all: 'collections.filterAll',
  favorites: 'collections.favoritesTitle',
  owned: 'collections.myCategoriesTab',
  shared: 'collections.sharedCategoriesTab',
};

const FILTER_EMPTY_KEYS: Record<CategoryFilter, string> = {
  all: 'collections.allCollectionsEmpty',
  favorites: 'collections.favoritesEmpty',
  owned: 'collections.allCollectionsEmpty',
  shared: 'collections.sharedEmpty',
};

interface FilterListState {
  readonly items: readonly Collection[];
  readonly nextCursor: string | null;
  /** False until this filter has loaded at least once since it was last invalidated. */
  readonly isLoaded: boolean;
}

const EMPTY_LIST: FilterListState = { items: [], nextCursor: null, isLoaded: false };

function getListErrorMessage(error: unknown, t: TFunction): string {
  if (isHandledSubscriptionRefusal(error)) {
    return '';
  }
  if (error instanceof ApiError && error.kind === 'unauthorized') {
    return t('errors.unauthorized');
  }
  return t('collections.errorListFallback');
}

function getFavoriteToggleErrorMessage(error: unknown, t: TFunction): string {
  if (isHandledSubscriptionRefusal(error)) {
    return '';
  }
  if (error instanceof ApiError && error.kind === 'unauthorized') {
    return t('errors.unauthorized');
  }
  return t('collections.errorFavoriteToggleFallback');
}

function getCreateErrorMessage(error: unknown, t: TFunction): string {
  if (isHandledSubscriptionRefusal(error)) {
    return '';
  }
  if (error instanceof ApiError) {
    if (error.kind === 'conflict') {
      return t('collections.errorNameConflict');
    }
    if (error.kind === 'badRequest') {
      return t('collections.errorNameInvalid');
    }
    if (error.kind === 'unauthorized') {
      return t('errors.unauthorized');
    }
  }
  return t('collections.errorCreateFallback');
}

/** Mirrors the backend's CollectionNameNormalizer: trim, required, 100-character limit. */
function getNameValidationError(name: string, t: TFunction): string | null {
  const trimmedName = name.trim();
  if (!trimmedName) {
    return t('collections.errorNameRequired');
  }
  if (trimmedName.length > 100) {
    return t('collections.errorNameTooLong');
  }
  return null;
}

/**
 * 카테고리 (user-facing label; backend/API still uses "Collection"): user-named buckets of saved
 * URLs (see collectionsApi.ts). The Item list inside a Collection lives on CollectionDetailsScreen;
 * this screen lists/creates Collections under four same-level filters - 즐겨찾기 (default), 전체,
 * 내 컬렉션, 공유 컬렉션 - each its own server-scoped, cursor-paginated list. 공유 카테고리 also
 * carries the 공유 요청 entry: collaboration invitations other Owners sent to this user.
 */
export function CollectionsScreen() {
  const { t } = useTranslation();
  const viewModeTarget = useTourTarget(TOUR_TARGETS.collectionsViewMode, { radius: radii.md });
  const createTarget = useTourTarget(TOUR_TARGETS.collectionsCreate, { radius: radii.md + 4 });
  // The list is the first screen of the 컬렉션 tab's own stack (a Collection opens on top of it, under the tab bar); every other
  // screen it opens is a root screen.
  const navigation = useNavigation<CompositeNavigationProp<
    NativeStackNavigationProp<CollectionsStackParamList, 'CollectionsHome'>,
    CompositeNavigationProp<BottomTabNavigationProp<MainTabParamList, 'Collections'>, NativeStackNavigationProp<RootStackParamList>>
  >>();
  const route = useRoute<RouteProp<CollectionsStackParamList, 'CollectionsHome'>>();
  const authenticatedRequest = useAuthenticatedApi();
  // This screen never shows a Toast itself, but the Collection Delete Undo toast (shown from
  // CollectionDetailsScreen just before it navigates back here) stays alive across that
  // navigation - it must reposition to this tab's own anchor (the actual tab bar height, same as
  // Home/History) rather than keep CollectionDetails' safe-area-only offset. AppToastHost renders
  // above NavigationContainer (root coordinate space), so 0 would put it under the tab bar, over
  // the Android system navigation area.
  const tabBarHeight = useBottomTabBarHeight();
  useToastBottomAnchor(tabBarHeight);
  const { viewMode, changeViewMode } = useViewModePreference('categoryViewMode', 'grid');
  // The signed-in person's profile, read at most ONCE per visit of this screen and shared by everything here that needs it (the large
  // cards' people row and the long-press hint's person key): the first caller starts the existing profile read, later callers get the
  // same request or its answer. Forgotten when the screen loses focus (the next visit reads again - the usual refresh), and it lives
  // only in this screen instance, which is unmounted on sign-out, so another account never sees it. A failed read stays failed for the
  // visit (no retry loop); both users just go without it.
  const profileReadRef = useRef<Promise<UserProfile> | null>(null);
  const readMyProfile = useCallback(() => {
    profileReadRef.current ??= getMyProfile(authenticatedRequest);
    return profileReadRef.current;
  }, [authenticatedRequest]);
  useFocusEffect(
    useCallback(() => () => {
      profileReadRef.current = null;
    }, []),
  );
  // The large cards draw the signed-in person among a shared Collection's people (as the Web does), from that one read - never per
  // Collection; without it only the others are drawn.
  const [selfProfile, setSelfProfile] = useState<SelfParticipant | null>(null);
  const isLargeView = viewMode === 'large';
  useFocusEffect(
    useCallback(() => {
      if (!isLargeView) {
        return undefined;
      }
      let isActive = true;
      readMyProfile()
        .then(profile => {
          if (isActive) {
            setSelfProfile(profile);
          }
        })
        .catch(() => undefined);
      return () => {
        isActive = false;
      };
    }, [isLargeView, readMyProfile]),
  );
  const gridColumns = useCollectionTileColumns();
  const largeColumns = useCollectionLargeColumns();
  // List: one card per line; Grid: the small tiles; 큰 그리드: the large cards - one column count per mode, never mixed.
  const listColumns = viewMode === 'grid' ? gridColumns : viewMode === 'large' ? largeColumns : 1;
  const isMultiColumn = viewMode !== 'list';
  // The tile row's width - the content width less the list's padding - for the tiles and their skeletons (see gridRowWidth).
  const gridRowWidth = useScreenGridRowWidth(styles.content);

  const [filter, setFilter] = useState<CategoryFilter>(DEFAULT_FILTER);
  const filterRef = useRef<CategoryFilter>(DEFAULT_FILTER);
  const [lists, setLists] = useState<Record<CategoryFilter, FilterListState>>({
    all: EMPTY_LIST,
    favorites: EMPTY_LIST,
    owned: EMPTY_LIST,
    shared: EMPTY_LIST,
  });
  const [isLoading, setIsLoading] = useState(true);
  const [isRefreshing, setIsRefreshing] = useState(false);
  const [isLoadingMore, setIsLoadingMore] = useState(false);
  // The search: `searchText` is what is typed, `searchTerm` / `searchRef` what the lists are read with (after a pause; clearing is at once).
  // Kept in this screen's state: the tab screen stays mounted, so coming back from a Collection shows the same search - nothing is stored.
  const [searchText, setSearchText] = useState('');
  const [searchTerm, setSearchTerm] = useState('');
  const [isSearching, setIsSearching] = useState(false);
  // The quick suggestions under the box (a help next to the list, never instead of it): shown while the box has focus and text, closed
  // by a choice / Back / dragging / the keyboard going away. The floating panel is placed from the field's REAL window rectangle
  // (measureInWindow, see suggestionOverlay) against the container's own: the field moves with the list (also when the list scrolls itself
  // to show the focused input), and nothing about scroll offset, status bar or header height is ever added up by hand. It is an overlay of
  // the screen, not part of the list's header, so it moves nothing and takes touches on Android.
  const [searchFocused, setSearchFocused] = useState(false);
  const [suggestionsDismissed, setSuggestionsDismissed] = useState(false);
  const searchAnchorRef = useRef<ComponentRef<typeof View>>(null);
  const overlayRootRef = useRef<ComponentRef<typeof View>>(null);
  const [overlayFrame, setOverlayFrame] = useState<SuggestionOverlayFrame | null>(null);
  const [keyboardTop, setKeyboardTop] = useState<number | null>(null);
  const measureFrameRequestRef = useRef<number | null>(null);
  const { height: windowHeight } = useWindowDimensions();
  const searchRef = useRef('');
  const searchTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const [error, setError] = useState<string | null>(null);
  // Category creation is a centered CategoryEditorDialog (see CategoryEditorDialog) - this screen
  // only knows whether it is open and the create request's own in-flight/error state.
  const [isCreateDialogVisible, setIsCreateDialogVisible] = useState(false);
  const [isCreating, setIsCreating] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);
  const [togglingFavoriteId, setTogglingFavoriteId] = useState<number | null>(null);
  const [favoriteToggleError, setFavoriteToggleError] = useState<string | null>(null);
  // Collaboration invitations addressed to this user (never ones they sent, never friend requests).
  const [receivedInvitations, setReceivedInvitations] = useState<readonly ReceivedCollectionInvitation[]>([]);
  const attentionStore = useMobileAttention();
  const attentionSnapshot = useAttentionSnapshot();
  const invitations = attentionStore ? attentionSnapshot.invitations ?? [] : receivedInvitations;
  const filterAttention = (option: CategoryFilter) => attentionStore ? attentionSnapshot.counts.types[option] : option === 'shared' ? receivedInvitations.length : 0;
  const [isShareRequestsVisible, setIsShareRequestsVisible] = useState(false);
  // My own join requests waiting for an Owner (server state): drawn as dimmed "승인 대기 중" placeholders among my shared Collections.
  // Not memberships - they open no Collection and offer no member action.
  const withdrawnJoinIds = useRef(new Set<number>());
  useEffect(() => subscribeJoinRequestWithdrawn(requestId => {
    withdrawnJoinIds.current.add(requestId);
    setPendingJoins(rows => rows.filter(row => row.requestId !== requestId));
  }), []);
  const [pendingJoins, setPendingJoins] = useState<readonly MyJoinRequest[]>([]);
  const [joinToWithdraw, setJoinToWithdraw] = useState<MyJoinRequest | null>(null);
  const [isWithdrawingJoin, setIsWithdrawingJoin] = useState(false);
  const withdrawingJoinRef = useRef(false);

  const loadRequestIdRef = useRef(0);
  /** The request options of the current search: nothing at all without one, so a plain list is asked exactly as it always was. */
  const searchOption = useCallback(() => (searchRef.current === '' ? {} : { search: searchRef.current }), []);
  // Guards onEndReached firing multiple times before state updates are visible to new calls.
  const loadingMoreRef = useRef(false);
  const listsRef = useRef(lists);
  listsRef.current = lists;

  /**
   * Loads the first page of one filter; a newer load (or filter switch) makes an older one a no-op.
   * A refresh reloads as many cards as the filter already shows (capped at the server's page
   * limit), so returning from a Collection keeps the list where it was instead of shrinking it back
   * to its first page.
   */
  const load = useCallback(
    async (target: CategoryFilter, mode: 'initial' | 'refresh' | 'search') => {
      const requestId = ++loadRequestIdRef.current;
      if (mode === 'refresh') {
        setIsRefreshing(true);
      } else if (mode === 'search') {
        // A changed search keeps the cards on screen until its answer arrives (no skeleton flash, no pull-to-refresh spinner).
        setIsSearching(true);
      } else {
        setIsLoading(true);
      }
      setError(null);
      const shown = mode === 'refresh' ? listsRef.current[target].items.length : 0;
      const limit = Math.min(Math.max(shown, PAGE_LIMIT), MAX_PAGE_LIMIT);

      try {
        const page = await getCollections(authenticatedRequest, { scope: target, limit, ...searchOption() });
        if (loadRequestIdRef.current !== requestId) {
          return;
        }
        // Card metadata only - each card's photo loads when that card mounts (nothing is prefetched).
        setLists(previous => ({ ...previous, [target]: { items: page.items, nextCursor: page.nextCursor, isLoaded: true } }));
        // The waiting requests are read AFTER the Collections: an approval in between can then only make a placeholder vanish a moment
        // late or the real card appear a moment late - never both at once. A failure keeps what is shown.
        listMyJoinRequests(authenticatedRequest)
          .then(rows => { if (loadRequestIdRef.current === requestId) { setPendingJoins(rows.filter(row => !withdrawnJoinIds.current.has(row.requestId))); } })
          .catch(() => undefined);
      } catch (caughtError) {
        if (loadRequestIdRef.current !== requestId) {
          return;
        }
        // Failure keeps whatever Collections are already shown - only the error text changes.
        setError(getListErrorMessage(caughtError, t));
      } finally {
        if (loadRequestIdRef.current === requestId) {
          setIsLoading(false);
          setIsRefreshing(false);
          setIsSearching(false);
        }
      }
    },
    [authenticatedRequest, searchOption, t],
  );

  const loadReceivedInvitations = useCallback((force = false) => {
    getReceivedCollectionInvitations(authenticatedRequest, force)
      .then(setReceivedInvitations)
      // Best-effort: without the list, the 공유 요청 entry simply stays hidden.
      .catch(() => undefined);
  }, [authenticatedRequest]);

  /** Every other filter's cached page may now be stale - they reload when next selected. */
  const invalidateOtherFilters = useCallback((keep: CategoryFilter) => {
    setLists(previous => {
      const next = { ...previous };
      for (const key of FILTERS) {
        if (key !== keep) {
          next[key] = { ...next[key], isLoaded: false };
        }
      }
      return next;
    });
  }, []);

  // Refetches the visible filter every time the Categories tab regains focus, so a Collection
  // created/renamed/deleted/favorited elsewhere shows up immediately on return (Home/History
  // precedent); the other filters reload lazily when selected.
  useFocusEffect(
    useCallback(() => {
      const current = filterRef.current;
      invalidateOtherFilters(current);
      load(current, 'refresh');
      loadReceivedInvitations();
      // 받은 승인 요청 and the badges read the account-wide store, not this list: it is asked again with the list, so a request
      // that arrived or was answered elsewhere shows here without a Push or a restart.
      attentionStore?.refresh(['collections'], true).catch(() => undefined);
      // Best-effort: brings the Collections the user pinned as app shortcuts in line with the server on every visit (a
      // Collection deleted, left or locked elsewhere leaves the launcher / share sheet) - independent of this screen's own
      // paginated state, and no request at all when nothing is pinned. A failure never affects what this screen shows.
      reconcileCollectionShortcuts(authenticatedRequest).catch(() => undefined);
    }, [attentionStore, authenticatedRequest, invalidateOtherFilters, load, loadReceivedInvitations]),
  );

  // Refresh signaling is deliberately separate from AppToast state: revisiting this tab must
  // never recreate a toast or reset its timer. A tapped Collection invitation Push also asks for
  // 공유 컬렉션 with its 공유 요청 open (see usePushMessageHandling).
  useEffect(() => {
    if (route.params?.refreshToken === undefined) {
      return;
    }
    const target = route.params.filter;
    const openShareRequests = route.params.openShareRequests === true;
    navigation.setParams({ refreshToken: undefined, filter: undefined, openShareRequests: undefined });
    if (target && target !== filterRef.current) {
      filterRef.current = target;
      setFilter(target);
    }
    invalidateOtherFilters(filterRef.current);
    load(filterRef.current, 'refresh');
    if (openShareRequests) {
      getReceivedCollectionInvitations(authenticatedRequest, true)
        .then(received => {
          setReceivedInvitations(received);
          setIsShareRequestsVisible(received.length > 0);
        })
        .catch(() => undefined);
    }
  }, [authenticatedRequest, invalidateOtherFilters, load, route.params?.filter, route.params?.openShareRequests, route.params?.refreshToken, navigation]);

  // Without polling: link counts (another member or a public-link writer added/removed links) and
  // the 공유 요청 badge follow Push while the app is open, and refresh on returning to the app.
  useLiveRefresh(
    event => {
      invalidateOtherFilters(filterRef.current);
      load(filterRef.current, 'refresh');
      loadReceivedInvitations(event !== null);
    },
    // 새 링크 and 승인 요청 also change a card's attention badge, and a proposal's result (approved /
    // declined) changes the 내 승인 대기 chip (reactions/comments never do).
    ['collectionContentChanged', 'collectionInvitation', 'collectionInvitationAnswered', 'collectionItemsAdded', 'collectionLinkSubmission', 'collectionLinkSubmissionApproved', 'collectionLinkSubmissionRejected', 'joinRequest', 'joinRequestApproved', 'joinRequestRejected'],
  );

  // Opening a Collection read its 새 링크: its card drops that part of the badge at once (its
  // pending approvals stay - they are tasks, not notifications). The next load confirms it.
  useEffect(
    () =>
      subscribeCollectionNewLinksRead(collectionId => {
        setLists(previous => {
          const next = { ...previous };
          for (const key of FILTERS) {
            next[key] = {
              ...next[key],
              items: next[key].items.map(card =>
                card.id === collectionId && (card.unreadNewLinkCount ?? 0) > 0
                  ? { ...card, unreadNewLinkCount: 0, attentionCount: Math.max(0, (card.attentionCount ?? 0) - (card.unreadNewLinkCount ?? 0)) }
                  : card,
              ),
            };
          }
          return next;
        });
      }),
    [],
  );

  const selectFilter = (next: CategoryFilter) => {
    if (next === filter) {
      return;
    }
    filterRef.current = next;
    setFilter(next);
    setError(null);
    if (!lists[next].isLoaded) {
      load(next, 'initial');
    } else {
      // A cached page from this focus is shown immediately; cancel any in-flight load for the
      // previous filter so it cannot flip the loading state of this one.
      loadRequestIdRef.current++;
      setIsLoading(false);
      setIsRefreshing(false);
      setIsSearching(false);
    }
  };

  /** The list is read again for a changed term: the shown tab keeps its cards meanwhile, the other tabs' pages (of the old term) are dropped. */
  const applySearch = (term: string) => {
    const normalized = normalizeCollectionSearch(term);
    if (searchRef.current === normalized) {
      return;
    }
    searchRef.current = normalized;
    setSearchTerm(normalized);
    const current = filterRef.current;
    setLists(previous => {
      const next = { ...previous };
      for (const key of FILTERS) {
        if (key !== current) {
          next[key] = EMPTY_LIST;
        }
      }
      return next;
    });
    load(current, 'search');
  };

  const changeSearchText = (next: string) => {
    setSearchText(next);
    setSuggestionsDismissed(false);
    if (searchTimerRef.current !== null) {
      clearTimeout(searchTimerRef.current);
      searchTimerRef.current = null;
    }
    if (normalizeCollectionSearch(next) === '') {
      // Clearing is immediate.
      applySearch('');
      return;
    }
    searchTimerRef.current = setTimeout(() => {
      searchTimerRef.current = null;
      applySearch(next);
    }, SEARCH_DEBOUNCE_MS);
  };

  useEffect(
    () => () => {
      if (searchTimerRef.current !== null) {
        clearTimeout(searchTimerRef.current);
      }
    },
    [],
  );

  const { suggestions, isLoading: suggestionsLoading } = useCollectionSuggestions(authenticatedRequest, filter, searchText, searchFocused);
  const suggestionGroups = suggestionRows(suggestions);
  const suggestionsOpen = searchFocused && !suggestionsDismissed && searchText.trim() !== '' && suggestionGroups.collections.length + suggestionGroups.links.length > 0;

  // A touch that starts anywhere outside the field and the panel (a card, the filters, empty space, the list being dragged) closes the
  // suggestions; the typed text stays. Touches bubble from the innermost view outward, so the field and the panel mark their own touches
  // first. This does not depend on the keyboard: with a hardware keyboard (iOS Simulator, iPad, Chromebook) no soft keyboard is shown,
  // so neither keyboardDidHide nor the list's tap-to-dismiss-keyboard ever fires.
  const touchStartedInSearchRef = useRef(false);
  const markTouchInSearch = useCallback(() => {
    touchStartedInSearchRef.current = true;
  }, []);
  const closeSuggestionsOnOutsideTouch = useCallback(() => {
    const startedInSearch = touchStartedInSearchRef.current;
    touchStartedInSearchRef.current = false;
    if (!startedInSearch) {
      setSuggestionsDismissed(true);
    }
  }, []);
  // Leaving the screen (another tab, a pushed screen) closes them too: the field may keep its focus while it is not on screen.
  useFocusEffect(useCallback(() => () => setSuggestionsDismissed(true), []));

  // Back (Android) first closes the open suggestions; the keyboard going away closes them too (they belong to typing).
  useEffect(() => {
    if (!suggestionsOpen) {
      return undefined;
    }
    const back = BackHandler.addEventListener('hardwareBackPress', () => {
      setSuggestionsDismissed(true);
      Keyboard.dismiss();
      return true;
    });
    const hide = Keyboard.addListener('keyboardDidHide', () => setSuggestionsDismissed(true));
    return () => {
      back.remove();
      hide.remove();
    };
  }, [suggestionsOpen]);

  // The field's and the container's window rectangles -> the panel's frame. At most one measurement per animation frame (a scroll fires
  // many events); a result identical to the last one changes nothing.
  const measureOverlay = useCallback(() => {
    if (measureFrameRequestRef.current !== null) {
      return;
    }
    measureFrameRequestRef.current = requestAnimationFrame(() => {
      measureFrameRequestRef.current = null;
      const anchor = searchAnchorRef.current;
      const root = overlayRootRef.current;
      if (!anchor || !root) {
        return;
      }
      root.measureInWindow((rootX, rootY, rootWidth, rootHeight) => {
        anchor.measureInWindow((x, y, width, height) => {
          const next = getSuggestionOverlayFrame({
            root: { x: rootX, y: rootY, width: rootWidth, height: rootHeight },
            search: { x, y, width, height },
            gap: spacing.xs,
            bottomLimit: keyboardTop ?? windowHeight,
          });
          setOverlayFrame(previous =>
            previous && previous.left === next.left && previous.top === next.top && previous.width === next.width && previous.maxHeight === next.maxHeight && previous.anchorHidden === next.anchorHidden
              ? previous
              : next,
          );
        });
      });
    });
  }, [keyboardTop, windowHeight]);

  // Measured again whenever something that can move the field happens: the panel opening, the keyboard, the window size (rotation,
  // split screen), the tab / List-Grid switch (the list below changes, the header may wrap), and every scroll (see onScroll).
  useEffect(() => {
    if (suggestionsOpen) {
      measureOverlay();
    }
  }, [suggestionsOpen, measureOverlay, filter, viewMode, gridColumns, largeColumns, searchTerm]);

  useEffect(() => {
    const show = Keyboard.addListener('keyboardDidShow', event => setKeyboardTop(event.endCoordinates.screenY));
    const hide = Keyboard.addListener('keyboardDidHide', () => setKeyboardTop(null));
    return () => {
      show.remove();
      hide.remove();
      if (measureFrameRequestRef.current !== null) {
        cancelAnimationFrame(measureFrameRequestRef.current);
      }
    };
  }, []);

  // The field scrolled out of view: the panel has nothing to hang from, so it goes.
  const panelFrame = suggestionsOpen && overlayFrame !== null && !overlayFrame.anchorHidden ? overlayFrame : null;

  const loadMore = useCallback(() => {
    const current = lists[filter];
    if (loadingMoreRef.current || isLoading || isRefreshing || !current.nextCursor) {
      return;
    }

    const requestId = loadRequestIdRef.current;
    const target = filter;
    const cursor = current.nextCursor;
    loadingMoreRef.current = true;
    setIsLoadingMore(true);

    (async () => {
      try {
        // The cursor belongs to the query that produced it: the term is the one of this page (a newer search bumps loadRequestId).
        const page = await getCollections(authenticatedRequest, { scope: target, limit: PAGE_LIMIT, cursor, ...searchOption() });
        if (loadRequestIdRef.current !== requestId) {
          return;
        }
        setLists(previous => {
          const existing = previous[target];
          const seenIds = new Set(existing.items.map(collection => collection.id));
          return {
            ...previous,
            [target]: {
              items: [...existing.items, ...page.items.filter(collection => !seenIds.has(collection.id))],
              nextCursor: page.nextCursor,
              isLoaded: true,
            },
          };
        });
      } catch (caughtError) {
        if (loadRequestIdRef.current === requestId) {
          setError(getListErrorMessage(caughtError, t));
        }
      } finally {
        loadingMoreRef.current = false;
        setIsLoadingMore(false);
      }
    })();
  }, [authenticatedRequest, filter, isLoading, isRefreshing, lists, searchOption, t]);

  const handleCreateSubmit = async (name: string, icon: CollectionIconKey, color: CollectionColorValue, imageChange: CollectionIconImageChange) => {
    if (isCreating) {
      return;
    }

    const validationError = getNameValidationError(name, t);
    if (validationError) {
      setCreateError(validationError);
      return;
    }
    const trimmedName = name.trim();

    setIsCreating(true);
    setCreateError(null);
    try {
      let created = await createCollection(authenticatedRequest, trimmedName, icon, color);
      // The photo goes up only once the Collection exists. If that part fails, the Collection is
      // still created (with its built-in icon) - the photo can be added again from its edit screen.
      try {
        created = await applyCollectionIconImageChange(authenticatedRequest, created, imageChange);
      } catch (caughtError) {
        setError(getIconImageSaveErrorMessage(caughtError, t));
      }
      // A new Collection is owned and not a favorite: it belongs at the top of 전체/내 카테고리.
      setLists(previous => ({
        ...previous,
        all: previous.all.isLoaded ? { ...previous.all, items: [created, ...previous.all.items] } : previous.all,
        owned: previous.owned.isLoaded ? { ...previous.owned, items: [created, ...previous.owned.items] } : previous.owned,
      }));
      setIsCreateDialogVisible(false);
    } catch (caughtError) {
      setCreateError(getCreateErrorMessage(caughtError, t));
    } finally {
      setIsCreating(false);
    }
  };

  const openCreateDialog = () => {
    setCreateError(null);
    setIsCreateDialogVisible(true);
  };

  const cancelCreate = () => {
    if (isCreating) {
      return;
    }
    setIsCreateDialogVisible(false);
  };

  /**
   * The caller's own favorite mark - available on owned and shared Categories alike, and never
   * visible to anyone else. Optimistic across every cached filter (only one toggle in flight); on
   * failure the pre-toggle Collection is restored. The 즐겨찾기 filter drops an unfavorited row at
   * once and reloads to pick up a newly favorited one.
   */
  const applyCollectionToLists = (replacement: Collection) =>
    setLists(previous => {
      const next = { ...previous };
      for (const key of FILTERS) {
        const items = next[key].items.map(existing => (existing.id === replacement.id ? replacement : existing));
        next[key] = {
          ...next[key],
          items: key === 'favorites' && !replacement.isFavorite ? items.filter(existing => existing.id !== replacement.id) : items,
          isLoaded: key === 'favorites' && replacement.isFavorite && filterRef.current !== 'favorites' ? false : next[key].isLoaded,
        };
      }
      return next;
    });

  const toggleFavoriteAction = async (collection: Collection) => {
    if (togglingFavoriteId !== null) {
      return;
    }
    const desiredIsFavorite = !collection.isFavorite;
    const applyToLists = applyCollectionToLists;

    setTogglingFavoriteId(collection.id);
    setFavoriteToggleError(null);
    applyToLists({ ...collection, isFavorite: desiredIsFavorite });

    try {
      const updated = await setCollectionFavorite(authenticatedRequest, collection.id, desiredIsFavorite);
      applyToLists(updated);
    } catch (caughtError) {
      // Roll back to the pre-toggle Collection - never trust the optimistic flip.
      applyToLists(collection);
      if (collection.isFavorite) {
        setLists(previous => ({ ...previous, favorites: { ...previous.favorites, isLoaded: false } }));
      }
      setFavoriteToggleError(getFavoriteToggleErrorMessage(caughtError, t));
    } finally {
      setTogglingFavoriteId(null);
    }
  };

  /**
   * An answered invitation leaves the list at once; accepting also reloads 공유 카테고리 (the
   * Category now belongs there) and marks the other filters stale, so it shows without leaving.
   */
  const handleInvitationResponded = (invitationId: number, accepted: boolean) => {
    const remaining = invitations.filter(invitation => invitation.invitationId !== invitationId);
    setReceivedInvitations(remaining);
    if (remaining.length === 0) {
      setIsShareRequestsVisible(false);
    }
    if (accepted) {
      invalidateOtherFilters(filterRef.current);
      load(filterRef.current, 'refresh');
    }
  };

  const activeList = lists[filter];
  // The cards on screen are fresh server data: a pinned Collection among them that was renamed gets its new shortcut label,
  // one that is now locked or read-only is removed from the shortcuts - no request, nothing pinned means nothing to do.
  useEffect(() => {
    collectionShortcutService.applyKnownCollections(activeList.items).catch(() => undefined);
  }, [activeList.items]);
  const isActiveInitialLoading = !activeList.isLoaded && isLoading && !error;
  // Where cards are about to appear - only while that request is actually on its way.
  const renderSkeletons = (rows: number, testID: string) =>
    viewMode === 'large' ? (
      <View style={styles.skeletonGrid} testID={testID}>
        {Array.from({ length: rows * largeColumns }, (_, index) => (
          <CollectionCardSkeleton
            gridBasis={gridCellBasis(gridRowWidth, largeColumns)}
            key={index}
            large={{ column: index % largeColumns, columns: largeColumns, pictureSize: gridRowWidth === null ? undefined : collectionLargePictureSize(gridRowWidth, largeColumns) }}
            testID="collections-skeleton"
            variant="large"
          />
        ))}
      </View>
    ) : viewMode === 'grid' ? (
      <View style={styles.skeletonGrid} testID={testID}>
        {Array.from({ length: rows * gridColumns }, (_, index) => (
          <CollectionCardSkeleton gridBasis={gridCellBasis(gridRowWidth, gridColumns)} key={index} testID="collections-skeleton" variant="grid" />
        ))}
      </View>
    ) : (
      <View testID={testID}>
        {Array.from({ length: rows }, (_, index) => (
          <CollectionCardSkeleton key={index} testID="collections-skeleton" variant="list" />
        ))}
      </View>
    );
  // The placeholders belong with 전체 and 공유 컬렉션 (they are people-shared things I asked into), ahead of the loaded cards.
  const listData: readonly (Collection | PendingJoinEntry)[] =
    (filter === 'all' || filter === 'shared') && searchTerm === ''
      ? [...pendingJoins.map<PendingJoinEntry>(join => ({ pendingJoin: join })), ...activeList.items]
      : activeList.items;
  const openCollection = (collection: Collection) =>
    navigation.navigate('CollectionDetails', { collectionId: collection.id });
  const { showNotificationToast } = useAppToast();
  const closeJoinWithdrawal = () => {
    if (!withdrawingJoinRef.current) setJoinToWithdraw(null);
  };
  const withdrawJoin = async () => {
    if (!joinToWithdraw || withdrawingJoinRef.current) return;
    withdrawingJoinRef.current = true;
    setIsWithdrawingJoin(true);
    try {
      await cancelMyJoinRequest(authenticatedRequest, joinToWithdraw.requestId);
      invalidateOtherFilters(filterRef.current);
      load(filterRef.current, 'refresh');
      attentionStore?.refresh(['collections'], true).catch(() => undefined);
    } catch {
      showNotificationToast(t('submissions.cancelFailed'));
    } finally {
      setJoinToWithdraw(null);
      setIsWithdrawingJoin(false);
      withdrawingJoinRef.current = false;
    }
  };
  // The "open original" icon of a link suggestion: the saved page in the browser. Only plain http(s) is ever opened (checked here as well as
  // when the icon is drawn); no Linking.canOpenURL pre-check (Android package visibility - see ItemDetailsScreen.openOriginalUrl). The search,
  // the tab and the panel are left as they are, so coming back finds the same state.
  const openOriginalUrl = (url: string) => {
    if (!isHttpUrl(url)) {
      showNotificationToast(t('item.urlOpenFailed'));
      return;
    }
    Linking.openURL(url).catch(() => showNotificationToast(t('item.urlOpenFailed')));
  };
  // A Collection suggestion opens the Collection; a link suggestion opens that link IN its Collection (the Collection screen's own
  // openItem hand-off, as a comment notification does: the Collection resolves the real role and the lock gate).
  const openSuggestion = (row: CollectionSuggestionRow) => {
    setSuggestionsDismissed(true);
    Keyboard.dismiss();
    if (row.kind === 'collection') {
      openCollection(row.collection);
      return;
    }
    navigation.navigate('CollectionDetails', {
      collectionId: row.link.collectionId,
      openItem: { itemId: row.link.itemId, focus: null, shared: !row.link.isMine },
    });
  };
  // Long-press on a card starts multi-selection (see useCollectionSelection): the bottom bar then offers 즐겨찾기, 잠금, 바로가기,
  // 삭제/나가기 and - for one Collection - 더보기. A single Collection's edit, lock, share, delete and leave are still its own screen's
  // dialogs, opened there.
  const collectionSelection = useCollectionSelection({
    collections: activeList.items,
    onCollectionUpdated: applyCollectionToLists,
    onChanged: () => { invalidateOtherFilters(filterRef.current); load(filterRef.current, 'refresh'); },
    onManage: (collection, pendingAction) => navigation.navigate('CollectionDetails', { collectionId: collection.id, pendingAction }),
    isLoading: isLoading || isRefreshing,
  });

  // The long-press hint: only with at least one real Collection on screen (a pending-approval placeholder is not one);
  // starting selection is the taught gesture.
  const longPressHint = useOneTimeHint('collectionLongPress', listData.some(entry => !('pendingJoin' in entry)), readMyProfile);
  const { markPerformed: markLongPressPerformed } = longPressHint;
  const openCollectionMenu = (collection: Collection) => {
    markLongPressPerformed();
    collectionSelection.startSelection(collection);
  };

  const pullToRefresh = usePullToRefresh(isRefreshing, () => {
    load(filter, 'refresh');
    loadReceivedInvitations(true);
  });

  return (
    <TabScreenSafeArea onTouchStart={closeSuggestionsOnOutsideTouch} style={styles.safeArea}>
      <View collapsable={false} pointerEvents="none" ref={overlayRootRef} style={styles.overlayRoot} />
      {collectionSelection.topBar}
      {/* Header: title + add and the four filters scroll away with the cards; the search / view switch stays at the top.
          The field moves with the list: the suggestion panel follows it (one measurement per scroll event). */}
      <GridRowWidthProvider value={gridRowWidth}>
      <CollapsibleHeaderLayout
        collapsible={
          <View style={styles.collapsibleTop}>
            <View style={styles.titleRow}>
              <ScreenTitle icon={screenIcons.collections} textStyle={styles.title} title={t('collections.title')} />
              <AddIconButton {...createTarget} compact accessibilityLabel={t('collections.create')} onPress={openCreateDialog} />
            </View>

            {/* Four same-level filters as a 2x2 grid: every option is always visible, each cell takes
                half the width and a long translation wraps to a second line (the grid simply grows
                taller) - never clipped, never shrunk. Rows follow the layout direction, so RTL
                mirrors the columns automatically. */}
            <View accessibilityRole="tablist" style={styles.filterGrid}>
              {FILTER_ROWS.map(row => (
                <View key={row.join('-')} style={styles.filterRow}>
                  {row.map(option => (
                    <Pressable
                      accessibilityRole="tab"
                      accessibilityState={{ selected: filter === option }}
                      key={option}
                      onPress={() => selectFilter(option)}
                      style={[
                        styles.filterCell,
                        filter === option && styles.filterCellActive,
                      ]}
                      testID={`collections-filter-${option}`}
                    >
                      <Text numberOfLines={2} style={[styles.filterLabel, filter === option && styles.filterLabelActive]}>
                        {t(FILTER_LABEL_KEYS[option])}
                      </Text>
                      {/* The same account-scoped source as the entry card and bottom tab. Inline at
                          the label's end, vertically centered; never over the selected border. */}
                      {filterAttention(option) > 0 ? (
                        <View
                          accessibilityLabel={String(filterAttention(option))}
                          style={styles.filterBadge}
                          testID={`collections-filter-${option}-badge`}
                        >
                          <Text allowFontScaling={false} numberOfLines={1} style={styles.filterBadgeText}>{formatBadgeCount(filterAttention(option))}</Text>
                        </View>
                      ) : null}
                    </Pressable>
                  ))}
                </View>
              ))}
            </View>


          </View>
        }
        onScrollEvent={suggestionsOpen ? measureOverlay : undefined}
        pinned={
          <View style={styles.pinnedSearch}>
            <View style={styles.searchSection}>
              <View style={styles.searchRow} testID="collections-search-row">
                <View collapsable={false} onLayout={measureOverlay} onTouchStart={markTouchInSearch} ref={searchAnchorRef} style={styles.searchField}>
                  <SearchField
                    clearLabel={t('history.searchClear')}
                    onBlur={() => setSearchFocused(false)}
                    onChangeText={changeSearchText}
                    onFocus={() => {
                      setSearchFocused(true);
                      setSuggestionsDismissed(false);
                    }}
                    placeholder={t('collections.listSearchPlaceholder')}
                    testID="collections-search"
                    value={searchText}
                  />
                </View>
                <View {...viewModeTarget} style={styles.viewModeControls} testID="collections-view-controls">
                  <ViewModeToggle matchSearchHeight onChange={changeViewMode} showLarge value={viewMode} />
                </View>
              </View>
              {/* A changed term is being read: the cards stay, a small spinner says so. */}
              {isSearching ? <ActivityIndicator size="small" style={styles.searchSpinner} testID="collections-search-loading" /> : null}
            </View>

          </View>
        }
        resetKey={`${filter}:${gridListKey(viewMode, isMultiColumn, listColumns)}`}
        testID="collections-fixed-header"
      >
        {list => (
            <AnimatedFlatList
              ref={list.listRef}
              onScroll={list.onScroll}
              // A new filter or view mode starts the list at its top - and resets the header with the same key (see resetKey above).
              key={`${filter}:${gridListKey(viewMode, isMultiColumn, listColumns)}`}
              extraData={collectionSelection.selection}
              contentContainerStyle={[styles.content, list.contentInset(listData.length > 0)]}
              // A tap on a card while the keyboard is up opens it at once (and the suggestions step aside as the list is dragged).
              keyboardShouldPersistTaps="handled"
              onScrollBeginDrag={() => setSuggestionsDismissed(true)}
              scrollEventThrottle={list.scrollEventThrottle}
              data={listData}
              keyExtractor={entry => ('pendingJoin' in entry ? `join-${entry.pendingJoin.requestId}` : entry.id.toString())}
              onEndReached={loadMore}
              onEndReachedThreshold={0.5}
              refreshControl={list.withRefreshOffset(pullToRefresh.refreshControl)}
              numColumns={listColumns}
              // With columns these count rows (a row of tiles each), not cards.
              initialNumToRender={isMultiColumn ? 5 : 10}
              maxToRenderPerBatch={isMultiColumn ? 3 : 10}
              windowSize={7}
              // Android: cards scrolled far away drop their native views (and photos) entirely.
              removeClippedSubviews={Platform.OS === 'android'}
              ListHeaderComponent={
                <View>
                  <SubscriptionExpiredNotice />
                  {/* Proposals and join requests are managed in each Collection's own screen (검토할 요청); the list only keeps the cards' own
                      attention counts and 받은 초대 요청, which belongs to no Collection yet. */}
                  {filter === 'shared' && invitations.length > 0 ? (
                    <PendingActionRow
                      accessibilityLabel={t('collections.shareRequestCount', { count: invitations.length })}
                      count={invitations.length}
                      label={t('collections.shareRequests')}
                      onPress={() => setIsShareRequestsVisible(true)}
                      style={styles.myPendingRow}
                      testID="collections-share-requests"
                    />
                  ) : null}

                  {longPressHint.isVisible ? <HintBanner message={t('hints.collectionLongPress')} onDismiss={longPressHint.dismiss} testID="collections-long-press-hint" /> : null}
                  {favoriteToggleError ? <Text style={styles.error}>{favoriteToggleError}</Text> : null}
                  {/* With cards already on screen a failed refresh keeps them, with the shared load-failure state above them (as 보관함
                      does); with none it is the centered state below. */}
                  {error && activeList.items.length > 0 ? <LoadFailureState compact onRetry={() => load(filter, 'refresh')} testID="collections-refresh-failure" /> : null}
                </View>
              }
              ListEmptyComponent={
                isActiveInitialLoading ? (
                  renderSkeletons(isMultiColumn ? FIRST_PAGE_SKELETON_GRID_ROWS : FIRST_PAGE_SKELETON_LIST_ROWS, 'collections-first-page-loading')
                ) : error ? (
                  <LoadFailureState onRetry={() => load(filter, 'initial')} testID="collections-list-error" />
                ) : (
                  <View style={styles.emptyContainer}>
                    <Text style={styles.empty} testID={searchTerm !== '' ? 'collections-search-empty' : undefined}>
                      {searchTerm !== '' ? t('history.searchEmpty') : t(FILTER_EMPTY_KEYS[filter])}
                    </Text>
                  </View>
                )
              }
              renderItem={({ item, index }) => 'pendingJoin' in item ? (
                <PendingJoinCard column={index % listColumns} join={item.pendingJoin} onPress={() => setJoinToWithdraw(item.pendingJoin)} variant={viewMode} />
              ) : viewMode === 'large' ? (
                <CollectionLargeTile
                  collection={item}
                  column={index % listColumns}
                  isFavoriteToggleDisabled={togglingFavoriteId !== null}
                  isTogglingFavorite={togglingFavoriteId === item.id}
                  onLongPress={() => openCollectionMenu(item)}
                  onPress={() => openCollection(item)}
                  onToggleFavorite={() => toggleFavoriteAction(item)}
                  selection={collectionSelection.cardSelection(item)}
                  self={selfProfile}
                />
              ) : viewMode === 'grid' ? (
                <CollectionTile
                  collection={item}
                  isFavoriteToggleDisabled={togglingFavoriteId !== null}
                  isTogglingFavorite={togglingFavoriteId === item.id}
                  onLongPress={() => openCollectionMenu(item)}
                  onPress={() => openCollection(item)}
                  onToggleFavorite={() => toggleFavoriteAction(item)}
                  selection={collectionSelection.cardSelection(item)}
                />
              ) : <CollectionListRow collection={item} selection={collectionSelection.cardSelection(item)} isFavoriteToggleDisabled={togglingFavoriteId !== null} isTogglingFavorite={togglingFavoriteId === item.id} onLongPress={() => openCollectionMenu(item)} onPress={() => openCollection(item)} onToggleFavorite={() => toggleFavoriteAction(item)} />}
              ListFooterComponent={isLoadingMore ? renderSkeletons(isMultiColumn ? 1 : NEXT_PAGE_SKELETON_LIST_ROWS, 'collections-next-page-loading') : undefined}
            />
        )}
      </CollapsibleHeaderLayout>
      </GridRowWidthProvider>

      {panelFrame ? (
        <CollectionSuggestionPanel
          collections={suggestionGroups.collections}
          collectionsHeading={t('collections.title')}
          isLoading={suggestionsLoading}
          links={suggestionGroups.links}
          linksHeading={t('collections.searchSuggestionLinks')}
          onOpenExternal={openOriginalUrl}
          onSelect={openSuggestion}
          onTouchStart={markTouchInSearch}
          openExternalLabel={t('item.goToUrlA11y')}
          frame={panelFrame}
        />
      ) : null}

      {collectionSelection.element}

      <ReceivedInvitationsSheet
        authenticatedRequest={authenticatedRequest}
        invitations={invitations}
        onClose={() => setIsShareRequestsVisible(false)}
        onResponded={handleInvitationResponded}
        onStale={() => loadReceivedInvitations(true)}
        visible={isShareRequestsVisible}
      />

      <ConfirmDialog
        busy={isWithdrawingJoin}
        cancelLabel={t('submissions.keepRequest')}
        confirmLabel={t('submissions.cancelRequest')}
        message={t('sharedCollection.cancelJoinMessage')}
        onCancel={closeJoinWithdrawal}
        onConfirm={withdrawJoin}
        title={t('sharedCollection.cancelJoinTitle')}
        visible={joinToWithdraw !== null}
      />
      <CategoryEditorDialog
        error={createError}
        initialColor={DEFAULT_COLLECTION_COLOR}
        initialIcon={DEFAULT_COLLECTION_ICON}
        initialName=""
        isSubmitting={isCreating}
        mode="create"
        onCancel={cancelCreate}
        onSubmit={handleCreateSubmit}
        visible={isCreateDialogVisible}
      />
    </TabScreenSafeArea>
  );
}

interface CollectionTileProps {
  readonly collection: Collection;
  readonly isFavoriteToggleDisabled: boolean;
  readonly isTogglingFavorite: boolean;
  readonly onPress: () => void;
  /** Long-press / the screen-reader "options" action: the Collection selection (see useCollectionSelection). */
  readonly onLongPress: () => void;
  readonly onToggleFavorite: () => void;
  /** Multi-selection is on: a tap chooses / un-chooses the card (nothing else on it reacts) - see SelectionOverlay. */
  readonly selection?: { readonly selected: boolean; readonly onToggle: () => void };
}

/**
 * A single grid cell: icon tile + name, with a small favorite-star badge overlaid at the icon's
 * corner (this round's Category UX rework - replaces the old full-width row with its own separate
 * trailing star button). The star is a Pressable NESTED inside the tile's own navigate-Pressable
 * (not a sibling) so it can be positioned precisely against the icon regardless of the grid cell's
 * actual on-screen width - React Native's touch responder system already gives a nested Pressable
 * first refusal over its ancestor, so tapping the star reliably fires only onToggleFavorite, never
 * the tile's own onPress (see this component's own test coverage for this exact case, since
 * "event bubbling 때문에 category open이 같이 발생하지 않도록" was this round's explicit requirement).
 */
function CollectionTile({
  collection,
  isFavoriteToggleDisabled,
  isTogglingFavorite,
  onLongPress,
  onPress,
  onToggleFavorite,
  selection,
}: CollectionTileProps) {
  const { t } = useTranslation();
  const [starTap, bumpStar] = useStarTap();
  const gridColumns = useCollectionTileColumns();
  const rowWidth = useGridRowWidth();

  // Only what tells Collections apart at a glance: icon (or photo), name, and the lock / shared /
  // favorite markers - link counts and participant names live on the Collection's own screen.
  return (
    <View style={[styles.gridCell, { flexBasis: gridCellBasis(rowWidth, gridColumns) }]}>
      <Pressable
        accessibilityActions={[{ name: 'options', label: t('collections.collectionActionsA11y') }]}
        accessibilityLabel={attentionLabel(collection, t)}
        accessibilityRole="button"
        delayLongPress={350}
        onAccessibilityAction={event => { if (event.nativeEvent.actionName === 'options') { onLongPress(); } }}
        onLongPress={onLongPress}
        onPress={onPress}
        pressFeedback={false}
        style={styles.tilePressable}
      >
        {({ pressed }) => <>
        <View style={styles.tileIconSlot}>
          <CategoryIconTile collectionId={collection.id} color={collection.color} icon={collection.icon} imageUrl={collection.iconImageUrl} imageVersion={collection.iconImageVersion} size={56} />
          {/* The press shows on the icon tile only (its own 56pt shape), never on the name. The root stays the same element pressed or
              not, so nothing is rebuilt under the finger. */}
          {pressed ? <View pointerEvents="none" style={styles.tilePressedLayer} testID="collection-tile-pressed-layer" /> : null}
          {/* While selecting, the chosen picture alone is framed (thin border + tint) and the check circle on its top-start corner, where the lock badge used to be (free of other markers:
              the padlock is before the name). The shared, star and count badges keep their places above the frame. */}
          {selection ? <SelectionImageFrame borderRadius={radii.md + 7} selected={selection.selected} /> : null}
          <CollectionStatusBadges isShared={isCollaborative(collection)} />
          {/* Approvals waiting + unread 새 링크 - the free bottom-end corner (the star holds the top end). */}
          <CountBadge count={collection.attentionCount ?? 0} style={styles.tileAttention} testID={`collection-attention-${collection.id}`} />
          {/* The caller's own favorite mark - Owner and Contributor alike, never someone else's. */}
          <Pressable
            accessibilityLabel={
              collection.isFavorite ? t('collections.removeFavorite') : t('collections.addFavorite')
            }
            accessibilityRole="button"
            accessibilityState={{ disabled: isFavoriteToggleDisabled, busy: isTogglingFavorite }}
            hitSlop={8}
            onPress={() => { if (isFavoriteToggleDisabled) return; bumpStar(); onToggleFavorite(); }}
            style={styles.starBadge}
          >
            <FavoriteStar active={collection.isFavorite} playToken={starTap} size={13} />
          </Pressable>
        </View>
        <CollectionNameLabel isLocked={isCollectionLocked(collection)} lockSize={12} name={collection.name} style={styles.tileNameRow} textStyle={styles.tileLabel} />
        </>}
      </Pressable>
      {selection ? <SelectionTouchLayer accessibilityLabel={attentionLabel(collection, t) ?? collection.name} onToggle={selection.onToggle} selected={selection.selected} /> : null}
    </View>
  );
}

/** The row the large cards share - measured when known, otherwise the window's content width less the list's own side padding. */
function useLargeCardGeometry(column: number) {
  const columns = useCollectionLargeColumns();
  const measured = useGridRowWidth();
  const { contentWidth } = useLayoutWindow();
  const rowWidth = measured ?? Math.max(0, contentWidth - spacing.xl * 2);
  const basis = gridCellBasis(measured, columns);
  return {
    // The link grid's cell: its share of the row (also its max, so a short last line never stretches) and its edge-aligned padding.
    cellStyle: [collectionLargeCardStyles.cell, { flexBasis: basis, maxWidth: basis }, collectionLargeCellPadding(column, columns)],
    pictureSize: collectionLargePictureSize(rowWidth, columns),
  };
}

/**
 * The large card (큰 그리드), in the 보관함 2-column link card's frame (same surface, hairline border, radius, inner padding and gaps -
 * see collectionLargeCard): the Collection's picture (or its folder glyph) as a square filling the card's width with the link card's
 * image radius, the caller's favorite star on its top end corner, the name on one line under it and the people row under the name -
 * picture, name and people starting at one edge. The whole card opens the Collection; the same markers and touch rules as
 * CollectionTile (a nested star that never opens the Collection, long-press = selection, attention count on the picture's bottom end
 * corner); the shared mark moves from the picture's corner to the front of the people row. No shadow.
 */
function CollectionLargeTile({
  collection,
  column,
  isFavoriteToggleDisabled,
  isTogglingFavorite,
  onLongPress,
  onPress,
  onToggleFavorite,
  selection,
  self,
}: CollectionTileProps & { readonly column: number; readonly self: SelfParticipant | null }) {
  const { t } = useTranslation();
  const [starTap, bumpStar] = useStarTap();
  const { cellStyle, pictureSize } = useLargeCardGeometry(column);

  return (
    <View style={cellStyle} testID={`collection-large-${collection.id}`}>
        <Pressable
          accessibilityActions={[{ name: 'options', label: t('collections.collectionActionsA11y') }]}
          accessibilityLabel={attentionLabel(collection, t)}
          accessibilityRole="button"
          delayLongPress={350}
          onAccessibilityAction={event => { if (event.nativeEvent.actionName === 'options') { onLongPress(); } }}
          onLongPress={onLongPress}
          onPress={onPress}
          pressFeedback={false}
          style={collectionLargeCardStyles.card}
          testID={`collection-large-card-${collection.id}`}
        >
          {({ pressed }) => <>
          <View style={[collectionLargeCardStyles.picture, { height: pictureSize, width: pictureSize }]}>
            <CategoryIconTile collectionId={collection.id} color={collection.color} cornerRadius={COLLECTION_LARGE_PICTURE_RADIUS} icon={collection.icon} imageUrl={collection.iconImageUrl} imageVersion={collection.iconImageVersion} size={pictureSize} />
            {selection ? <SelectionImageFrame borderRadius={COLLECTION_LARGE_PICTURE_RADIUS} selected={selection.selected} /> : null}
            <CountBadge count={collection.attentionCount ?? 0} style={styles.largeAttention} testID={`collection-attention-${collection.id}`} />
            <Pressable
              accessibilityLabel={collection.isFavorite ? t('collections.removeFavorite') : t('collections.addFavorite')}
              accessibilityRole="button"
              accessibilityState={{ disabled: isFavoriteToggleDisabled, busy: isTogglingFavorite }}
              hitSlop={8}
              onPress={() => { if (isFavoriteToggleDisabled) return; bumpStar(); onToggleFavorite(); }}
              style={styles.largeStarBadge}
              testID={`collection-large-star-${collection.id}`}
            >
              <FavoriteStar active={collection.isFavorite} playToken={starTap} size={15} />
            </Pressable>
          </View>
          <CollectionNameLabel isLocked={isCollectionLocked(collection)} lockSize={13} name={collection.name} style={collectionLargeCardStyles.name} textStyle={styles.largeLabel} />
          <View style={collectionLargeCardStyles.people}>
            <CollectionParticipantStrip collection={collection} self={self} />
          </View>
          {pressed ? <View pointerEvents="none" style={[collectionLargeCardStyles.cardLayer, styles.largePressedLayer]} testID="collection-large-pressed-layer" /> : null}
          </>}
        </Pressable>
      {selection ? <SelectionTouchLayer accessibilityLabel={attentionLabel(collection, t) ?? collection.name} onToggle={selection.onToggle} selected={selection.selected} /> : null}
    </View>
  );
}

/** A waiting join request drawn among the Collections. */
interface PendingJoinEntry {
  readonly pendingJoin: MyJoinRequest;
}

/**
 * "승인 대기 중": my own request to join a private Collection, waiting for its Owner. The Collection's normal look, dimmed, with a
 * centered progress and a readable status - never the blue/active styling, no favorite, no menu, and tapping it does NOT open the
 * Collection (it opens the private link's status screen). It is not a membership; it disappears once the request is answered.
 */
function PendingJoinCard({ column, join, onPress, variant }: { readonly column: number; readonly join: MyJoinRequest; readonly onPress: () => void; readonly variant: CollectionViewMode }) {
  const { t } = useTranslation();
  const gridColumns = useCollectionTileColumns();
  const rowWidth = useGridRowWidth();
  const label = t('collections.joinPending');
  const a11yLabel = `${join.name}, ${label}`;
  const large = useLargeCardGeometry(column);
  if (variant === 'large') {
    return (
      <View style={large.cellStyle}>
        <Pressable accessibilityLabel={a11yLabel} accessibilityRole="button" onPress={onPress} pressFeedback={false} style={collectionLargeCardStyles.card} testID={`collection-join-pending-${join.requestId}`}>
          {({ pressed }) => <>
            <View style={[collectionLargeCardStyles.picture, { height: large.pictureSize, width: large.pictureSize }]}>
              <View style={styles.pendingJoinDim}>
                <CategoryIconTile collectionId={shareEntryTileKey(join.publicId)} color={join.color} cornerRadius={COLLECTION_LARGE_PICTURE_RADIUS} icon={join.icon as Collection['icon']} imageUrl={join.iconImageUrl ?? null} imageVersion={join.iconImageVersion ?? null} size={large.pictureSize} />
              </View>
              <View pointerEvents="none" style={styles.pendingJoinOverlay}>
                <ActivityIndicator color={colors.textSecondary} />
              </View>
            </View>
            <Text numberOfLines={1} style={[styles.largeLabel, collectionLargeCardStyles.name, styles.pendingJoinName]}>{join.name}</Text>
            {/* In the people row's place (its height), so a waiting card is as tall as its neighbours. */}
            <View style={[collectionLargeCardStyles.people, styles.largePendingRow]}>
              <Text numberOfLines={1} style={[styles.pendingJoinLabel, styles.largePendingLabel]}>{label}</Text>
            </View>
            {pressed ? <View pointerEvents="none" style={[collectionLargeCardStyles.cardLayer, styles.largePressedLayer]} /> : null}
          </>}
        </Pressable>
      </View>
    );
  }
  if (variant === 'list') {
    return (
      <Pressable accessibilityLabel={a11yLabel} accessibilityRole="button" onPress={onPress} style={[styles.listRow, styles.pendingJoinRow]} testID={`collection-join-pending-${join.requestId}`}>
        <View style={[styles.listIconSlot, styles.pendingJoinDim]}>
          <CategoryIconTile collectionId={shareEntryTileKey(join.publicId)} color={join.color} icon={join.icon as Collection['icon']} imageUrl={join.iconImageUrl ?? null} imageVersion={join.iconImageVersion ?? null} size={48} />
        </View>
        <View style={styles.listText}>
          <Text numberOfLines={2} style={[styles.listName, styles.pendingJoinName]}>{join.name}</Text>
        </View>
        <ActivityIndicator color={colors.textSecondary} size="small" />
        <Text numberOfLines={2} style={styles.pendingJoinLabel}>{label}</Text>
      </Pressable>
    );
  }
  return (
    <View style={[styles.gridCell, { flexBasis: gridCellBasis(rowWidth, gridColumns) }]}>
      {/* Like every other Collection tile, the press shows on the 56pt icon only - never as a rectangle over the whole cell. */}
      <Pressable accessibilityLabel={a11yLabel} accessibilityRole="button" onPress={onPress} pressFeedback={false} style={styles.tilePressable} testID={`collection-join-pending-${join.requestId}`}>
        {({ pressed }) => <>
          <View style={styles.tileIconSlot}>
            <View style={styles.pendingJoinDim}>
              <CategoryIconTile collectionId={shareEntryTileKey(join.publicId)} color={join.color} icon={join.icon as Collection['icon']} imageUrl={join.iconImageUrl ?? null} imageVersion={join.iconImageVersion ?? null} size={56} />
            </View>
            <View pointerEvents="none" style={styles.pendingJoinOverlay}>
              <ActivityIndicator color={colors.textSecondary} />
            </View>
            {pressed ? <View pointerEvents="none" style={styles.tilePressedLayer} testID="collection-join-pending-pressed-layer" /> : null}
          </View>
          <Text numberOfLines={2} style={[styles.tileLabel, styles.pendingJoinName]}>{join.name}</Text>
          <Text numberOfLines={2} style={styles.pendingJoinLabel}>{label}</Text>
        </>}
      </Pressable>
    </View>
  );
}

const styles = themedStyles(() => ({
  pendingJoinDim: { opacity: 0.45 },
  pendingJoinOverlay: { alignItems: 'center', bottom: 0, justifyContent: 'center', left: 0, position: 'absolute', right: 0, top: 0 },
  pendingJoinRow: { backgroundColor: colors.surfaceMuted },
  pendingJoinName: { color: colors.textSecondary },
  pendingJoinLabel: { color: colors.textSecondary, fontSize: 12, fontWeight: '600', textAlign: 'center' },
  safeArea: {
    backgroundColor: colors.background,
    flex: 1,
  },
  // See DailyInboxScreen's identical remark - this tab screen's viewport already excludes the
  // real (non-overlay) Juple tab bar, so no tabBarHeight/insets.bottom belongs in this padding.
  collapsibleTop: { paddingHorizontal: spacing.xl, paddingTop: spacing.xl },
  pinnedSearch: { paddingHorizontal: spacing.xl, paddingTop: spacing.sm },
  content: {
    flexGrow: 1,
    paddingBottom: spacing.xl,
    paddingHorizontal: spacing.xl,
  },
  // An invisible, touch-transparent measuring box the size of the screen's content area: the container the panel's frame is relative to.
  overlayRoot: { bottom: 0, left: 0, position: 'absolute', right: 0, top: 0 },
  searchSection: { marginBottom: spacing.md },
  searchRow: { alignItems: 'stretch', flexDirection: 'row', gap: spacing.sm },
  searchField: { flex: 1, minWidth: 0 },
  viewModeControls: { flexDirection: 'row' },
  searchSpinner: { marginTop: spacing.xs },
  titleRow: {
    alignItems: 'center',
    flexDirection: 'row',
    justifyContent: 'space-between',
    marginBottom: spacing.lg,
  },
  title: {
    color: colors.textPrimary,
    fontSize: 24,
    fontWeight: '800',
  },
  error: {
    color: colors.dangerText,
    fontSize: 14,
    marginTop: spacing.md,
  },
  // Centers within the remaining content area below the header/tabs (not the full screen) - flex:1
  // lets it claim whatever vertical space is left in the FlatList's flexed content column, rather
  // than absolute-positioning over the header.
  emptyContainer: {
    alignItems: 'center',
    flex: 1,
    justifyContent: 'center',
    paddingVertical: spacing.xl,
  },
  empty: {
    color: colors.textSecondary,
    fontSize: 14,
    textAlign: 'center',
  },
  skeletonGrid: { flexDirection: 'row', flexWrap: 'wrap' },
  // The four same-level filters as a 2x2 grid of buttons standing on their own - no track or box around them: equal halves;
  // the selected cell the Collection blue with the blue folder-glyph outline, the others light gray (collectionFilterColors).
  // Same border width everywhere - no layout shift.
  filterGrid: {
    gap: spacing.sm,
    // 4dp + the pinned search row's 8dp top padding = the 12dp gap the screen always had (and 8dp under the status bar once collapsed).
    marginBottom: spacing.xs,
  },
  filterRow: {
    flexDirection: 'row',
    gap: spacing.sm,
  },
  filterCell: {
    alignItems: 'center',
    backgroundColor: collectionFilterColors.unselectedBackground,
    // Every cell has the same border width, so selecting one never shifts the layout.
    borderColor: collectionFilterColors.unselectedBorder,
    borderRadius: radii.md + 2,
    borderWidth: 1,
    flex: 1,
    flexDirection: 'row',
    gap: spacing.xs,
    justifyContent: 'center',
    minHeight: minTouchTarget - 4,
    minWidth: 0,
    paddingHorizontal: spacing.sm,
    paddingVertical: spacing.xs,
  },
  // The shared 승인 대기 row, connected to the group above (the filter grid's own 12dp bottom margin) and 12dp above the content.
  myPendingRow: { marginBottom: spacing.md },
  filterBadge: {
    alignItems: 'center',
    backgroundColor: colors.badge,
    borderRadius: 10,
    height: 20,
    justifyContent: 'center',
    minWidth: 20,
    paddingHorizontal: 5,
  },
  filterBadgeText: { color: colors.onBadge, fontSize: 11, fontWeight: '800' },
  filterCellActive: {
    backgroundColor: collectionFilterColors.selectedBackground,
    borderColor: collectionFilterColors.selectedBorder,
  },
  filterLabel: {
    flex: 1,
    flexShrink: 1,
    color: collectionFilterColors.unselectedText,
    fontSize: 13,
    fontWeight: '600',
    textAlign: 'center',
  },
  filterLabelActive: {
    color: collectionFilterColors.selectedText,
    fontWeight: '700',
  },
  shareRequestsRow: {
    alignItems: 'center',
    backgroundColor: colors.surface,
    borderRadius: radii.md,
    flexDirection: 'row',
    gap: spacing.sm,
    marginBottom: spacing.md,
    minHeight: minTouchTarget,
    paddingHorizontal: spacing.md,
    paddingVertical: spacing.sm,
    ...cardShadow,
  },
  shareRequestsLabel: { color: colors.textPrimary, flex: 1, fontSize: 15, fontWeight: '700', minWidth: 0 },
  shareRequestsBadge: {
    alignItems: 'center',
    backgroundColor: colors.brand,
    borderRadius: 10,
    justifyContent: 'center',
    minWidth: 20,
    paddingHorizontal: 6,
  },
  shareRequestsBadgeText: { color: colors.onBrand, fontSize: 12, fontWeight: '700', lineHeight: 20 },
  // Each cell claims exactly 1/columns of the row's width - a plain percentage flexBasis
  // (not FlatList's columnWrapperStyle) so a short final row never stretches to fill the line.
  gridCell: {
    alignItems: 'center',
    flexBasis: '25%', // the phone's 4 columns; the responsive count overrides it per cell (columnBasis)
    paddingVertical: spacing.md,
  },
  tilePressable: {
    alignItems: 'center',
    minWidth: minTouchTarget,
  },
  tileIconSlot: {
    position: 'relative',
  },
  // Same 56pt size and corner radius as CategoryIconTile (radii.md + size / 8) - the press layer is exactly the icon tile.
  tilePressedLayer: { backgroundColor: colors.pressedOverlay, borderRadius: radii.md + 7, height: 56, left: 0, position: 'absolute', top: 0, width: 56 },
  // A small floating badge at the icon tile's corner - nested inside the tile's own Pressable (see
  // CollectionTile's own remarks on why that's still safe for touch handling), positioned against
  // tileIconSlot (sized exactly to the icon itself) rather than the full grid cell, so it lands on
  // the icon's actual corner regardless of the cell's on-screen width.
  // Overlaps the icon's bottom-end corner like the other markers - never over the name.
  tileAttention: { bottom: -6, end: -8, position: 'absolute', zIndex: 5 },
  starBadge: {
    alignItems: 'center',
    backgroundColor: colors.surface,
    borderRadius: 11,
    height: 22,
    justifyContent: 'center',
    position: 'absolute',
    right: -4,
    top: -4,
    width: 22,
    zIndex: 5,
    ...cardShadow,
  },
  // 큰 그리드: the card frame and cell are collectionLargeCardStyles (the link card's); these are the card's own markers.
  largePressedLayer: { backgroundColor: colors.pressedOverlay },
  // The attention count on the picture's bottom end corner, inside the picture (the card's frame is right outside it).
  largeAttention: { bottom: spacing.sm, end: spacing.sm, position: 'absolute', zIndex: 5 },
  largePendingRow: { justifyContent: 'center', minHeight: COLLECTION_LARGE_PEOPLE.rowHeight },
  // The small tile's star, a little larger for the larger picture - same top end corner, same nested touch rule.
  largeStarBadge: {
    alignItems: 'center',
    backgroundColor: colors.surface,
    borderRadius: 14,
    height: 28,
    justifyContent: 'center',
    position: 'absolute',
    right: spacing.sm,
    top: spacing.sm,
    width: 28,
    zIndex: 5,
    ...cardShadow,
  },
  // The link card's title type (SavedLinkGridCard styles.title), on one line.
  largeLabel: { color: colors.textPrimary, fontSize: 14, fontWeight: '600' },
  largePendingLabel: { textAlign: 'auto' },
  tileLabel: {
    color: colors.textPrimary,
    fontSize: 13,
    fontWeight: '600',
    textAlign: 'center',
  },
  // [crown] name, centered under the tile icon; the name ellipsizes before the crown does.
  tileNameRow: { justifyContent: 'center', marginTop: spacing.xs + 2, maxWidth: 84 },
  listRow: { alignItems: 'center', backgroundColor: colors.surface, borderRadius: radii.md, flexDirection: 'row', gap: spacing.md, marginBottom: spacing.sm, padding: spacing.sm },
  listName: { color: colors.textPrimary, fontSize: 16, fontWeight: '600' },
  listText: { flex: 1, minWidth: 0 },
  listIconSlot: { position: 'relative' },
  listFavorite: { padding: spacing.sm },
}));

/**
 * The List form keeps the same marker hierarchy as the Grid tile: lock at the icon's top-start,
 * shared at its bottom-start, and every row (owned or shared) has the caller's own favorite star.
 * Like the tile: no link count or participant names - just what identifies the Collection.
 */
function CollectionListRow({ collection, isFavoriteToggleDisabled, isTogglingFavorite, onLongPress, onPress, onToggleFavorite, selection }: CollectionTileProps) {
  const { t } = useTranslation();
  const [starTap, bumpStar] = useStarTap();
  return <Pressable
    accessibilityActions={[{ name: 'options', label: t('collections.collectionActionsA11y') }]}
    accessibilityLabel={attentionLabel(collection, t)}
    accessibilityRole="button"
    delayLongPress={350}
    onAccessibilityAction={event => { if (event.nativeEvent.actionName === 'options') { onLongPress(); } }}
    onLongPress={onLongPress}
    onPress={onPress}
    style={styles.listRow}
  >
    <View style={styles.listIconSlot}>
      <CategoryIconTile collectionId={collection.id} color={collection.color} icon={collection.icon} imageUrl={collection.iconImageUrl} imageVersion={collection.iconImageVersion} size={48} />
      {selection ? <SelectionImageFrame borderRadius={radii.md + 6} markSize={18} selected={selection.selected} /> : null}
      <CollectionStatusBadges isShared={isCollaborative(collection)} size={18} />
    </View>
    <View style={styles.listText}>
      <CollectionNameLabel isLocked={isCollectionLocked(collection)} lockSize={15} name={collection.name} textStyle={styles.listName} />
    </View>
    <CountBadge count={collection.attentionCount ?? 0} testID={`collection-attention-${collection.id}`} />
    <Pressable accessibilityLabel={collection.isFavorite ? t('collections.removeFavorite') : t('collections.addFavorite')} accessibilityRole="button" accessibilityState={{ disabled: isFavoriteToggleDisabled, busy: isTogglingFavorite }} hitSlop={8} onPress={() => { if (isFavoriteToggleDisabled) return; bumpStar(); onToggleFavorite(); }} style={styles.listFavorite}>
      <FavoriteStar active={collection.isFavorite} playToken={starTap} size={20} />
    </Pressable>
    {selection ? <SelectionTouchLayer accessibilityLabel={attentionLabel(collection, t) ?? collection.name} onToggle={selection.onToggle} selected={selection.selected} /> : null}
  </Pressable>;
}

/**
 * A card's spoken name: with attention, its name plus the full count (the badge itself is hidden from
 * assistive technology and caps at 99+); otherwise undefined, so the card's own text is read as before.
 */
function attentionLabel(collection: Collection, t: TFunction): string | undefined {
  const count = collection.attentionCount ?? 0;
  const attention = count > 0 ? t('collections.attentionA11y', { name: collection.name, count }) : undefined;
  // The padlock before the name is decoration: a locked Collection says so in its spoken label.
  const base = isCollectionLocked(collection) ? `${attention ?? collection.name}, ${t('collections.lockedA11y')}` : attention;
  // The crown is decorative: a Collection of mine says so in its spoken label ("내 컬렉션, 이름").
  return isOwnedByMe(collection) ? `${t('collections.myCategoriesTab')}, ${base ?? collection.name}` : base;
}

/** The server's own answer (accessRole) - never inferred from sharing, favorites, roles or who added what. */
function isOwnedByMe(collection: Pick<Collection, 'accessRole'>): boolean {
  return collection.accessRole === 'owner';
}
