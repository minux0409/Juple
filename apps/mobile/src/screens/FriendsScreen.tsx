import { useFocusEffect, useNavigation, useRoute, type RouteProp } from '@react-navigation/native';
import type { NativeStackNavigationProp } from '@react-navigation/native-stack';
import type { RootStackParamList } from '../navigation/RootStack';
import { openCollectionDetailsAction } from '../navigation/collectionNavigation';
import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useMobileAttention, useAttentionSnapshot } from '../attention/attentionContext';
import Clipboard from '@react-native-clipboard/clipboard';
import { ActivityIndicator, FlatList, StyleSheet, Text, useWindowDimensions, View } from 'react-native';
import { Pressable } from '../components/Pressable';
import { usePullToRefresh } from '../components/PullRefreshControl';
import { ThemedTextInput } from '../components/ThemedTextInput';
import { useAuthenticatedApi } from '../api/useAuthenticatedApi';
import { ActionMenuDialog } from '../components/ActionMenuDialog';
import { formatBadgeCount } from '../components/badgeCount';
import { LoadFailureState } from '../components/LoadFailureState';
import { RefreshFailureNotice } from '../components/RefreshFailureNotice';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { useMessageDialog } from '../components/useMessageDialog';
import { savedLinkLayout } from '../components/savedLinkLayout';
import { SwipeableItemRow } from '../components/SwipeableItemRow';
import { useActionAfterMenu } from '../components/useActionAfterMenu';
import { StackScreenSafeArea } from '../components/StackScreenSafeArea';
import { ViewModeToggle } from '../components/ViewModeToggle';
import { AddIconButton } from '../components/AddIconButton';
import { AnimatedFlatList, CollapsibleHeaderLayout, type CollapsibleListBinding } from '../components/CollapsibleHeaderLayout';
import { useViewModePreference, type ViewMode } from '../settings/viewModePreference';
import { UserAvatar } from '../components/UserAvatar';
import { AddFriendModal, getFriendRequestErrorMessage } from '../friends/AddFriendModal';
import { FriendDetailModal } from '../friends/FriendDetailModal';
import { usePersonProfile } from '../friends/PersonProfileModal';
import { formatJupleId } from '../collections/api/collaborationApi';
import { getFriendSearchEmptyState } from '../friends/friendSearchEmptyState';
import { atJupleId, friendPrimaryLabel } from '../friends/friendIdentity';
import {
  acceptFriendRequest,
  cancelFriendRequest,
  declineFriendRequest,
  getFriendRequests,
  getFriends,
  removeFriend,
  type Friend,
  type FriendRequest,
} from '../friends/api/friendsApi';
import { BlockIcon } from '../icons/BlockIcon';
import { CheckIcon } from '../icons/CheckIcon';
import { CloseIcon } from '../icons/CloseIcon';
import { CopyIcon } from '../icons/CopyIcon';
import { TrashIcon } from '../icons/TrashIcon';
import { UserMinusIcon } from '../icons/UserMinusIcon';
import { UserIcon } from '../icons/UserIcon';
import { useFocusedPolling, useLiveRefresh } from '../push/useLiveRefresh';
import { BlockedUsersPanel } from '../safety/BlockedUsersPanel';
import { useBlockPersonFlow } from '../safety/useBlockPersonFlow';
import { collectionFilterColors, colors, ltrTextStyle, minTouchTarget, radii, spacing, themedStyles } from '../theme/tokens';
import { TOUR_TARGETS } from '../tour/tourGuides';
import { useTourTarget } from '../tour/tourTargets';
import { gridListKey, useSavedLinkColumns } from '../layout/responsiveGrid';
import { gridCellBasis, GridRowWidthProvider, useGridRowWidth, useScreenGridRowWidth } from '../layout/gridRowWidth';

const PAGE_LIMIT = 50;
const SEARCH_DEBOUNCE_MS = 300;
/** One line of a friend's memo (12pt text) - reserved even when empty, scaled by the system font scale. */
const NOTE_LINE_HEIGHT = 16;
const ID_LINE_HEIGHT = 16;
/** The gap between two friend cards (List): the compact repeated-item gap, smaller than the controls' gap above the first card. */
const FRIEND_CARD_GAP = spacing.sm;
/** While a sent friend request is waiting (Friends screen open, app in the foreground). */
export const OUTGOING_POLL_INTERVAL_MS = 10_000;
/** Per visit - after that, Push / focus / returning to the app refresh it. */
export const OUTGOING_POLL_MAX_MS = 10 * 60_000;

export type FriendsTab = 'friends' | 'incoming' | 'outgoing' | 'blocked';

/**
 * 친구: an address book of Juple users added by exact Juple ID and mutual consent. Being friends
 * grants nothing - it only makes people easy to find again (e.g. when inviting to a Category).
 *
 * Three tabs over one screen - 친구 | 받은 요청 | 보낸 요청 - with 친구 추가 as the header's [+]. Each
 * tab keeps what it already loaded: switching tabs never reloads or blanks anything. The data is
 * refreshed on focus, pull-to-refresh, a friend Push, a sent request's short re-check, and after
 * each action (only the part that action changed). An action busies only its own row.
 */
export function FriendsScreen() {
  const route = useRoute<RouteProp<RootStackParamList, 'Friends'>>();
  const { t } = useTranslation();
  const tabsTarget = useTourTarget(TOUR_TARGETS.friendsTabs, { radius: radii.md + 2 });
  const navigation = useNavigation<NativeStackNavigationProp<RootStackParamList>>();
  const authenticatedRequest = useAuthenticatedApi();
  const [tab, setTab] = useState<FriendsTab>('friends');
  // The same List/Grid switch and persistence Home/History/Collections use.
  const { viewMode, changeViewMode } = useViewModePreference('friendsViewMode');
  // Responsive Grid (phone: 2 tiles, as always) - see layout/responsiveGrid.
  const columns = useSavedLinkColumns();

  const [friends, setFriends] = useState<readonly Friend[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [hasLoadedFriends, setHasLoadedFriends] = useState(false);
  const [isLoadingFriends, setIsLoadingFriends] = useState(true);
  const [isLoadingMore, setIsLoadingMore] = useState(false);
  const [friendsError, setFriendsError] = useState(false);
  // What the last failed load threw - only to tell "no connection" from "the server failed" in the state shown.
  const [friendsFailure, setFriendsFailure] = useState<unknown>(null);
  const [search, setSearch] = useState('');
  // The (trimmed) query the shown `friends` were loaded for. The empty state is decided from THIS, never from the
  // live text field: right after the text is cleared the list still holds the previous query's result.
  const [loadedQuery, setLoadedQuery] = useState('');
  const loadIdRef = useRef(0);

  const [localRequests, setRequests] = useState<readonly FriendRequest[]>([]);
  const attentionStore = useMobileAttention();
  const attention = useAttentionSnapshot();
  const requests = attentionStore ? attention.friends ?? [] : localRequests;
  const [hasLoadedRequests, setHasLoadedRequests] = useState(false);
  const [requestsError, setRequestsError] = useState(false);
  const [requestsFailure, setRequestsFailure] = useState<unknown>(null);
  const [busyRequestIds, setBusyRequestIds] = useState<ReadonlySet<number>>(() => new Set());
  const busyRequestIdsRef = useRef<Set<number>>(new Set());
  // A next page of friends failed while the loaded ones stay on screen: a non-blocking retry row under them.
  const [loadMoreFailed, setLoadMoreFailed] = useState(false);
  // An operation's result (a request that is no longer open, ...) is a centered message, never an inline red line.
  const { showMessage, messageDialog } = useMessageDialog();

  const [isRefreshing, setIsRefreshing] = useState(false);
  const [selected, setSelected] = useState<Friend | null>(null);
  // A long press (or the swipe) on a friend: the compact action popup, and the delete confirmation it leads to.
  const [menuFriend, setMenuFriend] = useState<Friend | null>(null);
  const [pendingRemoval, setPendingRemoval] = useState<Friend | null>(null);
  // A received request whose X was tapped: rejecting only happens after the confirmation's 거절.
  const [pendingDecline, setPendingDecline] = useState<FriendRequest | null>(null);
  const { afterMenuCloses, onMenuDismiss } = useActionAfterMenu();
  // 사용자 차단 from a friend's menu: the same confirmation and API as a Collection participant's. Blocking ends the friendship on the server,
  // so the person leaves this list at once; the 차단한 사용자 tab reads the server's list when it is opened.
  const { requestBlock, blockDialogs } = useBlockPersonFlow(blocked => {
    setFriends(previous => previous.filter(friend => friend.jupleId !== blocked.jupleId));
  }, { knownNotBlocked: true });
  const [isAddOpen, setIsAddOpen] = useState(false);
  // A request row's person (the whole identity area is the tap target): the same person/friend info as everywhere.
  const { openProfile, profileModal } = usePersonProfile();

  const openAdd = useCallback(() => setIsAddOpen(true), []);
  const renderHeaderRight = useCallback(() => <FriendsAddHeaderButton onPress={openAdd} />, [openAdd]);
  useLayoutEffect(() => {
    navigation.setOptions({ headerRight: renderHeaderRight });
  }, [navigation, renderHeaderRight]);

  const loadFriends = useCallback(
    async (query: string) => {
      const loadId = ++loadIdRef.current;
      setIsLoadingFriends(true);
      try {
        const page = await getFriends(authenticatedRequest, { query: query.trim() || undefined, limit: PAGE_LIMIT });
        if (loadId === loadIdRef.current) {
          setFriends(page.items);
          setLoadedQuery(query.trim());
          setNextCursor(page.nextCursor);
          setHasLoadedFriends(true);
          setFriendsError(false);
        }
      } catch (caughtError) {
        if (loadId === loadIdRef.current) {
          setFriendsError(true);
          setFriendsFailure(caughtError);
        }
      } finally {
        if (loadId === loadIdRef.current) {
          setIsLoadingFriends(false);
        }
      }
    },
    [authenticatedRequest],
  );

  const searchRef = useRef(search);
  searchRef.current = search;
  // Sent requests seen in the last load: one that is gone now was accepted, declined or
  // cancelled - the friend list is reloaded so an accepted one appears there at once.
  const outgoingIdsRef = useRef<ReadonlySet<number>>(new Set());

  const loadRequests = useCallback(async (force = false) => {
    try {
      const loaded = await getFriendRequests(authenticatedRequest, force);
      setRequests(loaded);
      setHasLoadedRequests(true);
      setRequestsError(false);
      const outgoingIds = new Set(loaded.filter(request => request.direction === 'outgoing').map(request => request.requestId));
      const anAnswered = [...outgoingIdsRef.current].some(id => !outgoingIds.has(id));
      outgoingIdsRef.current = outgoingIds;
      if (anAnswered) {
        loadFriends(searchRef.current);
      }
    } catch (caughtError) {
      setRequestsError(true);
      setRequestsFailure(caughtError);
    }
  }, [authenticatedRequest, loadFriends]);

  useEffect(() => {
    if (!route.params?.openRequests) return;
    navigation.setParams({ openRequests: undefined, refreshToken: undefined });
    setTab('incoming');
    loadRequests(true).catch(() => undefined);
  }, [loadRequests, navigation, route.params?.openRequests, route.params?.refreshToken]);

  useFocusEffect(
    useCallback(() => {
      loadFriends(searchRef.current);
      loadRequests();
    }, [loadFriends, loadRequests]),
  );

  // A friend request arriving - or one I sent being accepted/declined - shows up at once while this
  // screen is open (and on returning to the app): an answered request leaves 보낸 요청, and an
  // accepted one appears in the friend list (loadRequests notices the answered one and reloads it).
  useLiveRefresh(event => {
    loadRequests(event !== null);
    if (event === null) {
      loadFriends(searchRef.current);
    }
  }, ['friendRequest', 'friendRequestAnswered', 'friendRequestAccepted', 'friendRequestRejected']);

  // Push can lag (the dispatch Job runs once a minute) or not arrive at all (notifications off).
  // So while this screen is open and I have a sent request waiting for an answer, re-check just
  // the small request list every OUTGOING_POLL_INTERVAL_MS - only in the foreground, never two at
  // once, and for at most OUTGOING_POLL_MAX_MS per visit. No sent request pending: no polling.
  const hasOutgoing = requests.some(request => request.direction === 'outgoing');
  const pollRequests = useCallback(() => loadRequests(true), [loadRequests]);
  useFocusedPolling(pollRequests, {
    enabled: hasOutgoing,
    intervalMs: OUTGOING_POLL_INTERVAL_MS,
    maxDurationMs: OUTGOING_POLL_MAX_MS,
  });

  // Searching (only within my own friends) as the text settles, never per keystroke.
  const isFirstSearchRef = useRef(true);
  useEffect(() => {
    if (isFirstSearchRef.current) {
      isFirstSearchRef.current = false;
      return undefined;
    }
    const timer = setTimeout(() => loadFriends(search), SEARCH_DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [loadFriends, search]);

  const loadMore = () => {
    if (!nextCursor || isLoadingFriends || isLoadingMore) {
      return;
    }
    const loadId = loadIdRef.current;
    setIsLoadingMore(true);
    setLoadMoreFailed(false);
    getFriends(authenticatedRequest, { query: search.trim() || undefined, cursor: nextCursor, limit: PAGE_LIMIT })
      .then(page => {
        if (loadId === loadIdRef.current) {
          setFriends(previous => [...previous, ...page.items.filter(item => !previous.some(existing => existing.friendshipId === item.friendshipId))]);
          setNextCursor(page.nextCursor);
        }
      })
      .catch(() => {
        if (loadId === loadIdRef.current) {
          setLoadMoreFailed(true);
        }
      })
      .finally(() => setIsLoadingMore(false));
  };

  const refresh = async () => {
    setIsRefreshing(true);
    try {
      await Promise.all([loadFriends(searchRef.current), loadRequests(true)]);
    } finally {
      setIsRefreshing(false);
    }
  };

  /** One request's action: that row alone is busy (a second tap on it is ignored); every other row stays usable. */
  const runRequestAction = async (requestId: number, intent: 'answer' | 'cancel', action: () => Promise<void>) => {
    if (busyRequestIdsRef.current.has(requestId)) {
      return;
    }
    busyRequestIdsRef.current.add(requestId);
    setBusyRequestIds(new Set(busyRequestIdsRef.current));
    try {
      await action();
    } catch (caughtError) {
      showMessage(getFriendRequestErrorMessage(caughtError, t, intent), { title: t('friends.requestDialogTitle') });
      // Whatever the server now knows (e.g. they cancelled it meanwhile) replaces the stale row at once.
      dropRequest(requestId);
      loadRequests(true);
    } finally {
      busyRequestIdsRef.current.delete(requestId);
      setBusyRequestIds(new Set(busyRequestIdsRef.current));
    }
  };

  const dropRequest = (requestId: number) => {
    setRequests(previous => previous.filter(request => request.requestId !== requestId));
    if (outgoingIdsRef.current.has(requestId)) {
      outgoingIdsRef.current = new Set([...outgoingIdsRef.current].filter(id => id !== requestId));
    }
  };

  const accept = (request: FriendRequest) =>
    runRequestAction(request.requestId, 'answer', async () => {
      const friend = await acceptFriendRequest(authenticatedRequest, request.requestId);
      dropRequest(request.requestId);
      // In 친구 at once (unless a search is narrowing the list - clearing it reloads anyway).
      if (!searchRef.current.trim()) {
        setFriends(previous => [friend, ...previous.filter(existing => existing.friendshipId !== friend.friendshipId)]);
      }
    });

  const decline = (request: FriendRequest) =>
    runRequestAction(request.requestId, 'answer', async () => {
      await declineFriendRequest(authenticatedRequest, request.requestId);
      dropRequest(request.requestId);
    });

  const cancel = (request: FriendRequest) =>
    runRequestAction(request.requestId, 'cancel', async () => {
      await cancelFriendRequest(authenticatedRequest, request.requestId);
      dropRequest(request.requestId);
    });

  const removeFromList = async (friend: Friend) => {
    try {
      await removeFriend(authenticatedRequest, friend.friendshipId);
      setFriends(previous => previous.filter(existing => existing.friendshipId !== friend.friendshipId));
    } catch {
      // An action's result that needs attention: the shared message dialog, never a red line.
      showMessage(t('friends.actionFallback'));
    }
  };

  const incoming = requests.filter(request => request.direction === 'incoming');
  const outgoing = requests.filter(request => request.direction === 'outgoing');

  const { refreshControl } = usePullToRefresh(isRefreshing, refresh);
  // The friends grid's row width - the content width less the list's padding (see gridRowWidth).
  const friendsRowWidth = useScreenGridRowWidth(styles.friendsListContent);
  const retryBlock = (onRetry: () => void, testID: string, failure: unknown) => (
    <LoadFailureState error={failure} onRetry={onRetry} testID={testID} />
  );

  const renderFriendsList = (list: CollapsibleListBinding) => (
    <GridRowWidthProvider value={friendsRowWidth}>
    <AnimatedFlatList
      ref={list.listRef}
      onScroll={list.onScroll}
      scrollEventThrottle={list.scrollEventThrottle}
      key={gridListKey(viewMode, viewMode === 'grid', columns.grid)}
      contentContainerStyle={[styles.friendsListContent, list.contentInset(friends.length > 0)]}
      data={friends}
      numColumns={viewMode === 'grid' ? columns.grid : 1}
      keyboardShouldPersistTaps="handled"
      keyExtractor={friend => friend.friendshipId.toString()}
      ListEmptyComponent={
        !hasLoadedFriends ? (
          friendsError ? retryBlock(() => loadFriends(searchRef.current), 'friends-error', friendsFailure) : <ActivityIndicator style={styles.loading} testID="friends-loading" />
        ) : loadedQuery !== search.trim() && !friendsError ? (
          // The text changed and its result has not arrived yet: neither "no results" nor "no friends" is true.
          <ActivityIndicator style={styles.loading} testID="friends-loading" />
        ) : getFriendSearchEmptyState({ query: loadedQuery, totalCount: friends.length, filteredCount: friends.length }) === 'noResults' ? (
          <Text style={styles.stateText}>{t('friends.searchEmpty')}</Text>
        ) : (
          <View style={styles.stateBlock} testID="friends-empty">
            <Text style={styles.stateTitle}>{t('friends.empty')}</Text>
            <Text style={styles.stateText}>{t('friends.emptyHint')}</Text>
            <Pressable accessibilityRole="button" onPress={() => setIsAddOpen(true)} style={styles.primaryButton} testID="friends-empty-add">
              <Text style={styles.primaryLabel}>{t('friends.add')}</Text>
            </Pressable>
          </View>
        )
      }
      ListFooterComponent={
        isLoadingMore ? (
          <ActivityIndicator style={styles.loading} />
        ) : loadMoreFailed ? (
          <RefreshFailureNotice onRetry={loadMore} testID="friends-more-failure" />
        ) : undefined
      }
      ListHeaderComponent={
        <View>
          {/* Friends are already listed and a refresh failed: keep them, with a compact retry row (not a full failure state). */}
          {hasLoadedFriends && friendsError ? <RefreshFailureNotice onRetry={() => loadFriends(searchRef.current)} testID="friends-stale" /> : null}
        </View>
      }
      onEndReached={loadMore}
      onEndReachedThreshold={0.5}
      refreshControl={list.withRefreshOffset(refreshControl)}
      renderItem={({ item }) => (
        <FriendRow
          friend={item}
          layout={viewMode}
          onLongPress={() => setMenuFriend(item)}
          onPress={() => setSelected(item)}
          onSwipeDelete={() => setPendingRemoval(item)}
        />
      )}
      testID="friends-list"
    />
    </GridRowWidthProvider>
  );

  // Fixed under the tabs (never inside the scrolling list): the friend search and the List / Grid switch stay put while the friends scroll.
  const friendsSearchRow = (
    <View style={styles.fixedSearch}>
      <View style={[styles.searchRow, viewMode === 'list' && styles.searchRowList]} testID="friends-search-row">
        <View style={styles.searchField}>
          {/* A person glyph inside the field - decoration, not a control (a tap there reaches the input). */}
          <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" pointerEvents="none" style={styles.searchIcon} testID="friends-search-icon">
            <UserIcon color={colors.textSecondary} size={18} />
          </View>
          <ThemedTextInput
            accessibilityLabel={t('friends.search')}
            autoCorrect={false}
            onChangeText={setSearch}
            placeholder={t('friends.search')}
            style={styles.searchInput}
            testID="friends-search"
            value={search}
          />
        </View>
        <ViewModeToggle matchSearchHeight onChange={changeViewMode} value={viewMode} />
      </View>
    </View>
  );

  const requestList = (direction: 'incoming' | 'outgoing', data: readonly FriendRequest[]) => (
    <FlatList
      contentContainerStyle={styles.listContent}
      data={data}
      keyExtractor={request => request.requestId.toString()}
      ListEmptyComponent={
        !hasLoadedRequests ? (
          requestsError ? retryBlock(loadRequests, `friends-${direction}-error`, requestsFailure) : <ActivityIndicator style={styles.loading} testID={`friends-${direction}-loading`} />
        ) : (
          <View style={styles.stateBlock} testID={`friends-${direction}-empty`}>
            <Text style={styles.stateTitle}>{t(direction === 'incoming' ? 'friends.incomingEmpty' : 'friends.outgoingEmpty')}</Text>
          </View>
        )
      }
      ListHeaderComponent={
        <View>
          {hasLoadedRequests && requestsError ? <RefreshFailureNotice onRetry={loadRequests} testID="friends-requests-stale" /> : null}
        </View>
      }
      refreshControl={refreshControl}
      renderItem={({ item }) => (
        <RequestRow
          isBusy={busyRequestIds.has(item.requestId)}
          onAccept={() => accept(item)}
          onCancel={() => cancel(item)}
          onDecline={() => setPendingDecline(item)}
          onOpenPerson={() => openProfile({ jupleId: item.jupleId, displayName: item.displayName, profileImageUrl: item.profileImageUrl, profileImageVersion: item.profileImageVersion })}
          request={item}
        />
      )}
      testID={`friends-${direction}-list`}
    />
  );

  const tabs: readonly { readonly key: FriendsTab; readonly label: string; readonly count?: number; readonly emphasized?: boolean }[] = [
    { key: 'friends', label: t('friends.title') },
    { key: 'incoming', label: t('friends.tabIncoming'), count: incoming.length, emphasized: true },
    { key: 'outgoing', label: t('friends.tabOutgoing'), count: outgoing.length },
    { key: 'blocked', label: t('safety.blockedUsers') },
  ];

  const tabBarElement = (
  <View {...tabsTarget} accessibilityRole="tablist" style={styles.tabBar} testID="friends-tabs">
    {tabs.map(entry => {
      const isSelected = tab === entry.key;
      const count = entry.count ?? 0;
      return (
        <Pressable
          accessibilityLabel={count > 0 ? `${entry.label} ${count}` : entry.label}
          accessibilityRole="tab"
          accessibilityState={{ selected: isSelected }}
          key={entry.key}
          onPress={() => setTab(entry.key)}
          style={[styles.tab, isSelected && styles.tabSelected]}
          testID={`friends-tab-${entry.key}`}
        >
          <Text numberOfLines={2} style={[styles.tabLabel, isSelected && styles.tabLabelSelected]}>{entry.label}</Text>
          {count > 0 ? (
            <View style={[styles.tabBadge, entry.emphasized ? styles.tabBadgeEmphasized : styles.tabBadgeMuted]}>
              <Text
                style={[styles.tabBadgeText, entry.emphasized ? styles.tabBadgeTextEmphasized : styles.tabBadgeTextMuted]}
                testID={`friends-tab-${entry.key}-count`}
              >
                {formatBadgeCount(count)}
              </Text>
            </View>
          ) : null}
        </Pressable>
      );
    })}
  </View>
  );

  return (
    <StackScreenSafeArea style={styles.safeArea}>
      {tab === 'friends' ? (
        // 친구: the tab menu scrolls away with the friends, the search / view switch stays at the top.
        <CollapsibleHeaderLayout collapsible={tabBarElement} pinned={friendsSearchRow} resetKey={`${tab}:${gridListKey(viewMode, viewMode === 'grid', columns.grid)}`} testID="friends-fixed-header">
          {renderFriendsList}
        </CollapsibleHeaderLayout>
      ) : (
        <>
          {tabBarElement}
          {tab === 'incoming' ? requestList('incoming', incoming) : tab === 'outgoing' ? requestList('outgoing', outgoing) : <BlockedUsersPanel />}
        </>
      )}

      <FriendDetailModal
        friend={selected}
        onOpenCollection={collectionId => {
          setSelected(null);
          navigation.dispatch(openCollectionDetailsAction({ collectionId }));
        }}
        onChanged={updated => {
          setFriends(previous => previous.map(friend => (friend.friendshipId === updated.friendshipId ? updated : friend)));
          setSelected(updated);
        }}
        onBlock={friend => {
          setSelected(null);
          requestBlock({ jupleId: friend.jupleId, name: friendPrimaryLabel(friend) });
        }}
        onClose={() => setSelected(null)}
        onRemoved={friendshipId => {
          setFriends(previous => previous.filter(friend => friend.friendshipId !== friendshipId));
          setSelected(null);
        }}
      />
      <ActionMenuDialog
        actions={menuFriend ? [
          {
            label: t('profile.copyJupleId'),
            icon: CopyIcon,
            onPress: () => {
              const friend = menuFriend;
              afterMenuCloses(() => setMenuFriend(null), () => Clipboard.setString(atJupleId(friend.jupleId)));
            },
          },
          {
            label: t('friends.remove'),
            icon: UserMinusIcon,
            destructive: true,
            onPress: () => {
              const friend = menuFriend;
              afterMenuCloses(() => setMenuFriend(null), () => setPendingRemoval(friend));
            },
          },
          {
            label: t('safety.blockUserAction'),
            icon: BlockIcon,
            destructive: true,
            onPress: () => {
              const friend = menuFriend;
              afterMenuCloses(() => setMenuFriend(null), () => requestBlock({ jupleId: friend.jupleId, name: friendPrimaryLabel(friend) }));
            },
          },
        ] : []}
        cancelLabel={t('common.cancel')}
        onCancel={() => setMenuFriend(null)}
        onDismiss={onMenuDismiss}
        title={menuFriend ? friendPrimaryLabel(menuFriend) : undefined}
        visible={menuFriend !== null}
      />
      {messageDialog}
      {blockDialogs}
      <ConfirmDialog
        cancelLabel={t('common.cancel')}
        confirmLabel={t('friends.remove')}
        message={t('friends.removeConfirmMessage')}
        onCancel={() => setPendingRemoval(null)}
        onConfirm={() => {
          const friend = pendingRemoval;
          setPendingRemoval(null);
          if (friend) {
            removeFromList(friend).catch(() => undefined);
          }
        }}
        title={t('friends.removeConfirmTitle')}
        visible={pendingRemoval !== null}
      />
      <ConfirmDialog
        cancelLabel={t('common.cancel')}
        confirmLabel={t('collaboration.decline')}
        destructive
        message={t('friends.declineConfirmMessage')}
        onCancel={() => setPendingDecline(null)}
        onConfirm={() => {
          const request = pendingDecline;
          setPendingDecline(null);
          if (request) {
            decline(request).catch(() => undefined);
          }
        }}
        title={t('friends.declineConfirmTitle')}
        visible={pendingDecline !== null}
      />
      {profileModal}
      <AddFriendModal
        friends={friends}
        onClose={() => setIsAddOpen(false)}
        onRequestSent={request => {
          setRequests(previous => [request, ...previous.filter(existing => existing.requestId !== request.requestId)]);
          outgoingIdsRef.current = new Set([...outgoingIdsRef.current, request.requestId]);
        }}
        onShowIncoming={() => {
          setIsAddOpen(false);
          setTab('incoming');
        }}
        onStale={() => {
          loadRequests(true);
          loadFriends(searchRef.current);
        }}
        requests={requests}
        visible={isAddOpen}
      />
    </StackScreenSafeArea>
  );
}

/** 친구 추가 - the header's [+], labelled for assistive technology. */
function FriendsAddHeaderButton({ onPress }: { readonly onPress: () => void }) {
  const { t } = useTranslation();
  return (
    <AddIconButton
      compact
      accessibilityLabel={t('friends.add')}
      accessibilityRole="button"
      onPress={onPress}
      testID="friends-add-open"
    />
  );
}

/**
 * A friend: photo, name, and my memo on one line beneath it. No Juple ID and no chevron (the ID is in
 * the detail and in the long-press menu; a friend without a nickname shows it as the name, since a
 * row needs one). The memo line is always reserved - even with no memo - so every row/tile of the
 * list has the same height. Tap opens the friend; long press opens the compact action popup; in List
 * a left swipe reveals 삭제. Grid is a centered 2-column tile with the same content.
 */
function FriendRow({ friend, layout, onPress, onLongPress, onSwipeDelete }: {
  readonly friend: Friend;
  readonly layout: ViewMode;
  readonly onPress: () => void;
  readonly onLongPress: () => void;
  readonly onSwipeDelete: () => void;
}) {
  const { fontScale } = useWindowDimensions();
  const { grid: gridColumns } = useSavedLinkColumns();
  const rowWidth = useGridRowWidth();
  const hasNickname = !!friend.displayName?.trim();
  const isGrid = layout === 'grid';
  const avatar = <UserAvatar displayName={friend.displayName} imageUrl={friend.profileImageUrl} imageVersion={friend.profileImageVersion} jupleId={friend.jupleId} size={isGrid ? 56 : 44} />;
  const texts = (
    <>
      <Text numberOfLines={1} style={[styles.name, !hasNickname && ltrTextStyle, isGrid && styles.tileText]}>{friendPrimaryLabel(friend)}</Text>
      {/* Grid: name / @ID / memo, each on one reserved line (an empty one keeps its height, so every tile is the same size).
          The ID is never made up: no ID, an empty line. List shows the ID as its trailing column instead. */}
      {isGrid ? (
        <Text
          numberOfLines={1}
          style={[styles.tileId, ltrTextStyle, { minHeight: ID_LINE_HEIGHT * fontScale }]}
          testID={`friend-${friend.friendshipId}-id`}
        >
          {friend.jupleId ? atJupleId(friend.jupleId) : ''}
        </Text>
      ) : null}
      <Text
        numberOfLines={1}
        style={[styles.note, { minHeight: NOTE_LINE_HEIGHT * fontScale }, isGrid && styles.tileText]}
        testID={`friend-${friend.friendshipId}-note`}
      >
        {friend.myNote ?? ''}
      </Text>
    </>
  );
  if (isGrid) {
    return (
      <View style={[styles.tileCell, { flexBasis: gridCellBasis(rowWidth, gridColumns), maxWidth: gridCellBasis(rowWidth, gridColumns) }]}>
        <Pressable
          accessibilityLabel={friendPrimaryLabel(friend)}
          accessibilityRole="button"
          onLongPress={onLongPress}
          onPress={onPress}
          style={({ pressed }) => [styles.tile, pressed && styles.rowPressed]}
          testID={`friend-${friend.friendshipId}`}
        >
          {avatar}
          <View style={styles.tileBody}>{texts}</View>
        </Pressable>
      </View>
    );
  }
  return (
    <SwipeableItemRow
      accessibilityLabel={friendPrimaryLabel(friend)}
      containerStyle={[savedLinkLayout.card, styles.friendCard]}
      onDelete={onSwipeDelete}
      onLongPress={onLongPress}
      onPress={onPress}
      testID={`friend-${friend.friendshipId}`}
    >
      <View style={styles.row}>
        {avatar}
        <View style={styles.rowText}>{texts}</View>
        {/* Trailing identity column, vertically centered (the memo keeps the whole line under the name) - always shown, even when the name falls back to the ID. */}
        {friend.jupleId ? (
          <Text numberOfLines={1} style={[styles.trailingId, ltrTextStyle]} testID={`friend-${friend.friendshipId}-id`}>{formatJupleId(friend.jupleId)}</Text>
        ) : null}
      </View>
    </SwipeableItemRow>
  );
}

/**
 * A request, as one Juple card (surface, subtle border, rounded - the same family as a friend card; no divider lines).
 * Received: who, @Juple ID and 받은 요청, then compact icon-only [거절] [수락] at the end of the same row. Sent: who,
 * @Juple ID and 요청 대기 중, with an icon-only trash at the end (요청 취소). Every action keeps a 44dp target.
 */
function RequestRow({ request, isBusy, onAccept, onDecline, onCancel, onOpenPerson }: {
  readonly request: FriendRequest;
  readonly onOpenPerson: () => void;
  readonly isBusy: boolean;
  readonly onAccept: () => void;
  readonly onDecline: () => void;
  readonly onCancel: () => void;
}) {
  const { t } = useTranslation();
  const hasNickname = !!request.displayName?.trim();
  const name = friendPrimaryLabel(request);
  const isIncoming = request.direction === 'incoming';
  return (
    <View style={styles.requestCard} testID={`friends-${request.direction}-${request.requestId}`}>
      {/* A received request is answered with 수락 / 거절 only: its person is not a button (the person sheet there offers just 신고 / 차단,
          which is not what this row is for). A sent request keeps its person sheet. */}
      <Pressable accessibilityLabel={`${name}, ${t('friends.personTitle')}`} accessibilityRole={isIncoming ? undefined : 'button'} disabled={isIncoming} onPress={onOpenPerson} style={styles.requestIdentity} testID={`friends-${request.direction}-person-${request.requestId}`}>
        <UserAvatar displayName={request.displayName} imageUrl={request.profileImageUrl} imageVersion={request.profileImageVersion} jupleId={request.jupleId} size={44} />
        <View style={styles.rowText}>
          <Text numberOfLines={1} style={[styles.name, !hasNickname && ltrTextStyle]}>{name}</Text>
          {hasNickname ? <Text numberOfLines={1} style={[styles.meta, ltrTextStyle]}>{atJupleId(request.jupleId)}</Text> : null}
          <Text numberOfLines={1} style={styles.pending} testID={`friends-${request.direction}-status-${request.requestId}`}>
            {isIncoming ? t('friends.tabIncoming') : t('friends.requestPending')}
          </Text>
        </View>
        {isBusy ? <ActivityIndicator size="small" testID={`friends-request-busy-${request.requestId}`} /> : null}
      </Pressable>
      {isIncoming ? (
        <View style={styles.requestActions}>
          <Pressable
            accessibilityLabel={t('friends.declineA11y', { name })}
            accessibilityRole="button"
            accessibilityState={{ disabled: isBusy }}
            disabled={isBusy}
            onPress={onDecline}
            style={[styles.iconAction, styles.declineAction, isBusy && styles.disabled]}
            testID={`friends-decline-${request.requestId}`}
          >
            <CloseIcon color={colors.textPrimary} size={20} />
          </Pressable>
          <Pressable
            accessibilityLabel={t('friends.acceptA11y', { name })}
            accessibilityRole="button"
            accessibilityState={{ disabled: isBusy }}
            disabled={isBusy}
            onPress={onAccept}
            style={[styles.iconAction, styles.acceptAction, isBusy && styles.disabled]}
            testID={`friends-accept-${request.requestId}`}
          >
            <CheckIcon color={colors.surface} size={20} />
          </Pressable>
        </View>
      ) : (
        <Pressable
          accessibilityLabel={t('friends.cancelA11y', { name })}
          accessibilityRole="button"
          accessibilityState={{ disabled: isBusy }}
          disabled={isBusy}
          hitSlop={4}
          onPress={onCancel}
          style={[styles.iconAction, isBusy && styles.disabled]}
          testID={`friends-cancel-${request.requestId}`}
        >
          <TrashIcon color={colors.destructiveText} size={20} />
        </Pressable>
      )}
    </View>
  );
}

const styles = themedStyles(() => ({
  safeArea: { backgroundColor: colors.background, flex: 1 },
  // A 2x2 menu (친구 | 받은 요청 / 보낸 요청 | 차단한 사용자): four equal cells, two per row.
  tabBar: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: spacing.sm,
    marginHorizontal: spacing.xl,
    marginTop: spacing.md,
  },
  // The same cell as the Collections screen's filter buttons (CollectionsScreen filterCell / filterLabel): height, padding, radius,
  // border and the selected / unselected colors are those values, so the two screens' buttons are identical.
  tab: {
    alignItems: 'center',
    backgroundColor: collectionFilterColors.unselectedBackground,
    borderColor: collectionFilterColors.unselectedBorder,
    borderRadius: radii.md + 2,
    borderWidth: 1,
    flexBasis: '45%',
    flexDirection: 'row',
    flexGrow: 1,
    gap: spacing.xs,
    justifyContent: 'center',
    minHeight: minTouchTarget - 4,
    minWidth: 0,
    paddingHorizontal: spacing.sm,
    paddingVertical: spacing.xs,
  },
  tabSelected: { backgroundColor: collectionFilterColors.selectedBackground, borderColor: collectionFilterColors.selectedBorder },
  tabLabel: { color: collectionFilterColors.unselectedText, flexShrink: 1, fontSize: 13, fontWeight: '600', textAlign: 'center' },
  tabLabelSelected: { color: collectionFilterColors.selectedText, fontWeight: '700' },
  tabBadge: { alignItems: 'center', borderRadius: 10, flexShrink: 0, justifyContent: 'center', minWidth: 20, paddingHorizontal: 5 },
  tabBadgeEmphasized: { backgroundColor: colors.brand },
  tabBadgeMuted: { backgroundColor: colors.border },
  tabBadgeText: { fontSize: 12, fontWeight: '700', lineHeight: 20 },
  tabBadgeTextEmphasized: { color: colors.onBrand },
  tabBadgeTextMuted: { color: colors.textSecondary },
  listContent: { flexGrow: 1, paddingBottom: spacing.xl, paddingHorizontal: spacing.xl, paddingTop: spacing.md },
  // The friends list starts right under the fixed search row (its own bottom margin is the gap).
  friendsListContent: { flexGrow: 1, paddingBottom: spacing.xl, paddingHorizontal: spacing.xl },
  fixedSearch: { marginHorizontal: spacing.xl, marginTop: spacing.md },
  searchRow: { alignItems: 'stretch', flexDirection: 'row', gap: spacing.sm, marginBottom: spacing.xs },
  searchRowList: { marginBottom: spacing.md },
  searchField: { flex: 1, justifyContent: 'center', minWidth: 0 },
  searchIcon: { alignItems: 'center', bottom: 0, justifyContent: 'center', position: 'absolute', start: spacing.md, top: 0, zIndex: 1 },
  searchInput: {
    backgroundColor: colors.surface,
    borderColor: colors.inputBorder,
    borderRadius: radii.md + 4,
    borderWidth: 1,
    color: colors.textPrimary,
    fontSize: 16,
    minHeight: minTouchTarget,
    minWidth: 0,
    paddingEnd: spacing.md,
    paddingStart: spacing.md + 18 + spacing.sm,
  },
  // Rows are set apart by a hairline, not boxed cards.
  row: {
    alignItems: 'center',
    flexDirection: 'row',
    gap: spacing.md,
    padding: spacing.md,
  },
  // List cards sit closer together than the controls sit above the first one (the section gap is searchRowList).
  friendCard: { marginBottom: FRIEND_CARD_GAP },
  trailingId: { color: colors.textSecondary, flexShrink: 0, fontSize: 12, maxWidth: '38%' },
  rowPressed: { opacity: 0.6 },
  // Grid: 2 columns of centered tiles - the same card family as the List rows and Home's saved links (surface, hairline border, card radius).
  tileCell: { flexBasis: '50%', maxWidth: '50%', padding: spacing.xs },
  tile: { alignItems: 'center', backgroundColor: colors.surface, borderColor: colors.inputBorder, borderRadius: radii.lg, borderWidth: StyleSheet.hairlineWidth, gap: spacing.sm, minHeight: minTouchTarget + 60, paddingHorizontal: spacing.sm, paddingVertical: spacing.md },
  tileBody: { alignSelf: 'stretch', minWidth: 0 },
  tileText: { textAlign: 'center' },
  tileId: { color: colors.textSecondary, fontSize: 12, lineHeight: ID_LINE_HEIGHT, marginTop: 2, textAlign: 'center' },
  rowText: { flex: 1, minWidth: 0 },
  name: { color: colors.textPrimary, fontSize: 16, fontWeight: '700' },
  meta: { color: colors.textSecondary, fontSize: 13, marginTop: 2 },
  note: { color: colors.textSecondary, fontSize: 12, lineHeight: NOTE_LINE_HEIGHT, marginTop: 2, opacity: 0.85 },
  pending: { color: colors.textSecondary, fontSize: 12, fontWeight: '600', marginTop: 2 },
  // A request card: the friend card's surface (white, subtle hairline border, rounded), ~8dp apart, clipped to its shape.
  requestCard: {
    alignItems: 'center',
    backgroundColor: colors.surface,
    borderColor: colors.inputBorder,
    borderRadius: radii.lg,
    borderWidth: StyleSheet.hairlineWidth,
    flexDirection: 'row',
    gap: spacing.sm,
    marginBottom: FRIEND_CARD_GAP,
    overflow: 'hidden',
    paddingHorizontal: spacing.md,
    paddingVertical: spacing.sm,
  },
  // The identity takes the room (and shrinks for a long name); the actions keep their 44dp targets at the end.
  requestIdentity: { alignItems: 'center', flex: 1, flexDirection: 'row', gap: spacing.md, minWidth: 0 },
  requestActions: { flexDirection: 'row', flexShrink: 0, gap: spacing.xs },
  iconAction: { alignItems: 'center', borderRadius: minTouchTarget / 2, height: minTouchTarget, justifyContent: 'center', width: minTouchTarget },
  declineAction: { borderColor: colors.border, borderWidth: 1 },
  acceptAction: { backgroundColor: colors.brand },
  primaryButton: { alignItems: 'center', backgroundColor: colors.brand, borderRadius: radii.md, justifyContent: 'center', minHeight: minTouchTarget, paddingHorizontal: spacing.md },
  primaryLabel: { color: colors.onBrand, fontSize: 14, fontWeight: '700', textAlign: 'center' },
  disabled: { opacity: 0.45 },
  loading: { paddingVertical: spacing.xl },
  stateBlock: { alignItems: 'center', gap: spacing.sm, paddingHorizontal: spacing.lg, paddingVertical: spacing.xl * 2 },
  stateTitle: { color: colors.textPrimary, fontSize: 15, fontWeight: '700', textAlign: 'center' },
  stateText: { color: colors.textSecondary, fontSize: 14, textAlign: 'center' },
}));
