import { notifyJoinRequestWithdrawn } from '../../collections/joinRequestChanges';
import { TabScreenSafeArea } from '../../components/TabScreenSafeArea';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { BrokenLinkIcon } from '../../icons/BrokenLinkIcon';
import { LoadFailureState } from '../../components/LoadFailureState';
import { RefreshFailureNotice } from '../../components/RefreshFailureNotice';
import { InfoIcon } from '../../icons/InfoIcon';
import { KeyIcon } from '../../icons/KeyIcon';
import { CollectionStatusBadges, STATUS_BADGE_CORNER_OFFSET } from '../../collections/CollectionStatusBadges';
import { CrownIcon } from '../../icons/CrownIcon';
import { StarIcon } from '../../icons/StarIcon';
import { AddIconButton } from '../../components/AddIconButton';
import { ViewModeToggle } from '../../components/ViewModeToggle';
import { spacing } from '../../theme/tokens';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { Dimensions, FlatList, Image, InputAccessoryView, Linking, Platform, RefreshControl, StyleSheet, Text, TextInput } from 'react-native';
import { collectionFilterColors } from '../../theme/tokens';
import i18n from '../../i18n';
import { CategoryIconTile } from '../../collections/CategoryIconTile';
import { CollectionsScreen } from '../CollectionsScreen';
import { AttentionContext } from '../../attention/attentionContext';
import { createMobileAttentionStore, type MobileAttentionStore } from '../../attention/mobileAttention';
import { ThemedTextInput } from '../../components/ThemedTextInput';
import {
  cancelMyJoinRequest,
  createCollection,
  getCollections,
  getCollectionSuggestions,
  getMyPendingSubmissionTotal,
  listMyJoinRequests,
  setCollectionFavorite,
  type Collection,
  type GetCollectionsOptions,
} from '../../collections/api/collectionsApi';
import {
  acceptCollectionInvitation,
  declineCollectionInvitation,
  getReceivedCollectionInvitations,
  type ReceivedCollectionInvitation,
} from '../../collections/api/collaborationApi';
import { ApiError } from '../../api/ApiError';
import { ReceivedInvitationsSheet } from '../../collections/ReceivedInvitationsSheet';
import { emitSocialPushEvent } from '../../push/pushEvents';
import { emitCollectionNewLinksRead } from '../../notifications/notificationState';
import { HeartIcon } from '../../icons/HeartIcon';
import { ChevronIcon } from '../../icons/ChevronIcon';
import { FolderIcon } from '../../icons/FolderIcon';
import { getMyProfile } from '../../api/profileApi';
import { UserAvatar } from '../../components/UserAvatar';
import { OwnerCrown } from '../../collections/OwnerCrown';
import { PARTICIPANT_STACK_GEOMETRY } from '../../components/ParticipantAvatarStack';
import { edgeAlignedCellPadding, savedLinkGridLayout } from '../../components/SavedLinkGridCard';
import { GRID_CARD_PADDING_H } from '../../components/savedLinkLayout';

// A module-level mock (not a fresh `jest.fn()` returned from the factory on every call) so tests
// can assert on it directly - matches the pattern already used for route-prop screens
// (see CollectionDetailsScreen.test.tsx's own `navigation` constant).
const mockNavigate = jest.fn();
const mockSetParams = jest.fn();
const mockNavigation = { navigate: mockNavigate, setParams: mockSetParams };
let mockRouteParams: { refreshToken?: number; filter?: 'shared'; openShareRequests?: boolean } | undefined;

jest.mock('@react-navigation/native', () => ({
  useNavigation: () => mockNavigation,
  useRoute: () => ({ params: mockRouteParams }),
  useFocusEffect: (callback: () => void | (() => void)) => {
    const React = require('react');
    React.useEffect(() => {
      return callback();
    }, [callback]);
  },
}));

jest.mock('@react-navigation/bottom-tabs', () => ({
  useBottomTabBarHeight: () => 80,
}));

jest.mock('react-native-safe-area-context', () => ({
  SafeAreaView: ({ children }: { children: React.ReactNode }) => children,
  useSafeAreaInsets: () => ({ top: 0, right: 0, bottom: 0, left: 0 }),
}));

jest.mock('../../collections/api/collectionsApi');
// The signed-in person's own profile (the existing My Page read) - the large cards add them to a shared Collection's people.
jest.mock('../../api/profileApi', () => ({
  ...jest.requireActual('../../api/profileApi'),
  getMyProfile: jest.fn().mockResolvedValue({ jupleId: 'ME000001', displayName: '나', profileImageUrl: null, profileImageVersion: null }),
}));
jest.mock('../../collections/api/collaborationApi', () => ({
  ...jest.requireActual('../../collections/api/collaborationApi'),
  getReceivedCollectionInvitations: jest.fn().mockResolvedValue([]),
  acceptCollectionInvitation: jest.fn(),
  declineCollectionInvitation: jest.fn(),
}));

function makeCollection(overrides: Partial<Collection>): Collection {
  return {
    id: 1,
    name: 'Collection',
    isFavorite: false,
    itemCount: 0,
    createdAtUtc: new Date().toISOString(),
    updatedAtUtc: new Date().toISOString(),
    icon: 'Folder',
    color: null,
    ...overrides,
  };
}

const ownedCollection = makeCollection({ id: 1, name: 'All A', isFavorite: true, accessRole: 'owner' });
const sharedCollection = makeCollection({
  id: 2,
  name: 'All B',
  isFavorite: false,
  accessRole: 'contributor',
  ownerJupleId: 'K7MP4Q8N',
  participantPreview: [
    { jupleId: 'K7MP4Q8N', displayName: '피카츄', role: 'owner' },
    { jupleId: 'CNTRB234', displayName: null, role: 'contributor' },
  ],
  otherParticipantCount: 4,
});
const allCollections = [ownedCollection, sharedCollection];
const favoriteCollections = [ownedCollection];

/** The server does the scoping - the screen only ever asks for one scope per filter. */
function setUpGetCollectionsMock(): void {
  jest.mocked(getMyPendingSubmissionTotal).mockResolvedValue(0);
  jest.mocked(listMyJoinRequests).mockResolvedValue([]);
  jest.mocked(getCollections).mockImplementation(
    async (_request, options: GetCollectionsOptions = {}) => {
      switch (options.scope) {
        case 'favorites':
          return { items: favoriteCollections, nextCursor: null };
        case 'owned':
          return { items: [ownedCollection], nextCursor: null };
        case 'shared':
          return { items: [sharedCollection], nextCursor: null };
        default:
          return { items: allCollections, nextCursor: null };
      }
    },
  );
}

async function selectFilter(renderer: ReactTestRenderer.ReactTestRenderer, filter: string) {
  await act(async () => {
    renderer.root.findByProps({ testID: `collections-filter-${filter}` }).props.onPress();
  });
}

async function renderScreen(attention?: MobileAttentionStore) {
  let renderer!: ReactTestRenderer.ReactTestRenderer;
  await act(async () => {
    renderer = ReactTestRenderer.create(attention ? <AttentionContext.Provider value={attention}><CollectionsScreen /></AttentionContext.Provider> : <CollectionsScreen />);
  });
  return renderer;
}

/** The create dialog's name field (the screen's own search field is a second TextInput). */
const createNameInput = (renderer: ReactTestRenderer.ReactTestRenderer) =>
  renderer.root.findAllByType(TextInput).filter(input => input.props.testID !== 'collections-search')[0];

describe('CollectionsScreen - refresh spinner (iOS stuck spinner after coming back from a Collection)', () => {
  const originalOS = Platform.OS;
  beforeEach(() => {
    Object.defineProperty(Platform, 'OS', { value: 'ios', configurable: true });
    setUpGetCollectionsMock();
  });
  afterEach(() => {
    Object.defineProperty(Platform, 'OS', { value: originalOS, configurable: true });
    jest.clearAllMocks();
  });
  const nativeSpinner = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findByType(RefreshControl).props.refreshing;

  it('keeps add in the title and puts the stretching view controls after search in one row', async () => {
    const renderer = await renderScreen();
    const add = renderer.root.findByType(AddIconButton);
    expect(add.props.accessibilityLabel).toBe(i18n.t('collections.create'));
    expect(add.parent!.findAllByType(ViewModeToggle)).toHaveLength(0);
    const row = renderer.root.findAll(node => typeof node.type === 'string' && node.props.testID === 'collections-search-row')[0];
    expect(StyleSheet.flatten(row.props.style)).toMatchObject({ alignItems: 'stretch', flexDirection: 'row', gap: spacing.sm });
    expect(StyleSheet.flatten((row.children[0] as ReactTestRenderer.ReactTestInstance).props.style)).toMatchObject({ flex: 1, minWidth: 0 });
    const controls = row.findByType(ViewModeToggle);
    expect(controls.props.matchSearchHeight).toBe(true);
    const order = renderer.root.findAll(node => typeof node.type === 'string' && ['collections-view-controls', 'collections-search'].includes(node.props.testID)).map(node => node.props.testID);
    expect(order).toEqual(['collections-search', 'collections-view-controls']);
    act(() => controls.props.onChange('list'));
    expect(renderer.root.findByType(FlatList).props.numColumns).toBe(1);
  });
  const deferred = <T,>() => {
    let resolve!: (value: T) => void;
    let reject!: (error: unknown) => void;
    const promise = new Promise<T>((res, rej) => { resolve = res; reject = rej; });
    return { promise, resolve, reject };
  };

  it('the focus reload (return from a Collection) never turns the native spinner on, while it runs or after it ends', async () => {
    const pending = deferred<Awaited<ReturnType<typeof getCollections>>>();
    jest.mocked(getCollections).mockReturnValueOnce(pending.promise);
    const renderer = await renderScreen();
    expect(nativeSpinner(renderer)).toBe(false); // the request is still running
    await act(async () => { pending.resolve({ items: favoriteCollections, nextCursor: null }); });
    expect(nativeSpinner(renderer)).toBe(false);
    act(() => renderer.unmount());
  });

  it('a pull shows the one native spinner only while its request runs - on success and on a network failure - and no loading row', async () => {
    const renderer = await renderScreen();
    const pull = () => act(() => renderer.root.findByType(RefreshControl).props.onRefresh());
    const hasRow = () => renderer.root.findAll(node => node.props.testID === 'pull-refresh-row').length > 0;

    const ok = deferred<Awaited<ReturnType<typeof getCollections>>>();
    jest.mocked(getCollections).mockReturnValueOnce(ok.promise);
    pull();
    expect(nativeSpinner(renderer)).toBe(true);
    expect(hasRow()).toBe(false);
    await act(async () => { ok.resolve({ items: favoriteCollections, nextCursor: null }); });
    expect(nativeSpinner(renderer)).toBe(false);

    const failing = deferred<Awaited<ReturnType<typeof getCollections>>>();
    jest.mocked(getCollections).mockReturnValueOnce(failing.promise);
    pull();
    expect(nativeSpinner(renderer)).toBe(true);
    await act(async () => { failing.reject(new ApiError('unavailable', 503)); });
    expect(hasRow()).toBe(false);
    expect(nativeSpinner(renderer)).toBe(false);
    expect(renderer.root.findAllByProps({ testID: 'collections-refresh-failure' }).length).toBeGreaterThan(0);
    act(() => renderer.unmount());
  });
});

describe('CollectionsScreen filters', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  it('shows four same-level filters and opens on 즐겨찾기 (favorites), asking the server for scope=favorites', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();

    for (const filter of ['all', 'favorites', 'owned', 'shared']) {
      expect(renderer.root.findByProps({ testID: `collections-filter-${filter}` })).toBeTruthy();
    }
    expect(renderer.root.findByProps({ testID: 'collections-filter-favorites' }).props.accessibilityState).toEqual({ selected: true });
    expect(renderer.root.findByProps({ testID: 'collections-filter-all' }).props.accessibilityState).toEqual({ selected: false });
    expect(getCollections).toHaveBeenCalledTimes(1);
    expect(getCollections).toHaveBeenCalledWith(expect.anything(), expect.objectContaining({ scope: 'favorites' }));
    expect(renderer.root.findByType(FlatList).props.data).toEqual(favoriteCollections);
  });

  it('the four filter buttons stand on their own - no grey track, box or inner padding around them; each keeps its own look', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    const group = renderer.root.findAll(node => node.props.accessibilityRole === 'tablist' && typeof node.type === 'string')[0];
    const groupStyle = StyleSheet.flatten(group.props.style);
    expect(groupStyle.backgroundColor).toBeUndefined();
    expect(groupStyle.borderRadius).toBeUndefined();
    expect(groupStyle.padding).toBeUndefined();
    const selected = StyleSheet.flatten(renderer.root.findAll(node => node.props.testID === 'collections-filter-favorites' && typeof node.type === 'string')[0].props.style);
    const unselected = StyleSheet.flatten(renderer.root.findAll(node => node.props.testID === 'collections-filter-all' && typeof node.type === 'string')[0].props.style);
    expect(selected.backgroundColor).not.toBe(unselected.backgroundColor);
    expect(selected.borderWidth).toBe(unselected.borderWidth);
  });

  it('a filter the user picks stays picked - a refocus or re-render never jumps back to 즐겨찾기', async () => {
    setUpGetCollectionsMock();
    let renderer!: ReactTestRenderer.ReactTestRenderer;
    await act(async () => {
      renderer = ReactTestRenderer.create(<CollectionsScreen />);
    });
    await selectFilter(renderer, 'all');
    expect(renderer.root.findByType(FlatList).props.data).toEqual(allCollections);

    await act(async () => {
      renderer.update(<CollectionsScreen />);
    });
    mockRouteParams = { refreshToken: 1 };
    await act(async () => {
      renderer.update(<CollectionsScreen />);
    });

    expect(renderer.root.findByProps({ testID: 'collections-filter-all' }).props.accessibilityState).toEqual({ selected: true });
    expect(getCollections).toHaveBeenLastCalledWith(expect.anything(), expect.objectContaining({ scope: 'all' }));
    expect(renderer.root.findByType(FlatList).props.data).toEqual(allCollections);
  });

  it.each([['all'], ['owned'], ['shared']])(
    'coming back from a Collection (focus, then the delete refreshToken) keeps %s selected and reloads that scope',
    async selected => {
      setUpGetCollectionsMock();
      const renderer = await renderScreen();
      await selectFilter(renderer, selected);

      // CollectionDetails' delete returns to this same screen instance with a refreshToken.
      mockRouteParams = { refreshToken: Date.now() };
      await act(async () => {
        renderer.update(<CollectionsScreen />);
      });

      expect(renderer.root.findByProps({ testID: `collections-filter-${selected}` }).props.accessibilityState).toEqual({ selected: true });
      expect(renderer.root.findByProps({ testID: 'collections-filter-favorites' }).props.accessibilityState).toEqual({ selected: false });
      expect(getCollections).toHaveBeenLastCalledWith(expect.anything(), expect.objectContaining({ scope: selected }));
    },
  );

  it.each([
    ['favorites'],
    ['all'],
    ['owned'],
    ['shared'],
  ])('only the selected filter (%s) is the Juple violet - every other cell light gray - and it still asks for its own scope', async selected => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    const cellStyle = (filter: string) =>
      StyleSheet.flatten(renderer.root.findByProps({ testID: `collections-filter-${filter}` }).props.style);
    const labelStyle = (filter: string) =>
      StyleSheet.flatten(renderer.root.findByProps({ testID: `collections-filter-${filter}` }).findByType(Text).props.style);

    if (selected !== 'favorites') {
      await selectFilter(renderer, selected);
      expect(getCollections).toHaveBeenLastCalledWith(expect.anything(), expect.objectContaining({ scope: selected }));
    }

    for (const filter of ['favorites', 'all', 'owned', 'shared']) {
      const isSelected = filter === selected;
      expect(renderer.root.findByProps({ testID: `collections-filter-${filter}` }).props.accessibilityState).toEqual({ selected: isSelected });
      expect(cellStyle(filter).backgroundColor).toBe(isSelected ? '#EEEBFF' : '#F1F2F4');
      expect(labelStyle(filter).color).toBe(isSelected ? '#5A44EE' : '#5F6368');
      expect(labelStyle(filter).fontWeight).toBe(isSelected ? '700' : '600');
    }
    // The selected color is the brand violet family (soft fill, #6751FC outline, brandText label) from the theme tokens - the sky blue
    // is gone - and is never looked up from any Collection's name or data.
    expect(cellStyle(selected).backgroundColor).toBe(collectionFilterColors.selectedBackground);
    expect(collectionFilterColors.selectedBackground).toBe('#EEEBFF');
    expect(collectionFilterColors.selectedText).toBe('#5A44EE');
    expect(cellStyle(selected).borderColor).toBe('#6751FC');
    expect(cellStyle(selected).borderWidth).toBe(cellStyle(selected === 'favorites' ? 'all' : 'favorites').borderWidth);
    expect(cellStyle(selected === 'favorites' ? 'all' : 'favorites').borderColor).toBe(collectionFilterColors.unselectedBorder);
  });

  it('lays the four filters out as a 2x2 grid of equal cells whose labels may wrap to two lines (never shrunk)', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();

    const cells = ['favorites', 'all', 'owned', 'shared'].map(filter => renderer.root.findByProps({ testID: `collections-filter-${filter}` }));
    // Row 1: 즐겨찾기 | 전체, row 2: 내 카테고리 | 공유 카테고리 - same parent per row, in that order.
    expect(cells[0].parent).toBe(cells[1].parent);
    expect(cells[2].parent).toBe(cells[3].parent);
    expect(cells[0].parent).not.toBe(cells[2].parent);
    const order = (row: ReactTestRenderer.ReactTestInstance) =>
      row.children.map(child => (typeof child === 'string' ? child : child.props.testID));
    expect(order(cells[0].parent!)).toEqual(['collections-filter-favorites', 'collections-filter-all']);
    expect(order(cells[2].parent!)).toEqual(['collections-filter-owned', 'collections-filter-shared']);
    // 즐겨찾기 is first and the default selection.
    expect(cells[0].props.accessibilityState).toEqual({ selected: true });
    expect(cells[1].props.accessibilityState).toEqual({ selected: false });
    for (const cell of cells) {
      const label = cell.findByType(Text);
      expect(label.props.numberOfLines).toBe(2);
      expect(label.props.adjustsFontSizeToFit).toBeUndefined();
    }
  });

  it('long translations still show all four labels in full (Japanese)', async () => {
    await i18n.changeLanguage('ja');
    try {
      setUpGetCollectionsMock();
      const renderer = await renderScreen();
      const labels = ['all', 'favorites', 'owned', 'shared'].map(filter =>
        renderer.root.findByProps({ testID: `collections-filter-${filter}` }).findByType(Text).props.children);
      expect(labels).toEqual([
        i18n.t('collections.filterAll'),
        i18n.t('collections.favoritesTitle'),
        i18n.t('collections.myCategoriesTab'),
        i18n.t('collections.sharedCategoriesTab'),
      ]);
    } finally {
      await act(async () => { await i18n.changeLanguage('en'); });
    }
  });

  it('each filter is its own server scope - owned and shared rows are never merged on the client', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();

    await selectFilter(renderer, 'favorites');
    expect(getCollections).toHaveBeenLastCalledWith(expect.anything(), expect.objectContaining({ scope: 'favorites' }));
    expect(renderer.root.findByType(FlatList).props.data).toEqual(favoriteCollections);

    await selectFilter(renderer, 'owned');
    expect(renderer.root.findByType(FlatList).props.data).toEqual([ownedCollection]);

    await selectFilter(renderer, 'shared');
    expect(getCollections).toHaveBeenLastCalledWith(expect.anything(), expect.objectContaining({ scope: 'shared' }));
    expect(renderer.root.findByType(FlatList).props.data).toEqual([sharedCollection]);
  });

  it('switching back to an already-loaded filter reuses it without another request', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');
    const calls = jest.mocked(getCollections).mock.calls.length;

    await selectFilter(renderer, 'favorites');

    expect(renderer.root.findByType(FlatList).props.data).toEqual(favoriteCollections);
    expect(jest.mocked(getCollections).mock.calls.length).toBe(calls);
  });

  it('a collaborative Category card no longer lists its participants - only the shared marker says it is shared', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');

    expect(renderer.root.findAll(node => node.props.testID === 'collection-tile-participants')).toHaveLength(0);
    expect(renderer.root.findAllByType(Text).some(node => String(node.props.children).includes('피카츄'))).toBe(false);
    expect(renderer.root.findAll(node => node.props.testID === 'collection-badge-shared').length).toBeGreaterThan(0);
  });

  it('a Contributor can favorite a shared Category too (their own mark)', async () => {
    setUpGetCollectionsMock();
    jest.mocked(setCollectionFavorite).mockResolvedValue({ ...sharedCollection, isFavorite: true });
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');

    const star = renderer.root.findAll(
      node => node.props.accessibilityLabel === i18n.t('collections.addFavorite') && typeof node.props.onPress === 'function',
    )[0];
    await act(async () => {
      await star.props.onPress();
    });

    expect(setCollectionFavorite).toHaveBeenCalledWith(expect.anything(), 2, true);
  });
});

/** The whole-row Pressable (name + item count), not the separate favorite-star Pressable next to it. */
function findRowPressableByName(renderer: ReactTestRenderer.ReactTestRenderer, name: string) {
  return renderer.root
    .findAll(node => typeof node.props.onPress === 'function')
    .find(node => node.findAllByType(Text).some(textNode => textNode.props.children === name));
}


function hasAncestorOfType(node: ReactTestRenderer.ReactTestInstance, type: unknown): boolean {
  for (let current = node.parent; current; current = current.parent) {
    if (current.type === type) {
      return true;
    }
  }
  return false;
}

describe('CollectionsScreen row', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  it('renders no chevron disclosure icon on any row - the whole row is already the navigation target', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();

    // (The iOS keyboard toolbar's ↑ / ↓ above the search field's keyboard are not on a row.)
    const onRows = renderer.root.findAllByType(ChevronIcon).filter(icon => !hasAncestorOfType(icon, InputAccessoryView));
    expect(onRows).toHaveLength(0);
  });

  it('tapping a row navigates to that Collection\'s details', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');

    await act(async () => {
      findRowPressableByName(renderer, 'All B')?.props.onPress();
    });

    expect(mockNavigate).toHaveBeenCalledWith('CollectionDetails', { collectionId: 2 });
  });

  it('tapping the favorite star toggles favorite state without navigating', async () => {
    setUpGetCollectionsMock();
    jest.mocked(setCollectionFavorite).mockResolvedValue({ ...allCollections[1], isFavorite: true });
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');

    const starButton = renderer.root.findAll(
      node => node.props.accessibilityLabel === i18n.t('collections.addFavorite'),
    )[0];

    await act(async () => {
      await starButton.props.onPress();
    });

    expect(setCollectionFavorite).toHaveBeenCalledWith(expect.anything(), 2, true);
    expect(mockNavigate).not.toHaveBeenCalled();
  });

  it('renders each row\'s own chosen icon, not a single hardcoded glyph', async () => {
    setUpGetCollectionsMock();
    jest.mocked(getCollections).mockImplementation(async () => ({
      items: [makeCollection({ id: 1, name: 'Heart one', icon: 'Heart' })],
      nextCursor: null,
    }));
    const renderer = await renderScreen();

    expect(renderer.root.findAllByType(HeartIcon)).toHaveLength(1);
    // The only folder glyph left is the screen title's own navigation icon, never a card's.
    expect(renderer.root.findAllByType(FolderIcon)).toHaveLength(1);
  });
});

describe('CollectionsScreen card contents', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  function mockSingleCollection(overrides: Partial<Collection>) {
    jest.mocked(getCollections).mockImplementation(async () => ({
      items: [makeCollection({ id: 7, name: 'Counted', ...overrides })],
      nextCursor: null,
    }));
  }

  async function switchToListView(renderer: ReactTestRenderer.ReactTestRenderer) {
    const listToggle = renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('common.viewList') && typeof node.props.onPress === 'function')[0];
    await act(async () => {
      listToggle.props.onPress();
    });
  }

  const sharedLockedFavorite: Partial<Collection> = {
    itemCount: 5,
    isFavorite: true,
    isLocked: true,
    accessRole: 'contributor',
    ownerJupleId: 'K7MP4Q8N',
    participantPreview: [{ jupleId: 'K7MP4Q8N', displayName: '피카츄', role: 'owner' }],
    otherParticipantCount: 1,
  };

  const texts = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAllByType(Text).map(node => String(node.props.children));

  it.each(['grid', 'list'] as const)('%s: a card shows only icon, name and the favorite / shared / lock markers - no link count, no participant names', async mode => {
    mockSingleCollection(sharedLockedFavorite);
    const renderer = await renderScreen();
    if (mode === 'list') {
      await switchToListView(renderer);
    }

    expect(texts(renderer)).toContain('Counted');
    expect(texts(renderer)).not.toContain('5');
    expect(texts(renderer).some(text => text.includes('피카츄'))).toBe(false);
    expect(texts(renderer)).not.toContain(i18n.t('collections.detailItemCount', { count: 5 }));
    for (const testID of ['collection-tile-item-count', 'collection-row-item-count', 'collection-tile-participants', 'collection-row-participants']) {
      expect(renderer.root.findAll(node => node.props.testID === testID)).toHaveLength(0);
    }
    expect(renderer.root.findAll(node => node.props.testID === 'collection-badge-shared').length).toBeGreaterThan(0);
    expect(renderer.root.findAll(node => node.props.testID === 'collection-name-lock').length).toBeGreaterThan(0);
    expect(renderer.root.findAll(node => node.props.testID === 'collection-badge-locked')).toHaveLength(0);
    expect(renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('collections.removeFavorite')).length).toBeGreaterThan(0);
  });

  it.each(['grid', 'list'] as const)('%s: a share password puts no key badge on the icon - the Collection lock keeps its own badge', async mode => {
    mockSingleCollection({ ...sharedLockedFavorite, accessRole: 'owner', isSharePasswordProtected: true });
    const renderer = await renderScreen();
    if (mode === 'list') {
      await switchToListView(renderer);
    }

    expect(renderer.root.findAllByType(KeyIcon)).toHaveLength(0);
    expect(renderer.root.findAll(node => node.props.testID === 'collection-badge-share-password')).toHaveLength(0);
    expect(renderer.root.findAll(node => typeof node.props.accessibilityLabel === 'string' && node.props.accessibilityLabel.includes('공유 비밀번호'))).toHaveLength(0);
    expect(renderer.root.findAll(node => node.props.testID === 'collection-name-lock').length).toBeGreaterThan(0);
    expect(renderer.root.findAll(node => node.props.testID === 'collection-badge-locked')).toHaveLength(0);
  });

  it.each(['grid', 'list'] as const)('%s: a Collection with its own photo shows the photo as its icon; without one, the built-in icon', async mode => {
    jest.mocked(getCollections).mockImplementation(async () => ({
      items: [
        makeCollection({ id: 7, name: 'With photo', iconImageUrl: 'https://blob.example.test/icon.jpg' }),
        makeCollection({ id: 8, name: 'Without photo' }),
      ],
      nextCursor: null,
    }));
    const renderer = await renderScreen();
    if (mode === 'list') {
      await switchToListView(renderer);
    }

    const images = renderer.root.findAll(node => node.type === Image && node.props.source?.uri === 'https://blob.example.test/icon.jpg');
    expect(images).toHaveLength(1);
    expect(renderer.root.findAll(node => typeof node.type === 'string' && node.props.testID === 'collection-icon-image')).toHaveLength(1);
  });

  it('the favorite star still toggles without navigating', async () => {
    mockSingleCollection({ itemCount: 0 });
    jest.mocked(setCollectionFavorite).mockResolvedValue(makeCollection({ id: 7, name: 'Counted', isFavorite: true }));
    const renderer = await renderScreen();
    await switchToListView(renderer);

    const starButton = renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('collections.addFavorite') && typeof node.props.onPress === 'function')[0];
    await act(async () => {
      await starButton.props.onPress();
    });
    expect(setCollectionFavorite).toHaveBeenCalledWith(expect.anything(), 7, true);
    expect(mockNavigate).not.toHaveBeenCalled();
  });
});

describe('CollectionsScreen create form', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  function openCreateForm(renderer: ReactTestRenderer.ReactTestRenderer) {
    const toggleButton = renderer.root.findAll(
      node => node.props.accessibilityLabel === i18n.t('collections.create'),
    )[0];
    act(() => {
      toggleButton.props.onPress();
    });
  }

  function getSubmitButton(renderer: ReactTestRenderer.ReactTestRenderer) {
    return renderer.root.findAll(
      node =>
        typeof node.props.onPress === 'function' &&
        node.props.accessibilityLabel === i18n.t('collections.createAction'),
    )[0];
  }

  it('defaults the icon picker to Folder and creates with it when nothing else is chosen', async () => {
    setUpGetCollectionsMock();
    jest.mocked(createCollection).mockResolvedValue(makeCollection({ id: 9, name: 'New one' }));
    const renderer = await renderScreen();

    openCreateForm(renderer);
    const nameInput = createNameInput(renderer);
    act(() => {
      nameInput.props.onChangeText('New one');
    });

    await act(async () => {
      await getSubmitButton(renderer).props.onPress();
    });

    expect(createCollection).toHaveBeenCalledWith(expect.anything(), 'New one', 'Folder', 'Blue');
  });

  it('creates with whichever icon the user picks from the grid', async () => {
    setUpGetCollectionsMock();
    jest.mocked(createCollection).mockResolvedValue(makeCollection({ id: 9, name: 'Trip', icon: 'Plane' }));
    const renderer = await renderScreen();

    openCreateForm(renderer);
    const nameInput = createNameInput(renderer);
    act(() => {
      nameInput.props.onChangeText('Trip');
    });

    const planeCell = renderer.root.findByProps({ testID: 'collection-icon-option-Plane' });
    act(() => {
      planeCell.props.onPress();
    });

    await act(async () => {
      await getSubmitButton(renderer).props.onPress();
    });

    expect(createCollection).toHaveBeenCalledWith(expect.anything(), 'Trip', 'Plane', 'Blue');
  });

  it('creates with whichever color the user picks from the swatch row', async () => {
    setUpGetCollectionsMock();
    jest.mocked(createCollection).mockResolvedValue(makeCollection({ id: 9, name: 'Trip', color: 'Mint' }));
    const renderer = await renderScreen();

    openCreateForm(renderer);
    const nameInput = createNameInput(renderer);
    act(() => {
      nameInput.props.onChangeText('Trip');
    });

    const mintSwatch = renderer.root.findByProps({ testID: 'collection-color-option-Mint' });
    act(() => {
      mintSwatch.props.onPress();
    });

    await act(async () => {
      await getSubmitButton(renderer).props.onPress();
    });

    expect(createCollection).toHaveBeenCalledWith(expect.anything(), 'Trip', 'Folder', 'Mint');
  });

  it('resets the icon picker back to Folder after a successful create', async () => {
    setUpGetCollectionsMock();
    jest.mocked(createCollection).mockResolvedValue(makeCollection({ id: 9, name: 'Trip', icon: 'Plane' }));
    const renderer = await renderScreen();

    openCreateForm(renderer);
    let nameInput = createNameInput(renderer);
    act(() => {
      nameInput.props.onChangeText('Trip');
    });
    act(() => {
      renderer.root.findByProps({ testID: 'collection-icon-option-Plane' }).props.onPress();
    });
    await act(async () => {
      await getSubmitButton(renderer).props.onPress();
    });

    openCreateForm(renderer);
    nameInput = createNameInput(renderer);
    act(() => {
      nameInput.props.onChangeText('Second');
    });
    await act(async () => {
      await getSubmitButton(renderer).props.onPress();
    });

    expect(createCollection).toHaveBeenLastCalledWith(expect.anything(), 'Second', 'Folder', 'Blue');
  });

  it('cancels the create dialog, resetting the draft name/icon/color', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();

    openCreateForm(renderer);
    let nameInput = createNameInput(renderer);
    act(() => {
      nameInput.props.onChangeText('Abandoned');
    });
    act(() => {
      renderer.root.findByProps({ testID: 'collection-icon-option-Plane' }).props.onPress();
    });

    // The header's "+" button becomes a "×" while the form is open - tapping it cancels rather than
    // just hiding the form, so reopening never resumes the abandoned draft.
    const closeButton = renderer.root.findAll(
      node => node.props.accessibilityLabel === i18n.t('common.cancel'),
    )[0];
    act(() => {
      closeButton.props.onPress();
    });
    expect(renderer.root.findAllByType(TextInput).filter(input => input.props.testID !== 'collections-search')).toHaveLength(0);

    openCreateForm(renderer);
    nameInput = createNameInput(renderer);
    expect(nameInput.props.value).toBe('');

    expect(renderer.root.findByProps({ testID: 'collection-icon-option-Folder' }).props.accessibilityState.selected).toBe(true);
    expect(createCollection).not.toHaveBeenCalled();
  });
});

// Collection Delete Undo (the global AppToast, restoreCollection call, rapid-tap guard, and
// failure ConfirmDialog) is now owned entirely by CollectionDetailsScreen - see that screen's own
// "collection delete undo" tests. This screen no longer shows any Toast of its own; it only ever
// reacts to the refreshToken route param CollectionDetailsScreen bumps right before navigating
// back here (see MainTabs' own Collections param type).
describe('CollectionsScreen refresh signal', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  it('consumes a refreshToken route param (e.g. after a Collection delete/undo elsewhere) by clearing it and refetching', async () => {
    mockRouteParams = { refreshToken: 123 };
    setUpGetCollectionsMock();

    await renderScreen();

    expect(mockSetParams).toHaveBeenCalledWith({ refreshToken: undefined });
    // Once for the focus-driven initial load, once more for the refreshToken-triggered refetch.
    expect(jest.mocked(getCollections).mock.calls.length).toBeGreaterThan(1);
  });
});

describe('CollectionsScreen 공유 요청 (received collaboration invitations)', () => {
  const invitation = (invitationId: number, overrides: Partial<ReceivedCollectionInvitation> = {}): ReceivedCollectionInvitation => ({
    invitationId,
    collectionId: 40 + invitationId,
    collectionName: `Trip ${invitationId}`,
    icon: 'Plane',
    color: null,
    ownerJupleId: 'WNER2345',
    ownerDisplayName: null,
    role: 'Contributor',
    createdAtUtc: '2026-01-01T00:00:00Z',
    expiresAtUtc: '2026-01-15T00:00:00Z',
    ...overrides,
  });

  const shareRequestsRow = (renderer: ReactTestRenderer.ReactTestRenderer) =>
    renderer.root.findAll(node => node.props.testID === 'collections-share-requests' && typeof node.props.onPress === 'function' && node.parent?.props.testID !== 'collections-share-requests');

  const sheet = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findByType(ReceivedInvitationsSheet);

  async function openShareRequests(renderer: ReactTestRenderer.ReactTestRenderer) {
    await act(async () => {
      shareRequestsRow(renderer)[0].props.onPress();
    });
  }

  beforeEach(() => {
    setUpGetCollectionsMock();
  });

  afterEach(() => {
    jest.clearAllMocks();
    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([]);
  });

  it('the 공유 컬렉션 filter carries the pending request count (hidden at 0, 99+ past 99), from the same list as 공유 요청', async () => {
    const badge = (renderer: ReactTestRenderer.ReactTestRenderer) =>
      renderer.root.findAll(node => node.props.testID === 'collections-filter-shared-badge' && typeof node.type === 'string');

    let renderer = await renderScreen();
    expect(badge(renderer)).toHaveLength(0);

    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([invitation(3), invitation(4)]);
    renderer = await renderScreen();
    expect(badge(renderer)[0].findByType(Text).props.children).toBe('2');

    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue(Array.from({ length: 120 }, (_, index) => invitation(index + 1)));
    renderer = await renderScreen();
    expect(badge(renderer)[0].findByType(Text).props.children).toBe('99+');
  });

  it('all four type badges use the shared account source and remain in the centered row inside the border on Android/iOS', async () => {
    const originalOS = Platform.OS;
    try {
      for (const os of ['android', 'ios']) {
        Object.defineProperty(Platform, 'OS', { value: os, configurable: true });
        const store = createMobileAttentionStore(jest.fn());
        store.replace('invitations', [invitation(3), invitation(4)]);
        store.replace('collections', [makeCollection({ id: 1, isFavorite: true, accessRole: 'owner', hasCollaborators: true, attentionCount: 3, unreadNewLinkCount: 1 })]);
        const renderer = await renderScreen(store);
        // Requests (invitations here) belong to 공유 only; no other type repeats them.
        for (const [filter, count] of [['shared', '2']]) {
          const button = renderer.root.findByProps({ testID: `collections-filter-${filter}` });
          const badge = button.findAll(node => node.props.testID === `collections-filter-${filter}-badge` && typeof node.type === 'string')[0];
          expect(badge.findByType(Text).props.children).toBe(count);
          expect(StyleSheet.flatten(button.props.style)).toMatchObject({ flexDirection: 'row', alignItems: 'center' });
          expect(StyleSheet.flatten(badge.props.style).position).not.toBe('absolute');
          expect(StyleSheet.flatten(button.findAllByType(Text)[0].props.style).flex).toBe(1);
        }
        await act(async () => { store.reset(); });
        expect(renderer.root.findAll(node => /collections-filter-.*-badge/.test(node.props.testID ?? ''))).toHaveLength(0);
        await act(async () => renderer.unmount());
      }
    } finally { Object.defineProperty(Platform, 'OS', { value: originalOS, configurable: true }); }
  });

  it('a Push while the screen is open refreshes link counts and the request badge - without opening a Collection', async () => {
    const renderer = await renderScreen();
    const collectionsCalls = jest.mocked(getCollections).mock.calls.length;
    const invitationCalls = jest.mocked(getReceivedCollectionInvitations).mock.calls.length;

    await act(async () => {
      emitSocialPushEvent({ type: 'collectionContentChanged', collectionId: 1 });
    });
    expect(jest.mocked(getCollections).mock.calls.length).toBeGreaterThan(collectionsCalls);
    expect(jest.mocked(getReceivedCollectionInvitations).mock.calls.length).toBeGreaterThan(invitationCalls);

    const afterRefresh = jest.mocked(getCollections).mock.calls.length;
    await act(async () => {
      emitSocialPushEvent({ type: 'friendRequest', collectionId: null }); // not this screen's concern
    });
    expect(jest.mocked(getCollections).mock.calls.length).toBe(afterRefresh);
    expect(renderer.root.findAll(node => node.props.testID === 'collections-filter-shared').length).toBeGreaterThan(0);
  });

  it('a tapped invitation Push lands on 공유 컬렉션 with 공유 요청 open', async () => {
    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([invitation(3)]);
    mockRouteParams = { refreshToken: 5, filter: 'shared', openShareRequests: true };
    const renderer = await renderScreen();

    expect(renderer.root.findByProps({ testID: 'collections-filter-shared' }).props.accessibilityState.selected).toBe(true);
    expect(sheet(renderer).props.visible).toBe(true);
    mockRouteParams = undefined;
  });

  it('with nothing to answer, 공유 카테고리 shows no 공유 요청 row at all', async () => {
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');

    expect(shareRequestsRow(renderer)).toHaveLength(0);
  });

  it('shows 공유 요청 with the count at the top of 공유 카테고리 only', async () => {
    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([invitation(3), invitation(4)]);
    const renderer = await renderScreen();

    expect(shareRequestsRow(renderer)).toHaveLength(0); // not on 전체
    await selectFilter(renderer, 'shared');

    expect(shareRequestsRow(renderer)).toHaveLength(1);
    expect(renderer.root.findByProps({ testID: 'collections-share-requests-status' }).props.children).toBe(i18n.t('collections.myPendingStatus', { count: 2 }));
    expect(renderer.root.findAllByProps({ testID: 'collections-share-requests-badge' })).toHaveLength(0);
    expect(shareRequestsRow(renderer)[0].props.accessibilityLabel).toBe(i18n.t('collections.shareRequestCount', { count: 2 }));
  });

  it('tapping it opens the requests as a sheet: Category, Owner and role, with 거절/수락', async () => {
    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([invitation(3, { ownerDisplayName: '피카츄' })]);
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');
    expect(sheet(renderer).props.visible).toBe(false);

    await openShareRequests(renderer);

    expect(sheet(renderer).props.visible).toBe(true);
    const card = renderer.root.findByProps({ testID: 'share-request-3' });
    const shown = card.findAllByType(Text).map(node => node.props.children);
    expect(shown).toEqual(expect.arrayContaining([
      'Trip 3',
      '피카츄',
      i18n.t('collaboration.roleContributor'),
    ]));
    // The Owner is the name plus the usual crown on the avatar - no "소유자" word on the card; the spoken label still says it.
    expect(shown).not.toContain(i18n.t('collections.sharedByOwner', { jupleId: '피카츄' }));
    expect(renderer.root.findByProps({ testID: 'share-request-owner-crown-3' })).toBeTruthy();
    expect(card.findByProps({ testID: 'share-request-owner-3' }).props.accessibilityLabel).toBe(i18n.t('collections.sharedByOwner', { jupleId: '피카츄' }));
    expect(renderer.root.findByProps({ testID: 'share-request-accept-3' })).toBeTruthy();
    expect(renderer.root.findByProps({ testID: 'share-request-decline-3' })).toBeTruthy();
  });

  it('says what accepting grants: view-only, or collaboration', async () => {
    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([
      invitation(3, { role: 'Viewer' }),
      invitation(4, { role: 'Contributor' }),
    ]);
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');
    await openShareRequests(renderer);

    expect(renderer.root.findByProps({ testID: 'share-request-role-3' }).props.children).toBe(i18n.t('collaboration.roleViewer'));
    expect(renderer.root.findByProps({ testID: 'share-request-role-4' }).props.children).toBe(i18n.t('collaboration.roleContributor'));
    // Plain 읽기 전용 / 링크 추가 - never a "공동작업" concept, an internal role name, or a
    // stronger promise (편집/수정 가능) than a Contributor actually has.
    expect(i18n.getFixedT('ko')('collaboration.roleViewer')).toBe('읽기 전용');
    expect(i18n.getFixedT('ko')('collaboration.roleContributor')).toBe('링크 추가');
  });

  it('a Collection shared view-only shows the shared marker and can be favorited like any other', async () => {
    const viewOnly = makeCollection({ id: 9, name: 'View only', accessRole: 'viewer', ownerJupleId: 'WNER2345' });
    jest.mocked(getCollections).mockImplementation(async () => ({ items: [viewOnly], nextCursor: null }));
    jest.mocked(setCollectionFavorite).mockResolvedValue({ ...viewOnly, isFavorite: true });
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');

    expect(renderer.root.findAll(node => node.props.testID === 'collection-badge-shared').length).toBeGreaterThan(0);
    const star = renderer.root.findAll(
      node => node.props.accessibilityLabel === i18n.t('collections.addFavorite') && typeof node.props.onPress === 'function',
    )[0];
    await act(async () => {
      await star.props.onPress();
    });
    expect(setCollectionFavorite).toHaveBeenCalledWith(expect.anything(), 9, true);
  });

  it('accepting removes the request, lowers the count and reloads 공유 카테고리 so the Category shows at once', async () => {
    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([invitation(3), invitation(4)]);
    jest.mocked(acceptCollectionInvitation).mockResolvedValue(undefined);
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');
    await openShareRequests(renderer);

    const joined = makeCollection({ id: 43, name: 'Trip 3', accessRole: 'contributor' });
    jest.mocked(getCollections).mockImplementation(async (_request, options: GetCollectionsOptions = {}) =>
      options.scope === 'shared' ? { items: [sharedCollection, joined], nextCursor: null } : { items: allCollections, nextCursor: null });
    const sharedCallsBefore = jest.mocked(getCollections).mock.calls.filter(call => call[1]?.scope === 'shared').length;

    await act(async () => {
      await renderer.root.findByProps({ testID: 'share-request-accept-3' }).props.onPress();
    });

    expect(acceptCollectionInvitation).toHaveBeenCalledWith(expect.anything(), 3);
    expect(renderer.root.findAll(node => node.props.testID === 'share-request-3')).toHaveLength(0);
    expect(renderer.root.findByProps({ testID: 'collections-share-requests-status' }).props.children).toBe(i18n.t('collections.myPendingStatus', { count: 1 }));
    expect(jest.mocked(getCollections).mock.calls.filter(call => call[1]?.scope === 'shared').length).toBe(sharedCallsBefore + 1);
    expect(renderer.root.findByType(FlatList).props.data).toEqual([sharedCollection, joined]);
    expect(sheet(renderer).props.visible).toBe(true); // one more to answer
  });

  it('declining the last request removes it, closes the sheet and hides the row', async () => {
    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([invitation(4)]);
    jest.mocked(declineCollectionInvitation).mockResolvedValue(undefined);
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');
    await openShareRequests(renderer);
    const sharedCallsBefore = jest.mocked(getCollections).mock.calls.length;

    await act(async () => {
      await renderer.root.findByProps({ testID: 'share-request-decline-4' }).props.onPress();
    });

    expect(declineCollectionInvitation).toHaveBeenCalledWith(expect.anything(), 4);
    expect(acceptCollectionInvitation).not.toHaveBeenCalled();
    expect(sheet(renderer).props.visible).toBe(false);
    expect(shareRequestsRow(renderer)).toHaveLength(0);
    expect(jest.mocked(getCollections).mock.calls.length).toBe(sharedCallsBefore); // nothing joined, nothing to reload
  });

  it('an invitation that is no longer valid says so and the list is reloaded', async () => {
    jest.mocked(getReceivedCollectionInvitations).mockResolvedValue([invitation(3)]);
    jest.mocked(acceptCollectionInvitation).mockRejectedValue(new ApiError('conflict', 409, 'invitationNotPending'));
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');
    await openShareRequests(renderer);
    const loadsBefore = jest.mocked(getReceivedCollectionInvitations).mock.calls.length;

    await act(async () => {
      await renderer.root.findByProps({ testID: 'share-request-accept-3' }).props.onPress();
    });

    expect(renderer.root.findByProps({ testID: 'share-requests-sheet' }).findAllByType(Text).map(node => node.props.children))
      .toContain(i18n.t('collaboration.invitationNoLongerValid'));
    expect(jest.mocked(getReceivedCollectionInvitations).mock.calls.length).toBe(loadsBefore + 1);
  });
});

describe('CollectionsScreen large lists', () => {
  beforeEach(() => {
    // The platform image cache: warming a photo resolves (or fails) on its own.
    jest.spyOn(Image, 'prefetch').mockResolvedValue(true);
  });

  afterEach(() => {
    jest.restoreAllMocks();
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  /** 300 Collections (every one with a photo), paged by the server like GET /collections: offset cursor, `limit` per page, per scope. */
  const many = Array.from({ length: 300 }, (_, index) => makeCollection({
    id: index + 1,
    name: `Collection ${index + 1}`,
    isFavorite: true,
    itemCount: index,
    iconImageUrl: `https://blob.example/icon-${index + 1}.jpg?sig=${index}`,
    iconImageVersion: `v${index + 1}`,
  }));
  function serveMany(): void {
    jest.mocked(getCollections).mockImplementation(async (_request, options: GetCollectionsOptions = {}) => {
      const offset = options.cursor ? Number(options.cursor) : 0;
      const limit = options.limit ?? 50;
      return { items: many.slice(offset, offset + limit), nextCursor: offset + limit < many.length ? String(offset + limit) : null };
    });
  }
  function deferred<T>() {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(done => {
      resolve = done;
    });
    return { promise, resolve };
  }
  const list = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findByType(FlatList);
  const skeletons = (renderer: ReactTestRenderer.ReactTestRenderer) =>
    renderer.root.findAll(node => node.props.testID === 'collections-skeleton' && typeof node.type === 'string');

  const photoImages = (renderer: ReactTestRenderer.ReactTestRenderer) =>
    renderer.root.findAllByType(Image).filter(node => String(node.props.source?.uri ?? '').startsWith('https://blob.example/'));
  const mountedCards = (renderer: ReactTestRenderer.ReactTestRenderer) =>
    renderer.root.findAll(node => typeof node.props.collectionId === 'number' && node.props.imageVersion !== undefined && typeof node.type !== 'string');

  it('with 300 Collections, asks for one page of card metadata only and mounts only a window of cards - each photo loads only with its mounted card, nothing prefetched', async () => {
    serveMany();
    const renderer = await renderScreen();

    expect(getCollections).toHaveBeenCalledTimes(1);
    expect(getCollections).toHaveBeenCalledWith(expect.anything(), { scope: 'favorites', limit: 24 });
    expect(list(renderer).props.data).toHaveLength(24);
    // Only a window of cards is mounted (initialNumToRender counts grid rows of 4 cards)...
    expect(mountedCards(renderer).length).toBeLessThanOrEqual(list(renderer).props.initialNumToRender * 4);
    expect(mountedCards(renderer).length).toBeLessThan(24);
    // ...and exactly those cards show their photos - the rest of the page requests nothing.
    expect(photoImages(renderer).map(node => node.props.source.uri).sort())
      .toEqual(mountedCards(renderer).map(node => node.props.imageUrl).sort());
    expect(Image.prefetch).not.toHaveBeenCalled();
  });

  describe('responsive columns (phone 4; tablets grow with the width)', () => {
    // Inside act: a window change reaches every renderer a file left mounted, and those updates must not run outside act.
    const setWindow = (width: number, height: number) => act(() => { Dimensions.set({ window: { ...Dimensions.get('window'), width, height } }); });
    const PHONE_PORTRAIT = [411, 1334] as const;
    afterEach(() => setWindow(...PHONE_PORTRAIT));

    it('the Grid follows the window width live and keeps every Collection (the list remounts for a new column count)', async () => {
      jest.mocked(getMyPendingSubmissionTotal).mockResolvedValue(0); // the focus effect re-runs on a re-render
      serveMany();
      const renderer = await renderScreen();
      expect(list(renderer).props.numColumns).toBe(4);
      const cardsBefore = list(renderer).props.data.length;

      await act(async () => {
        setWindow(891, 411); // phone landscape: still a phone
      });
      expect(list(renderer).props.numColumns).toBe(4);
      await act(async () => {
        setWindow(600, 960);
      });
      expect(list(renderer).props.numColumns).toBe(5);
      await act(async () => {
        setWindow(800, 1280);
      });
      expect(list(renderer).props.numColumns).toBe(6);
      await act(async () => {
        setWindow(1280, 800);
      });
      expect(list(renderer).props.numColumns).toBe(8);
      expect(list(renderer).props.data).toHaveLength(cardsBefore);
      await act(async () => {
        setWindow(...PHONE_PORTRAIT);
      });
      expect(list(renderer).props.numColumns).toBe(4);
    });
  });

  it('scrolling loads the next page of card metadata only - photos still follow the mounted cards, never a whole page ahead', async () => {
    serveMany();
    const renderer = await renderScreen();

    await act(async () => {
      list(renderer).props.onEndReached();
    });

    expect(list(renderer).props.data).toHaveLength(48);
    expect(Image.prefetch).not.toHaveBeenCalled();
    expect(photoImages(renderer).length).toBe(mountedCards(renderer).length);
    expect(photoImages(renderer).length).toBeLessThan(48);
  });

  it('a failing image API can never cost a page of Collections (regression)', async () => {
    jest.mocked(Image.prefetch).mockImplementation(() => {
      throw new Error('image module unavailable');
    });
    serveMany();
    const renderer = await renderScreen();

    await act(async () => {
      list(renderer).props.onEndReached();
    });

    expect(list(renderer).props.data).toHaveLength(48);
    expect(renderer.root.findAllByProps({ children: i18n.t('collections.errorListFallback') })).toHaveLength(0);
  });

  it('loads the next page as the end comes into reach - once, with skeleton cards only while it is on its way, and never past the last page', async () => {
    serveMany();
    const renderer = await renderScreen();
    // More exist, but nothing is being requested: no skeleton.
    expect(skeletons(renderer)).toHaveLength(0);

    const pending = deferred<{ items: Collection[]; nextCursor: string | null }>();
    jest.mocked(getCollections).mockImplementationOnce(() => pending.promise);
    await act(async () => {
      list(renderer).props.onEndReached();
      list(renderer).props.onEndReached();
    });
    expect(getCollections).toHaveBeenCalledTimes(2);
    expect(jest.mocked(getCollections).mock.calls[1][1]).toEqual({ scope: 'favorites', limit: 24, cursor: '24' });
    expect(skeletons(renderer).length).toBeGreaterThan(0);

    await act(async () => {
      pending.resolve({ items: many.slice(24, 48), nextCursor: '48' });
    });
    expect(skeletons(renderer)).toHaveLength(0);
    expect(list(renderer).props.data.map((collection: Collection) => collection.id)).toEqual(many.slice(0, 48).map(collection => collection.id));

    jest.mocked(getCollections).mockResolvedValueOnce({ items: many.slice(48, 60), nextCursor: null });
    await act(async () => {
      list(renderer).props.onEndReached();
    });
    await act(async () => {
      list(renderer).props.onEndReached();
    });
    expect(getCollections).toHaveBeenCalledTimes(3);
  });

  it('switching filters starts that filter from its first page, and a late page of the previous filter never lands on it', async () => {
    serveMany();
    const renderer = await renderScreen();
    const late = deferred<{ items: Collection[]; nextCursor: string | null }>();
    jest.mocked(getCollections).mockImplementationOnce(() => late.promise);
    await act(async () => {
      list(renderer).props.onEndReached();
    });

    await selectFilter(renderer, 'owned');
    const ownedCall = jest.mocked(getCollections).mock.calls.slice(-1)[0][1];
    expect(ownedCall).toEqual({ scope: 'owned', limit: 24 });

    await act(async () => {
      late.resolve({ items: [makeCollection({ id: 999, name: 'Late favorite' })], nextCursor: null });
    });
    expect(list(renderer).props.data.some((collection: Collection) => collection.id === 999)).toBe(false);
    expect(renderer.root.findByProps({ testID: 'collections-filter-owned' }).props.accessibilityState).toEqual({ selected: true });
  });

  it('a refresh reloads as many cards as the filter shows - it never shrinks back to the first page', async () => {
    serveMany();
    const renderer = await renderScreen();
    await act(async () => {
      list(renderer).props.onEndReached();
    });
    expect(list(renderer).props.data).toHaveLength(48);

    await act(async () => {
      list(renderer).props.refreshControl.props.onRefresh();
    });

    expect(jest.mocked(getCollections).mock.calls.slice(-1)[0][1]).toEqual({ scope: 'favorites', limit: 48 });
    expect(list(renderer).props.data).toHaveLength(48);
  });

  it('shows skeleton cards (not a spinner) while a filter\'s first page loads', async () => {
    const pending = deferred<{ items: Collection[]; nextCursor: string | null }>();
    jest.mocked(getCollections).mockImplementationOnce(() => pending.promise);
    const renderer = await renderScreen();

    expect(skeletons(renderer).length).toBeGreaterThan(0);
    await act(async () => {
      pending.resolve({ items: many.slice(0, 3), nextCursor: null });
    });
    expect(skeletons(renderer)).toHaveLength(0);
    expect(list(renderer).props.data).toHaveLength(3);
  });
});

describe('CollectionsScreen attention badge (approvals waiting + unread new links)', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  async function renderIn(mode: 'grid' | 'list', collections: Collection[]) {
    jest.mocked(getCollections).mockImplementation(async () => ({ items: collections, nextCursor: null }));
    const renderer = await renderScreen();
    if (mode === 'list') {
      const listToggle = renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('common.viewList') && typeof node.props.onPress === 'function')[0];
      await act(async () => {
        listToggle.props.onPress();
      });
    }
    return renderer;
  }

  const badgeText = (renderer: ReactTestRenderer.ReactTestRenderer, id: number) =>
    renderer.root
      .findAll(node => node.props.testID === `collection-attention-${id}` && typeof node.type === 'string')
      .flatMap(node => node.findAllByType(Text).map(text => String(text.props.children)));

  it.each(['grid', 'list'] as const)('%s: shows the count (hidden at 0, 99+ past 99) and says the full count', async mode => {
    const renderer = await renderIn(mode, [
      makeCollection({ id: 1, name: 'A', accessRole: 'owner', pendingSubmissionCount: 2, unreadNewLinkCount: 3, attentionCount: 5 }),
      makeCollection({ id: 2, name: 'B', accessRole: 'contributor', unreadNewLinkCount: 1, attentionCount: 1 }),
      makeCollection({ id: 3, name: 'Quiet', accessRole: 'owner', attentionCount: 0 }),
      makeCollection({ id: 4, name: 'Busy', accessRole: 'owner', pendingSubmissionCount: 20, unreadNewLinkCount: 100, attentionCount: 120 }),
    ]);

    expect(badgeText(renderer, 1)).toEqual(['5']);
    expect(badgeText(renderer, 2)).toEqual(['1']);
    expect(badgeText(renderer, 3)).toEqual([]);
    expect(badgeText(renderer, 4)).toEqual(['99+']);
    const labels = renderer.root.findAll(node => typeof node.props.onPress === 'function' && typeof node.props.accessibilityLabel === 'string')
      .map(node => node.props.accessibilityLabel);
    // Owned Collections say so in their spoken label (the crown itself is decorative); one of someone else's stays as it was.
    expect(labels).toContain(`${i18n.t('collections.myCategoriesTab')}, ${i18n.t('collections.attentionA11y', { name: 'Busy', count: 120 })}`);
    expect(labels).toContain(`${i18n.t('collections.myCategoriesTab')}, ${i18n.t('collections.attentionA11y', { name: 'A', count: 5 })}`);
    expect(labels).toContain(i18n.t('collections.attentionA11y', { name: 'B', count: 1 }));
  });

  it('the badge is not a button of its own - tapping the card opens the Collection as before', async () => {
    const renderer = await renderIn('grid', [makeCollection({ id: 1, name: 'A', accessRole: 'owner', attentionCount: 2, unreadNewLinkCount: 2 })]);

    expect(renderer.root.findAll(node => node.props.testID === 'collection-attention-1' && typeof node.props.onPress === 'function')).toHaveLength(0);
    const card = renderer.root.findAll(node => node.props.accessibilityLabel === `${i18n.t('collections.myCategoriesTab')}, ${i18n.t('collections.attentionA11y', { name: 'A', count: 2 })}` && typeof node.props.onPress === 'function')[0];
    await act(async () => {
      card.props.onPress();
    });
    expect(mockNavigate).toHaveBeenCalledWith('CollectionDetails', { collectionId: 1 });
  });

  it('opening a Collection clears its new-link part at once; its waiting approvals stay', async () => {
    const renderer = await renderIn('grid', [
      makeCollection({ id: 1, name: 'A', accessRole: 'owner', pendingSubmissionCount: 2, unreadNewLinkCount: 3, attentionCount: 5 }),
      makeCollection({ id: 2, name: 'B', accessRole: 'owner', unreadNewLinkCount: 1, attentionCount: 1 }),
    ]);

    act(() => emitCollectionNewLinksRead(1));
    act(() => emitCollectionNewLinksRead(2));

    expect(badgeText(renderer, 1)).toEqual(['2']);
    expect(badgeText(renderer, 2)).toEqual([]);
  });

  it('a 새 링크 or 승인 요청 Push while open refreshes the badges; a reaction or comment does not', async () => {
    await renderIn('grid', [makeCollection({ id: 1, name: 'A', accessRole: 'owner' })]);
    const before = jest.mocked(getCollections).mock.calls.length;

    act(() => emitSocialPushEvent({ type: 'collectionItemReaction', collectionId: 1 }));
    act(() => emitSocialPushEvent({ type: 'collectionItemComment', collectionId: 1 }));
    expect(jest.mocked(getCollections).mock.calls.length).toBe(before);

    // (Earlier tests' screens may still be mounted - so only 'none' vs 'at least one' is asserted.)
    await act(async () => emitSocialPushEvent({ type: 'collectionLinkSubmission', collectionId: 1 }));
    const afterSubmission = jest.mocked(getCollections).mock.calls.length;
    expect(afterSubmission).toBeGreaterThan(before);
    await act(async () => emitSocialPushEvent({ type: 'collectionItemsAdded', collectionId: 1 }));
    expect(jest.mocked(getCollections).mock.calls.length).toBeGreaterThan(afterSubmission);
  });
});

describe('CollectionsScreen - the request cards are gone from the list (requests live in each Collection)', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  const normal = [makeCollection({ id: 1, name: 'Plain', accessRole: 'owner' }), makeCollection({ id: 2, name: 'Shared', accessRole: 'submitter' })];

  async function renderIn(mode: 'grid' | 'list', total: number) {
    jest.mocked(getMyPendingSubmissionTotal).mockResolvedValue(total);
    jest.mocked(getCollections).mockImplementation(async () => ({ items: normal, nextCursor: null }));
    const renderer = await renderScreen();
    if (mode === 'list') {
      const listToggle = renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('common.viewList') && typeof node.props.onPress === 'function')[0];
      await act(async () => {
        listToggle.props.onPress();
      });
    }
    // Requests are shared-Collection work: the row lives on 공유 컬렉션 only.
    await act(async () => {
      renderer.root.findAll(node => node.props.testID === 'collections-filter-shared' && typeof node.props.onPress === 'function')[0].props.onPress();
    });
    return renderer;
  }
  const filterCell = (renderer: ReactTestRenderer.ReactTestRenderer, option: string) =>
    renderer.root.findAll(node => node.props.testID === `collections-filter-${option}` && typeof node.props.onPress === 'function')[0];

  it('nothing is attached to the 공유 컬렉션 tab any more - it is the plain tab', async () => {
    const renderer = await renderIn('grid', 5);

    expect(renderer.root.findAll(node => node.props.testID === 'collections-filter-shared-my-pending')).toHaveLength(0);
    expect(filterCell(renderer, 'shared').props.accessibilityLabel).toBeUndefined();
    expect(filterCell(renderer, 'shared').findAllByType(Text).map(text => String(text.props.children))).toEqual([i18n.t('collections.sharedCategoriesTab')]);
  });

  it.each(['grid', 'list'] as const)('%s: neither 보낸 승인 요청 nor 받은 승인 요청 is drawn, however many requests wait - and the server count is not even asked for', async mode => {
    const renderer = await renderIn(mode, 7);
    expect(renderer.root.findAll(node => node.props.testID === 'collections-filter-my-pending')).toHaveLength(0);
    expect(renderer.root.findAll(node => node.props.testID === 'collections-received-approvals')).toHaveLength(0);
    expect(renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('collections.myPendingSubmissions'))).toHaveLength(0);
    expect(getMyPendingSubmissionTotal).not.toHaveBeenCalled();
  });
});


describe('CollectionsScreen - no crown beside a Collection name (the Owner is marked on the avatar of a shared Collection)', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  async function renderIn(mode: 'grid' | 'list', collections: Collection[]) {
    jest.mocked(getMyPendingSubmissionTotal).mockResolvedValue(0);
    jest.mocked(getCollections).mockImplementation(async () => ({ items: collections, nextCursor: null }));
    const renderer = await renderScreen();
    if (mode === 'list') {
      const listToggle = renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('common.viewList') && typeof node.props.onPress === 'function')[0];
      await act(async () => {
        listToggle.props.onPress();
      });
    }
    return renderer;
  }
  const crown = (renderer: ReactTestRenderer.ReactTestRenderer, id: number) =>
    renderer.root.findAll(node => node.props.testID === `collection-owner-crown-${id}` && typeof node.type === 'string');
  const anyCrown = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAllByType(CrownIcon);
  const mixed = [
    makeCollection({ id: 1, name: 'Mine', accessRole: 'owner' }),
    makeCollection({ id: 2, name: 'Theirs', accessRole: 'contributor' }),
    makeCollection({ id: 3, name: 'Mine and shared', accessRole: 'owner', hasCollaborators: true }),
    makeCollection({ id: 4, name: 'Favorite of someone else', accessRole: 'viewer', isFavorite: true }),
    makeCollection({ id: 5, name: 'Proposer', accessRole: 'submitter' }),
  ];

  it.each(['grid', 'list'] as const)('%s: no Collection card has a crown - personal or shared, owned or joined', async mode => {
    const renderer = await renderIn(mode, mixed);

    for (const id of [1, 2, 3, 4, 5]) {
      expect(crown(renderer, id)).toHaveLength(0);
    }
    expect(anyCrown(renderer)).toHaveLength(0);
    // The names are plain text, never an emoji marker.
    expect(JSON.stringify(renderer.root.findAllByType(Text).map(text => text.props.children))).not.toContain('👑');
  });

  it.each(['grid', 'list'] as const)('%s: a long name is one ellipsized line with nothing before it', async mode => {
    const renderer = await renderIn(mode, [makeCollection({ id: 1, name: '아주아주 긴 컬렉션 이름 '.repeat(8), accessRole: 'owner' })]);

    const name = renderer.root.findAllByType(Text).find(node => typeof node.props.children === 'string' && node.props.children.startsWith('아주아주'))!;
    expect(name.props.numberOfLines).toBe(1);
    expect(StyleSheet.flatten(name.props.style)).toMatchObject({ flexShrink: 1 });
    const row = name.parent!;
    expect(StyleSheet.flatten(row.props.style)).toMatchObject({ flexDirection: 'row', alignItems: 'center', minWidth: 0 });
    expect(row.children).toHaveLength(1);
  });

  it.each(['grid', 'list'] as const)('%s: the card says it is mine to assistive technology without any visible ownership text, and the other markers stay', async mode => {
    const renderer = await renderIn(mode, [makeCollection({ id: 1, name: 'Mine', accessRole: 'owner', hasCollaborators: true, isFavorite: true })]);

    const labels = renderer.root.findAll(node => typeof node.props.onPress === 'function' && typeof node.props.accessibilityLabel === 'string').map(node => node.props.accessibilityLabel);
    expect(labels).toContain(`${i18n.t('collections.myCategoriesTab')}, Mine`);
    expect(labels).toContain(i18n.t('collections.removeFavorite'));
    expect(renderer.root.findAllByType(CollectionStatusBadges)).toHaveLength(1);
    expect(renderer.root.findAllByType(StarIcon).length).toBeGreaterThan(0);
  });

  it('no crown on any filter - 즐겨찾기, 전체, 내 컬렉션, 공유 컬렉션', async () => {
    const renderer = await renderIn('grid', mixed);
    for (const filter of ['favorites', 'all', 'owned', 'shared']) {
      await act(async () => {
        renderer.root.findAll(node => node.props.testID === `collections-filter-${filter}` && typeof node.props.onPress === 'function')[0].props.onPress();
      });
      expect(anyCrown(renderer)).toHaveLength(0);
    }
  });
});

describe('CollectionsScreen load failure', () => {
  afterEach(() => {
    jest.clearAllMocks();
  });

  it('a first load that fails is the shared state: broken link, the standard words, 다시 시도 - and retry recovers', async () => {
    setUpGetCollectionsMock();
    jest.mocked(getCollections).mockRejectedValueOnce(new Error('offline'));
    const renderer = await renderScreen();

    const failure = renderer.root.findAll(node => node.props.testID === 'collections-list-error')[0];
    expect(failure).toBeDefined();
    expect(failure.findAllByType(Text).map(node => node.props.children)).toEqual([
      i18n.t('importantState.loadFailedTitle'),
      i18n.t('importantState.loadFailedMessage'),
      i18n.t('importantState.retry'),
    ]);
    expect(failure.findAllByType(BrokenLinkIcon)).toHaveLength(1);
    expect(failure.findAllByType(InfoIcon)).toHaveLength(0);

    await act(async () => {
      renderer.root.find(node => node.props.testID === 'collections-list-error-retry' && typeof node.props.onPress === 'function').props.onPress();
    });
    expect(renderer.root.findAll(node => node.props.testID === 'collections-list-error')).toHaveLength(0);
    expect(renderer.root.findAllByProps({ children: ownedCollection.name }).length).toBeGreaterThan(0);
    act(() => renderer.unmount());
  });

  it('with cards already shown, a failed refresh keeps them, with the shared state above them (as 보관함) - and retry recovers', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    expect(renderer.root.findAllByProps({ children: ownedCollection.name }).length).toBeGreaterThan(0);

    jest.mocked(getCollections).mockRejectedValueOnce(new Error('offline'));
    await act(async () => {
      await renderer.root.findByType(FlatList).props.refreshControl.props.onRefresh();
    });

    // The cards stay...
    expect(renderer.root.findAllByProps({ children: ownedCollection.name }).length).toBeGreaterThan(0);
    expect(renderer.root.findAll(node => node.props.testID === 'collections-list-error')).toHaveLength(0);
    // ...and the failure is the shared LoadFailureState (broken link, the standard words, 다시 시도) - not the one-line row.
    const header = renderer.root.findAllByType(LoadFailureState);
    expect(header).toHaveLength(1);
    expect(header[0].props.testID).toBe('collections-refresh-failure');
    expect(header[0].findAllByType(Text).map(node => node.props.children)).toEqual([
      i18n.t('importantState.loadFailedTitle'),
      i18n.t('importantState.loadFailedMessage'),
      i18n.t('importantState.retry'),
    ]);
    expect(header[0].findAllByType(BrokenLinkIcon)).toHaveLength(1);
    expect(header[0].findAllByType(InfoIcon)).toHaveLength(0);
    expect(renderer.root.findAllByType(RefreshFailureNotice)).toHaveLength(0);

    // 다시 시도 reloads the same Collections list; once it succeeds the state goes and the cards are current.
    const callsBeforeRetry = jest.mocked(getCollections).mock.calls.length;
    await act(async () => {
      renderer.root.find(node => node.props.testID === 'collections-refresh-failure-retry' && typeof node.props.onPress === 'function').props.onPress();
    });
    expect(jest.mocked(getCollections).mock.calls.length).toBe(callsBeforeRetry + 1);
    expect(jest.mocked(getCollections).mock.calls[callsBeforeRetry][1]).toEqual(jest.mocked(getCollections).mock.calls[0][1]);
    expect(renderer.root.findAllByType(LoadFailureState)).toHaveLength(0);
    expect(renderer.root.findAllByProps({ children: ownedCollection.name }).length).toBeGreaterThan(0);
    act(() => renderer.unmount());
  });
});

describe('CollectionsScreen - 승인 대기 중 placeholders (my own waiting join requests)', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  const waiting = { requestId: 41, publicId: 'pub-private', name: '비공개 여행', icon: 'Folder', color: null, requestedAtUtc: '2026-10-09T00:00:00Z' };
  const cardById = (renderer: ReactTestRenderer.ReactTestRenderer) =>
    renderer.root.findAll(node => node.props.testID === 'collection-join-pending-41' && typeof node.props.onPress === 'function')[0];
  const allText = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAllByType(Text).map(text => String(text.props.children));
  const withdrawalDialog = (renderer: ReactTestRenderer.ReactTestRenderer) =>
    renderer.root.findAllByType(ConfirmDialog).find(dialog => dialog.props.title === i18n.t('sharedCollection.cancelJoinTitle'))!;

  async function renderWaiting(mode: 'grid' | 'list') {
    setUpGetCollectionsMock();
    jest.mocked(listMyJoinRequests).mockResolvedValue([waiting]);
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    if (mode === 'list') {
      const listToggle = renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('common.viewList') && typeof node.props.onPress === 'function')[0];
      await act(async () => {
        listToggle.props.onPress();
      });
    }
    return renderer;
  }

  it.each(['grid', 'list'] as const)('%s: shows the Collection name with a readable 승인 대기 중, and the other Collections stay', async mode => {
    const renderer = await renderWaiting(mode);

    expect(allText(renderer)).toEqual(expect.arrayContaining(['비공개 여행', i18n.t('collections.joinPending'), ownedCollection.name]));
    expect(cardById(renderer).props.accessibilityLabel).toBe(`비공개 여행, ${i18n.t('collections.joinPending')}`);
    act(() => renderer.unmount());
  });

  it.each(['grid', 'list'] as const)('%s: tapping opens the withdrawal dialog in place and keeping the request does not call the API', async mode => {
    const renderer = await renderWaiting(mode);
    const card = cardById(renderer);

    await act(async () => {
      card.props.onPress();
    });

    expect(mockNavigate).not.toHaveBeenCalled();
    expect(withdrawalDialog(renderer).props.visible).toBe(true);
    await act(async () => withdrawalDialog(renderer).props.onCancel());
    expect(withdrawalDialog(renderer).props.visible).toBe(false);
    expect(cancelMyJoinRequest).not.toHaveBeenCalled();
    expect(cardById(renderer)).toBeDefined();
    expect(card.props.onLongPress).toBeUndefined();
    expect(card.findAll(node => node.props.accessibilityLabel === i18n.t('collections.addFavorite'))).toHaveLength(0);
    act(() => renderer.unmount());
  });

  it.each([false, true])('calls the withdrawal API only once and preserves the card on failure (fails=%s)', async fails => {
    const renderer = await renderWaiting('grid');
    let finish!: () => void;
    let reject!: (error: Error) => void;
    const result = new Promise<void>((resolve, rejectPromise) => {
      finish = resolve;
      reject = rejectPromise;
    });
    jest.mocked(cancelMyJoinRequest).mockReturnValueOnce(result);
    const listReads = jest.mocked(getCollections).mock.calls.length;
    await act(async () => cardById(renderer).props.onPress());
    await act(async () => {
      const confirm = withdrawalDialog(renderer).props.onConfirm;
      confirm();
      confirm();
    });
    expect(cancelMyJoinRequest).toHaveBeenCalledTimes(1);
    expect(cancelMyJoinRequest).toHaveBeenCalledWith(expect.any(Function), 41);
    expect(cardById(renderer)).toBeDefined();

    await act(async () => {
      if (fails) {
        reject(new Error('offline'));
      } else {
        notifyJoinRequestWithdrawn(41);
        finish();
      }
    });
    expect(withdrawalDialog(renderer).props.visible).toBe(false);
    expect(mockNavigate).not.toHaveBeenCalled();
    if (fails) {
      expect(cardById(renderer)).toBeDefined();
      expect(getCollections).toHaveBeenCalledTimes(listReads);
    } else {
      expect(cardById(renderer)).toBeUndefined();
      expect(getCollections).toHaveBeenCalledTimes(listReads + 1);
    }
    await act(async () => renderer.unmount());
  });

  it('closes the withdrawal confirmation from its backdrop without withdrawing the request', async () => {
    const renderer = await renderWaiting('grid');
    await act(async () => cardById(renderer).props.onPress());
    const backdrop = withdrawalDialog(renderer).findAll(node =>
      node.props.accessibilityElementsHidden && typeof node.props.onPress === 'function',
    )[0];
    await act(async () => backdrop.props.onPress());
    expect(withdrawalDialog(renderer).props.visible).toBe(false);
    expect(cancelMyJoinRequest).not.toHaveBeenCalled();
    expect(mockNavigate).not.toHaveBeenCalled();
    expect(cardById(renderer)).toBeDefined();
    await act(async () => renderer.unmount());
  });

  it('removes a successfully withdrawn request immediately, even before a focus refetch', async () => {
    const renderer = await renderWaiting('grid');
    expect(cardById(renderer)).toBeDefined();
    await act(async () => { notifyJoinRequestWithdrawn(41); });
    expect(cardById(renderer)).toBeUndefined();
    await act(async () => renderer.unmount());
  });

  it('the waiting requests are read AFTER the Collections, so an approval in between can never show the placeholder and the real card together', async () => {
    const renderer = await renderWaiting('grid');

    const firstListOrder = jest.mocked(getCollections).mock.invocationCallOrder[0];
    const firstPendingOrder = jest.mocked(listMyJoinRequests).mock.invocationCallOrder[0];
    expect(firstPendingOrder).toBeGreaterThan(firstListOrder);

    // The real Collection arrives and the server no longer lists the request: exactly one card for it, no placeholder.
    jest.mocked(listMyJoinRequests).mockResolvedValue([]);
    await act(async () => {
      renderer.root.findAllByType(FlatList)[0].props.refreshControl.props.onRefresh();
    });
    expect(cardById(renderer)).toBeUndefined();
    expect(renderer.root.findByType(FlatList).props.data.filter((entry: { pendingJoin?: unknown }) => entry.pendingJoin)).toHaveLength(0);
    act(() => renderer.unmount());
  });

  it('a rejected request leaves nothing behind: no placeholder and no card', async () => {
    jest.mocked(listMyJoinRequests).mockResolvedValue([]);
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'shared');

    expect(cardById(renderer)).toBeUndefined();
    expect(allText(renderer)).not.toContain('비공개 여행');
    act(() => renderer.unmount());
  });

  it.each(['grid', 'list'] as const)('%s: a Collection with its own photo keeps it under the dim - and the tile is keyed per share link, not by the request id', async mode => {
    setUpGetCollectionsMock();
    jest.mocked(listMyJoinRequests).mockResolvedValue([{ ...waiting, iconImageUrl: 'https://blob.test/cover?sig=1', iconImageVersion: 'v1' }]);
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    if (mode === 'list') {
      const listToggle = renderer.root.findAll(node => node.props.accessibilityLabel === i18n.t('common.viewList') && typeof node.props.onPress === 'function')[0];
      await act(async () => {
        listToggle.props.onPress();
      });
    }

    const tile = cardById(renderer).findAllByType(CategoryIconTile)[0];
    expect(tile.props).toMatchObject({ imageUrl: 'https://blob.test/cover?sig=1', imageVersion: 'v1' });
    expect(tile.props.collectionId).toBe(require('../../collections/shareEntryTileKey').shareEntryTileKey('pub-private'));
    act(() => renderer.unmount());
  });

  it('a pending placeholder carries no red owner-action badge - the requester sees 승인 대기 중 only', async () => {
    const renderer = await renderWaiting('grid');

    expect(renderer.root.findAll(node => String(node.props.testID).startsWith('collection-attention-') && node.props.testID.includes(String(waiting.requestId)))).toHaveLength(0);
    expect(cardById(renderer).findAll(node => String(node.props.testID).startsWith('collection-attention'))).toHaveLength(0);
    act(() => renderer.unmount());
  });

  it('appears under 전체 and 공유 컬렉션 only, and is gone once the server no longer lists it', async () => {
    const renderer = await renderWaiting('grid');
    expect(cardById(renderer)).toBeDefined();

    await selectFilter(renderer, 'owned');
    expect(cardById(renderer)).toBeUndefined();
    await selectFilter(renderer, 'favorites');
    expect(cardById(renderer)).toBeUndefined();
    await selectFilter(renderer, 'shared');
    expect(cardById(renderer)).toBeDefined();

    jest.mocked(listMyJoinRequests).mockResolvedValue([]);
    await act(async () => {
      renderer.root.findAllByType(FlatList)[0].props.refreshControl.props.onRefresh();
    });
    expect(cardById(renderer)).toBeUndefined();
    act(() => renderer.unmount());
  });
});

describe('CollectionsScreen - 컬렉션 또는 링크 검색', () => {
  const searchField = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAllByType(ThemedTextInput).filter(input => input.props.testID === 'collections-search')[0];
  const type = async (renderer: ReactTestRenderer.ReactTestRenderer, text: string) => {
    await act(async () => {
      searchField(renderer).props.onChangeText(text);
    });
  };
  const pause = async (ms: number) => {
    await act(async () => {
      jest.advanceTimersByTime(ms);
    });
  };
  const optionsOfLastCall = () => jest.mocked(getCollections).mock.calls.at(-1)?.[1] as GetCollectionsOptions;

  beforeEach(() => {
    jest.useFakeTimers();
    setUpGetCollectionsMock();
  });
  afterEach(() => {
    jest.useRealTimers();
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  it('sits below the four filters and the request rows (the Web order), above the list, as the themed search field with its label and clear button', async () => {
    const renderer = await renderScreen();
    const field = searchField(renderer);
    expect(field.props.accessibilityLabel).toBe(i18n.t('collections.listSearchPlaceholder'));
    expect(field.props.placeholder).toBe(i18n.t('collections.listSearchPlaceholder'));
    // The shared SearchField uses the themed input (placeholder / caret from the theme).
    expect(renderer.root.findAllByType(ThemedTextInput).some(input => input.props.testID === 'collections-search')).toBe(true);
    const hostOrder = renderer.root.findAll(node => typeof node.type === 'string').map(node => String(node.props.testID ?? node.props.accessibilityRole ?? ''));
    const searchIndex = hostOrder.indexOf('collections-search');
    expect(searchIndex).toBeGreaterThan(-1);
    expect(searchIndex).toBeGreaterThan(hostOrder.indexOf('tablist'));
    act(() => renderer.unmount());
  });

  it('typing asks the SERVER only after a pause (250ms): M-i-l-i is one request, with q and the current tab as the scope', async () => {
    const renderer = await renderScreen();
    jest.mocked(getCollections).mockClear();
    for (const text of ['M', 'Mi', 'Mil', 'Mili']) {
      await type(renderer, text);
      await pause(100);
    }
    expect(getCollections).not.toHaveBeenCalled();
    await pause(250);
    expect(getCollections).toHaveBeenCalledTimes(1);
    expect(optionsOfLastCall()).toEqual({ scope: 'favorites', limit: 24, search: 'Mili' });
    act(() => renderer.unmount());
  });

  it('no search = the request exactly as before (no q at all); clearing is at once and goes back to the plain list', async () => {
    const renderer = await renderScreen();
    expect(optionsOfLastCall()).toEqual({ scope: 'favorites', limit: 24 });
    await type(renderer, 'Mili');
    await pause(260);
    expect(optionsOfLastCall().search).toBe('Mili');
    await type(renderer, '');
    expect(optionsOfLastCall()).toEqual({ scope: 'favorites', limit: 24 });
    // Blank is no search either.
    await type(renderer, '   ');
    await pause(260);
    expect(optionsOfLastCall().search).toBeUndefined();
    act(() => renderer.unmount());
  });

  it('keeps the term when the tab changes (each tab is read with it), and the other tabs never show another term\'s cards', async () => {
    const renderer = await renderScreen();
    await type(renderer, 'Mili');
    await pause(260);
    await selectFilter(renderer, 'owned');
    expect(optionsOfLastCall()).toEqual({ scope: 'owned', limit: 24, search: 'Mili' });
    await selectFilter(renderer, 'shared');
    expect(optionsOfLastCall()).toEqual({ scope: 'shared', limit: 24, search: 'Mili' });
    expect(searchField(renderer).props.value).toBe('Mili');
    act(() => renderer.unmount());
  });

  it('a result with nothing says so (not the empty-account text); clearing brings the plain list back', async () => {
    jest.mocked(getCollections).mockImplementation(async (_request, options: GetCollectionsOptions = {}) => (options.search ? { items: [], nextCursor: null } : { items: allCollections, nextCursor: null }));
    const renderer = await renderScreen();
    await type(renderer, 'zzzz');
    await pause(260);
    const empty = renderer.root.findByProps({ testID: 'collections-search-empty' });
    expect(empty.props.children).toBe(i18n.t('history.searchEmpty'));
    await type(renderer, '');
    expect(renderer.root.findAllByProps({ testID: 'collections-search-empty' })).toHaveLength(0);
    act(() => renderer.unmount());
  });

  it('a late answer of an old term never replaces the newer list (stale request protection)', async () => {
    let releaseOld: (page: { items: Collection[]; nextCursor: string | null }) => void = () => undefined;
    jest.mocked(getCollections).mockImplementation(async (_request, options: GetCollectionsOptions = {}) => {
      if (options.search === 'old') {
        return new Promise(resolve => {
          releaseOld = resolve;
        });
      }
      return { items: options.search === 'new' ? [sharedCollection] : allCollections, nextCursor: null };
    });
    const renderer = await renderScreen();
    await type(renderer, 'old');
    await pause(260);
    await type(renderer, 'new');
    await pause(260);
    await act(async () => releaseOld({ items: [ownedCollection], nextCursor: null }));
    const data = renderer.root.findAllByType(FlatList)[0].props.data as Collection[];
    expect(data.map(entry => entry.id)).toEqual([sharedCollection.id]);
    act(() => renderer.unmount());
  });

  it('the next page is read with the term of the page it continues (cursor + q)', async () => {
    jest.mocked(getCollections).mockImplementation(async (_request, options: GetCollectionsOptions = {}) => (options.cursor ? { items: [sharedCollection], nextCursor: null } : { items: [ownedCollection], nextCursor: 'next' }));
    const renderer = await renderScreen();
    await type(renderer, 'Mili');
    await pause(260);
    await act(async () => {
      renderer.root.findAllByType(FlatList)[0].props.onEndReached();
    });
    expect(optionsOfLastCall()).toEqual({ scope: 'favorites', limit: 24, cursor: 'next', search: 'Mili' });
    act(() => renderer.unmount());
  });

  it('a long term is cut at the server\'s 100 characters; the input is not changed', async () => {
    const renderer = await renderScreen();
    await type(renderer, 'a'.repeat(130));
    await pause(260);
    expect(optionsOfLastCall().search).toHaveLength(100);
    expect(searchField(renderer).props.value).toHaveLength(130);
    act(() => renderer.unmount());
  });

  it('the matching is the server\'s: the screen has no client-side name filter and reads no Collection\'s links', () => {
    const fsx = jest.requireActual<{ readFileSync(file: string, encoding: string): string }>('fs');
    const pathx = jest.requireActual<{ join(...parts: string[]): string }>('path');
    const source = fsx.readFileSync(pathx.join(__dirname, '../CollectionsScreen.tsx'), 'utf8');
    expect(source).not.toMatch(/toLowerCase\(\)\.includes|getCollectionItems|getCollectionItemsPage/);
    expect(source).toContain('...searchOption()');
  });

  it('the placeholder exists in all 17 languages, translated', () => {
    const fsx = jest.requireActual<{ readFileSync(file: string, encoding: string): string; readdirSync(dir: string): string[] }>('fs');
    const pathx = jest.requireActual<{ join(...parts: string[]): string }>('path');
    const dir = pathx.join(__dirname, '../../i18n/locales');
    const en = JSON.parse(fsx.readFileSync(pathx.join(dir, 'en.json'), 'utf8')).collections.listSearchPlaceholder;
    for (const file of fsx.readdirSync(dir)) {
      const value = JSON.parse(fsx.readFileSync(pathx.join(dir, file), 'utf8')).collections.listSearchPlaceholder;
      expect(typeof value).toBe('string');
      if (file !== 'en.json') {
        expect(value).not.toBe(en);
      }
    }
  });
});

describe('CollectionsScreen - 검색 자동완성 (quick suggestions)', () => {
  // react-test-renderer has no native views: measureInWindow is answered here. The container (the screen's measuring box) fills a 400x800
  // window at y=24 (below the status bar); the search field's own box is at x=20 / y=140, 360 wide and 48 tall.
  const ROOT = { x: 0, y: 24, width: 400, height: 776 };
  const SEARCH = { x: 20, y: 140, width: 360, height: 48 };
  const rectOf = (rect: { x: number; y: number; width: number; height: number }) => (callback: (x: number, y: number, width: number, height: number) => void) =>
    callback(rect.x, rect.y, rect.width, rect.height);
  // The React Native jest mock of View gives every instance a (jest.fn) measureInWindow: answered here for the two measured boxes.
  const renderWithLayout = async () => {
    const renderer = await renderScreen();
    const boxes = renderer.root.findAll(node => typeof (node.instance as { measureInWindow?: unknown } | null)?.measureInWindow === 'function');
    const rootBox = boxes.find(node => node.props.pointerEvents === 'none');
    const searchBox = boxes.find(node => typeof node.props.onLayout === 'function' && node.props.collapsable === false);
    expect(rootBox).toBeDefined();
    expect(searchBox).toBeDefined();
    // The mocked method is one shared jest.fn: it tells the two boxes apart by the instance it is called on.
    (rootBox?.instance.measureInWindow as jest.Mock).mockImplementation(function measure(this: unknown, callback: (x: number, y: number, width: number, height: number) => void) {
      rectOf(this === rootBox?.instance ? ROOT : SEARCH)(callback);
    });
    return renderer;
  };
  const searchField = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAll(node => node.props.testID === 'collections-search' && typeof node.props.onChangeText === 'function')[0];
  const focus = async (renderer: ReactTestRenderer.ReactTestRenderer) => {
    await act(async () => {
      searchField(renderer).props.onFocus();
    });
  };
  const type = async (renderer: ReactTestRenderer.ReactTestRenderer, text: string) => {
    await act(async () => {
      searchField(renderer).props.onChangeText(text);
    });
  };
  const pause = async (ms: number) => {
    await act(async () => {
      jest.advanceTimersByTime(ms);
    });
  };
  const panels = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAll(node => node.props.testID === 'collection-suggestions' && typeof node.type === 'string');
  const rows = (renderer: ReactTestRenderer.ReactTestRenderer, testID: string) => renderer.root.findAll(node => node.props.testID === testID && typeof node.props.onPress === 'function');
  const textsOf = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAllByType(Text).map(node => [node.props.children].flat().join(''));
  const link = (itemId: number, collectionId: number, title: string, hostname: string | null = 'youtube.com', isMine = true, url = `https://${hostname ?? 'x.test'}/watch?v=${itemId}`) => ({
    itemId,
    collectionId,
    collectionName: `Col ${collectionId}`,
    title,
    hostname,
    isMine,
    url,
  });
  const answer = (links = [link(10, 1, 'Mili - TIAN TIAN')]) => ({ collections: [ownedCollection], links });

  beforeEach(() => {
    jest.useFakeTimers();
    setUpGetCollectionsMock();
    jest.mocked(getCollectionSuggestions).mockResolvedValue(answer());
  });
  afterEach(() => {
    jest.useRealTimers();
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  it('asks only while the box has focus and text - after the same 250ms pause as the list, once per burst, 1 character included', async () => {
    const renderer = await renderWithLayout();
    await type(renderer, 'tian');
    await pause(400);
    expect(getCollectionSuggestions).not.toHaveBeenCalled(); // typed, but never focused
    await focus(renderer);
    for (const text of ['t', 'ti', 'tia', 'tian']) {
      await type(renderer, text);
      await pause(100);
    }
    expect(getCollectionSuggestions).not.toHaveBeenCalled();
    await pause(250);
    expect(getCollectionSuggestions).toHaveBeenCalledTimes(1);
    expect(jest.mocked(getCollectionSuggestions).mock.calls[0][1]).toEqual({ scope: 'favorites', search: 'tian' });
    await type(renderer, 't');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(jest.mocked(getCollectionSuggestions).mock.calls.at(-1)?.[1]).toEqual({ scope: 'favorites', search: 't' });
    act(() => renderer.unmount());
  });

  it('draws Collections and links under the field: the link second line is "Collection · host"; the headings are the existing words', async () => {
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(1);
    expect(rows(renderer, 'collection-suggestion-collection')).toHaveLength(1);
    expect(rows(renderer, 'collection-suggestion-link')).toHaveLength(1);
    const texts = textsOf(renderer);
    expect(texts).toContain('Mili - TIAN TIAN');
    expect(texts).toContain('Col 1 · youtube.com');
    expect(texts).toContain(i18n.t('collections.title'));
    expect(texts).toContain(i18n.t('collections.searchSuggestionLinks'));
    // The list below is still the complete answer for the same text (the screen's own request is unchanged).
    expect(jest.mocked(getCollections).mock.calls.at(-1)?.[1]).toEqual({ scope: 'favorites', limit: 24, search: 'tian' });
    act(() => renderer.unmount());
  });

  it('draws at most three Collections and six links - six links of ONE Collection included', async () => {
    jest.mocked(getCollectionSuggestions).mockResolvedValue({
      collections: [1, 2, 3, 4].map(id => makeCollection({ id: 100 + id, name: `S${id}` })),
      links: [1, 2, 3, 4, 5, 6, 7, 8].map(id => link(id, 1, `L${id}`)),
    });
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 's');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(rows(renderer, 'collection-suggestion-collection')).toHaveLength(3);
    expect(rows(renderer, 'collection-suggestion-link')).toHaveLength(6);
    act(() => renderer.unmount());
  });

  it('tapping a Collection opens it; tapping a link opens it IN its Collection (own / another member), and closes the panel', async () => {
    jest.mocked(getCollectionSuggestions).mockResolvedValue(answer([link(10, 7, 'Mine'), link(11, 8, 'Theirs', null, false)]));
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'x');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    await act(async () => {
      rows(renderer, 'collection-suggestion-collection')[0].props.onPress();
    });
    expect(mockNavigate).toHaveBeenLastCalledWith('CollectionDetails', { collectionId: 1 });
    expect(panels(renderer)).toHaveLength(0);

    await focus(renderer);
    await type(renderer, 'xy');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(1);
    await act(async () => {
      rows(renderer, 'collection-suggestion-link')[0].props.onPress();
    });
    expect(mockNavigate).toHaveBeenLastCalledWith('CollectionDetails', { collectionId: 7, openItem: { itemId: 10, focus: null, shared: false } });
    await focus(renderer);
    await type(renderer, 'xyz');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    await act(async () => {
      rows(renderer, 'collection-suggestion-link')[1].props.onPress();
    });
    expect(mockNavigate).toHaveBeenLastCalledWith('CollectionDetails', { collectionId: 8, openItem: { itemId: 11, focus: null, shared: true } });
    expect(searchField(renderer).props.value).toBe('xyz'); // the text (and the list) stay for the way back
    act(() => renderer.unmount());
  });

  it('clearing closes it at once; blur closes it; dragging the list closes it', async () => {
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(1);
    await type(renderer, '');
    expect(panels(renderer)).toHaveLength(0);

    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(1);
    await act(async () => {
      searchField(renderer).props.onBlur();
    });
    expect(panels(renderer)).toHaveLength(0);

    await focus(renderer);
    await type(renderer, 'tiany');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(1);
    await act(async () => {
      renderer.root.findAllByType(FlatList)[0].props.onScrollBeginDrag();
    });
    expect(panels(renderer)).toHaveLength(0);
    act(() => renderer.unmount());
  });

  it('a touch outside the field and the panel closes it (no keyboard event needed - a hardware keyboard shows none); inside it stays; the text stays', async () => {
    const renderer = await renderWithLayout();
    // Touches bubble from the touched view outward: an inner handler runs before the screen root's.
    const screenRoot = () => renderer.root.findAllByType(TabScreenSafeArea).filter(node => typeof node.props.onTouchStart === 'function')[0];
    const touchFrom = async (inner?: { props: { onTouchStart?: () => void } }) => {
      await act(async () => {
        inner?.props.onTouchStart?.();
        screenRoot().props.onTouchStart();
      });
    };
    const searchBox = () => renderer.root.findAll(node => typeof node.props.onLayout === 'function' && node.props.collapsable === false && typeof node.props.onTouchStart === 'function')[0];
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(1);

    await touchFrom(panels(renderer)[0]);
    expect(panels(renderer)).toHaveLength(1);
    await touchFrom(searchBox());
    expect(panels(renderer)).toHaveLength(1);

    await touchFrom();
    expect(panels(renderer)).toHaveLength(0);
    expect(searchField(renderer).props.value).toBe('tian');

    // Typing again brings it back.
    await type(renderer, 'tiany');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(1);
    act(() => renderer.unmount());
  });

  it('follows the tab: each tab asks for its own scope and never draws another tab answer', async () => {
    jest.mocked(getCollectionSuggestions).mockImplementation(async (_request, options) =>
      options.scope === 'shared' ? { collections: [sharedCollection], links: [] } : { collections: [ownedCollection], links: [] },
    );
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'a');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(textsOf(renderer)).toContain('All A');
    await selectFilter(renderer, 'shared');
    // The favorites answer is gone at once (never shown under the shared tab) ...
    expect(panels(renderer)).toHaveLength(0);
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    // ... and the shared tab's own request has been made.
    expect(jest.mocked(getCollectionSuggestions).mock.calls.at(-1)?.[1]).toEqual({ scope: 'shared', search: 'a' });
    expect(textsOf(renderer)).toContain(sharedCollection.name);
    act(() => renderer.unmount());
  });

  it('a late answer of an old text never replaces the newer one', async () => {
    let releaseOld: (value: { collections: Collection[]; links: [] }) => void = () => undefined;
    jest.mocked(getCollectionSuggestions).mockImplementation(async (_request, options) => {
      if (options.search === 'old') {
        return new Promise(resolve => {
          releaseOld = resolve;
        });
      }
      return { collections: [sharedCollection], links: [] };
    });
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'old');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    await type(renderer, 'new');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    await act(async () => releaseOld({ collections: [ownedCollection], links: [] }));
    expect(textsOf(renderer)).toContain(sharedCollection.name);
    expect(rows(renderer, 'collection-suggestion-collection')).toHaveLength(1);
    act(() => renderer.unmount());
  });

  it('a failing suggestion request only leaves the panel away - the list is unaffected', async () => {
    jest.mocked(getCollectionSuggestions).mockRejectedValue(new Error('boom'));
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(0);
    expect(renderer.root.findAllByProps({ testID: 'collections-list-error' })).toHaveLength(0);
    expect(jest.mocked(getCollections).mock.calls.at(-1)?.[1]).toEqual({ scope: 'favorites', limit: 24, search: 'tian' });
    const data = renderer.root.findAllByType(FlatList)[0].props.data as Collection[];
    expect(data.length).toBeGreaterThan(0);
    act(() => renderer.unmount());
  });

  it('nothing to suggest = no panel', async () => {
    jest.mocked(getCollectionSuggestions).mockResolvedValue({ collections: [], links: [] });
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'zzz');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(0);
    act(() => renderer.unmount());
  });

  it('is a floating overlay: absolute, with zIndex and Android elevation, rows at least 44dp, under the themed field', async () => {
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    const flat = StyleSheet.flatten(panels(renderer)[0].props.style);
    expect(flat.position).toBe('absolute');
    expect(flat.zIndex).toBeGreaterThan(0);
    expect(flat.elevation).toBeGreaterThan(0);
    // Right under the field's measured bottom edge (not over it), with the field's own left / width.
    expect(flat.top).toBe(SEARCH.y - ROOT.y + SEARCH.height + spacing.xs);
    expect(flat.top).toBeGreaterThanOrEqual(SEARCH.y - ROOT.y + SEARCH.height);
    expect(flat.left).toBe(SEARCH.x - ROOT.x);
    expect(flat.width).toBe(SEARCH.width);
    expect(flat.maxHeight).toBeGreaterThan(0);
    expect(renderer.root.findAllByType(ThemedTextInput).some(input => input.props.testID === 'collections-search')).toBe(true);
    const rowStyle = StyleSheet.flatten((rows(renderer, 'collection-suggestion-link')[0].props.style as (state: { pressed: boolean }) => never)({ pressed: false }));
    expect((rowStyle as { minHeight: number }).minHeight).toBeGreaterThanOrEqual(44);
    act(() => renderer.unmount());
  });

  it('a link row has the "open original" icon at its end (44dp, labelled); a Collection row has none', async () => {
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    const external = rows(renderer, 'collection-suggestion-external');
    expect(external).toHaveLength(1);
    expect(external[0].props.accessibilityLabel).toBe(i18n.t('item.goToUrlA11y'));
    const style = StyleSheet.flatten((external[0].props.style as (state: { pressed: boolean }) => never)({ pressed: false })) as { height: number; width: number };
    expect(style.height).toBeGreaterThanOrEqual(44);
    expect(style.width).toBeGreaterThanOrEqual(44);
    // The Collection suggestion carries no such button.
    expect(rows(renderer, 'collection-suggestion-collection')).toHaveLength(1);
    expect(renderer.root.findAll(node => node.props.testID === 'collection-suggestion-collection').every(node => node.findAll(inner => inner.props.testID === 'collection-suggestion-external').length === 0)).toBe(true);
    act(() => renderer.unmount());
  });

  it('pressing the icon opens the saved address and nothing else: no navigation, the search / tab / panel stay as they were', async () => {
    const open = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
    jest.mocked(getCollectionSuggestions).mockResolvedValue(answer([link(10, 7, 'Mine', 'youtube.com', true, 'https://www.youtube.com/watch?v=abc')]));
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    await act(async () => {
      rows(renderer, 'collection-suggestion-external')[0].props.onPress();
    });
    expect(open).toHaveBeenCalledTimes(1);
    expect(open).toHaveBeenCalledWith('https://www.youtube.com/watch?v=abc');
    expect(mockNavigate).not.toHaveBeenCalled();
    expect(searchField(renderer).props.value).toBe('tian');
    expect(panels(renderer)).toHaveLength(1);
    expect(jest.mocked(getCollections).mock.calls.at(-1)?.[1]).toEqual({ scope: 'favorites', limit: 24, search: 'tian' });
    open.mockRestore();
    act(() => renderer.unmount());
  });

  it('the row itself still opens the Juple link, and does not open the original', async () => {
    const open = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
    jest.mocked(getCollectionSuggestions).mockResolvedValue(answer([link(10, 7, 'Mine')]));
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'x');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    await act(async () => {
      rows(renderer, 'collection-suggestion-link')[0].props.onPress();
    });
    expect(mockNavigate).toHaveBeenLastCalledWith('CollectionDetails', { collectionId: 7, openItem: { itemId: 10, focus: null, shared: false } });
    expect(open).not.toHaveBeenCalled();
    open.mockRestore();
    act(() => renderer.unmount());
  });

  it('only http(s) addresses get the icon - javascript:, data:, file: and junk get none (so nothing unsafe can be opened from here)', async () => {
    jest.mocked(getCollectionSuggestions).mockResolvedValue(
      answer([
        link(1, 1, 'A', 'a.test', true, `${'java'}script:alert(1)`),
        link(2, 1, 'B', 'a.test', true, 'data:text/html,x'),
        link(3, 2, 'C', 'a.test', true, 'file:///etc/passwd'),
        link(4, 2, 'D', 'a.test', true, 'not a url'),
        link(5, 3, 'E', 'a.test', true, 'https://a.test/ok'),
      ]),
    );
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'a');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    // All five links are drawn; only the https one has the icon (the rest are unsafe or no address at all).
    expect(rows(renderer, 'collection-suggestion-link')).toHaveLength(5);
    expect(rows(renderer, 'collection-suggestion-external')).toHaveLength(1);
    act(() => renderer.unmount());
  });

  it('a failing open leaves the search, the tab and the list exactly as they were', async () => {
    const open = jest.spyOn(Linking, 'openURL').mockRejectedValue(new Error('no app'));
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    await act(async () => {
      rows(renderer, 'collection-suggestion-external')[0].props.onPress();
    });
    expect(open).toHaveBeenCalled();
    expect(searchField(renderer).props.value).toBe('tian');
    expect(renderer.root.findAllByProps({ testID: 'collections-list-error' })).toHaveLength(0);
    open.mockRestore();
    act(() => renderer.unmount());
  });

  it('is built from sibling Pressables (no nesting) and reuses the existing icon, label and failure strings', () => {
    const fsx = jest.requireActual<{ readFileSync(file: string, encoding: string): string }>('fs');
    const pathx = jest.requireActual<{ join(...parts: string[]): string }>('path');
    const panel = fsx.readFileSync(pathx.join(__dirname, '../../collections/CollectionSuggestionPanel.tsx'), 'utf8');
    expect(panel).toContain("import { ExternalLinkIcon } from '../icons/ExternalLinkIcon';");
    expect(panel).toMatch(/<View key=\{row\.key\} style=\{styles\.linkRow\}>\s*<Pressable[\s\S]*?<\/Pressable>\s*\{row\.externalUrl !== null \? \(\s*<Pressable/);
    const screen = fsx.readFileSync(pathx.join(__dirname, '../CollectionsScreen.tsx'), 'utf8');
    expect(screen).toContain("t('item.urlOpenFailed')");
    expect(screen).toContain("t('item.goToUrlA11y')");
    expect(screen).toContain('isHttpUrl(url)');
  });

  it('keeps the suggestions in memory only and adds no overlay dependency', () => {
    const fsx = jest.requireActual<{ readFileSync(file: string, encoding: string): string }>('fs');
    const pathx = jest.requireActual<{ join(...parts: string[]): string }>('path');
    const files = ['../CollectionsScreen.tsx', '../../collections/useCollectionSuggestions.ts', '../../collections/CollectionSuggestionPanel.tsx', '../../collections/collectionSuggestions.ts'];
    for (const file of files) {
      const source = fsx.readFileSync(pathx.join(__dirname, file), 'utf8');
      expect(source).not.toMatch(/AsyncStorage|react-native-portal/);
    }
  });

  it('the Links heading exists in all 17 languages', () => {
    const fsx = jest.requireActual<{ readFileSync(file: string, encoding: string): string; readdirSync(dir: string): string[] }>('fs');
    const pathx = jest.requireActual<{ join(...parts: string[]): string }>('path');
    const dir = pathx.join(__dirname, '../../i18n/locales');
    const files = fsx.readdirSync(dir).filter(file => file.endsWith('.json'));
    expect(files).toHaveLength(17);
    for (const file of files) {
      const value = JSON.parse(fsx.readFileSync(pathx.join(dir, file), 'utf8')).collections.searchSuggestionLinks;
      expect(typeof value).toBe('string');
      expect(value.trim().length).toBeGreaterThan(0);
    }
  });

  it('the panel is a scrollable list with its own maximum height (the field above never moves)', async () => {
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    const scroll = renderer.root.findAll(node => node.props.testID === 'collection-suggestions-scroll' && typeof node.type !== 'string')[0];
    expect(scroll.props.keyboardShouldPersistTaps).toBe('handled');
    expect(scroll.props.nestedScrollEnabled).toBe(true);
    const flat = StyleSheet.flatten(panels(renderer)[0].props.style);
    expect(flat.maxHeight).toBe(ROOT.y + ROOT.height - (ROOT.y + flat.top));
    act(() => renderer.unmount());
  });

  it('is measured from the field\'s window rectangle - no scroll offset, safe area or header height is added up by hand, and the panel is not part of the list header', () => {
    const fsx = jest.requireActual<{ readFileSync(file: string, encoding: string): string }>('fs');
    const pathx = jest.requireActual<{ join(...parts: string[]): string }>('path');
    const screen = fsx.readFileSync(pathx.join(__dirname, '../CollectionsScreen.tsx'), 'utf8');
    expect(screen).toContain('measureInWindow');
    expect(screen).toContain('getSuggestionOverlayFrame');
    expect(screen).not.toMatch(/searchRowY|searchFieldHeight|scrollY|contentOffset/);
    // The header layout forwards every scroll event of the list to this listener (the header itself moves natively).
    expect(screen).toContain('onScrollEvent={suggestionsOpen ? measureOverlay : undefined}');
    expect(screen).toContain('requestAnimationFrame');
    // The overlay is a direct child of the screen, after the list - not inside ListHeaderComponent.
    expect(screen.indexOf('<CollectionSuggestionPanel')).toBeGreaterThan(screen.indexOf('ListFooterComponent'));
  });

  it('typing keeps the focus: the panel never takes touches away from the field (it sits below it) and clear still works', async () => {
    const renderer = await renderWithLayout();
    await focus(renderer);
    await type(renderer, 'tian');
    await pause(260);
    await pause(20); // the frame is measured on the next animation frame
    expect(panels(renderer)).toHaveLength(1);
    await type(renderer, 'tians');
    expect(searchField(renderer).props.value).toBe('tians');
    await act(async () => {
      renderer.root.findAll(node => node.props.testID === 'collections-search-clear')[0]?.props.onPress?.();
    });
    expect(searchField(renderer).props.value).toBe('');
    expect(panels(renderer)).toHaveLength(0);
    act(() => renderer.unmount());
  });

});

describe('CollectionsScreen - long-press starts multi-selection (no centered menu)', () => {
  afterEach(() => {
    jest.clearAllMocks();
    mockRouteParams = undefined;
  });

  const topBar = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAllByProps({ testID: 'selection-top-bar' });
  const overlays = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAllByProps({ testID: 'selection-overlay' }).filter(node => typeof node.props.onPress === 'function');
  const longPressRow = async (renderer: ReactTestRenderer.ReactTestRenderer, name: string) => {
    const row = renderer.root
      .findAll(node => typeof node.props.onLongPress === 'function')
      .find(node => node.findAllByType(Text).some(textNode => textNode.props.children === name));
    await act(async () => row!.props.onLongPress());
  };

  it('a long-press selects that Collection: the selection header appears and every card becomes a checkbox', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    expect(topBar(renderer)).toHaveLength(0);
    expect(overlays(renderer)).toHaveLength(0);

    await longPressRow(renderer, 'All A');

    expect(topBar(renderer).length).toBeGreaterThan(0);
    expect(renderer.root.findByProps({ testID: 'selection-count' }).props.children).toBe(i18n.t('selection.selectedCount', { count: 1 }));
    expect(overlays(renderer)).toHaveLength(2);
    expect(mockNavigate).not.toHaveBeenCalled();
  });

  it('a tap while selecting chooses the other card and never opens it; the close button leaves selection', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    await longPressRow(renderer, 'All A');

    await act(async () => overlays(renderer)[1].props.onPress());
    expect(renderer.root.findByProps({ testID: 'selection-count' }).props.children).toBe(i18n.t('selection.selectedCount', { count: 2 }));
    expect(mockNavigate).not.toHaveBeenCalled();

    await act(async () => renderer.root.findByProps({ testID: 'selection-exit' }).props.onPress());
    expect(topBar(renderer)).toHaveLength(0);
    expect(overlays(renderer)).toHaveLength(0);
  });

  const frames = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAll(node => node.props.testID === 'selection-image-frame' && typeof node.type === 'string');
  const marks = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAll(node => node.props.testID === 'selection-image-mark' && typeof node.type === 'string');

  it.each(['grid', 'list'] as const)('%s: only the PICTURE is framed (thin border + tint when chosen); the name is not wrapped; every card has the check circle at the same corner place', async mode => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange(mode));
    expect(marks(renderer)).toHaveLength(0); // not selecting: no check circles at all
    await longPressRow(renderer, 'All A');

    // One frame and one check per card; chosen and not-chosen cards use the same place.
    expect(frames(renderer)).toHaveLength(2);
    const [chosen, plain] = marks(renderer).map(mark => StyleSheet.flatten(mark.props.style));
    expect(marks(renderer)).toHaveLength(2);
    expect(chosen.start).toBe(plain.start);
    expect(chosen.top).toBe(plain.top);
    // On the corner, half out of the picture - exactly the place the lock badge used to have (and the shared badge still has at the bottom).
    expect(chosen.start).toBe(STATUS_BADGE_CORNER_OFFSET);
    expect(chosen.top).toBe(STATUS_BADGE_CORNER_OFFSET);
    expect(chosen.width).toBe(mode === 'grid' ? 20 : 18);

    const [chosenFrame, plainFrame] = frames(renderer).map(frame => StyleSheet.flatten(frame.props.style));
    expect(chosenFrame.borderWidth).toBeLessThanOrEqual(2);
    expect(chosenFrame.borderColor).toBeDefined();
    expect(chosenFrame.backgroundColor).toBeDefined();
    expect(plainFrame.borderWidth).toBeUndefined();

    // The frame belongs to the picture: the name's text is not inside the frame's parent box.
    const frameParent = frames(renderer)[0].parent!;
    const nameInside = frameParent.findAll(node => node.type === Text && node.props.children === 'All A');
    expect(nameInside).toHaveLength(0);

    await act(async () => renderer.root.findByProps({ testID: 'selection-exit' }).props.onPress());
    expect(marks(renderer)).toHaveLength(0);
  });

  const badgeStyle = (renderer: ReactTestRenderer.ReactTestRenderer, testID: string) =>
    StyleSheet.flatten(renderer.root.findAll(node => node.props.testID === testID && typeof node.type === 'string')[0].props.style);

  const nameLocks = (renderer: ReactTestRenderer.ReactTestRenderer) => renderer.root.findAll(node => node.props.testID === 'collection-name-lock' && typeof node.type === 'string');

  it.each(['grid', 'list'] as const)('%s: the padlock is before the NAME of a locked Collection (not on the picture); selecting changes nothing about it, and the check never meets another marker', async mode => {
    setUpGetCollectionsMock();
    const both = [
      makeCollection({ id: 1, name: 'All A', isLocked: true, accessRole: 'contributor', hasCollaborators: true }),
      makeCollection({ id: 2, name: 'All B', accessRole: 'owner' }),
    ];
    jest.mocked(getCollections).mockImplementation(async () => ({ items: both, nextCursor: null }));
    // A shared Collection read alone also asks for its own notification setting (More menu) - answered here.
    (jest.requireMock('../../collections/api/collectionsApi').getCollectionNotificationPreference as jest.Mock).mockResolvedValue({ newItemNotificationsEnabled: true });
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange(mode));

    // Only the locked Collection has a padlock, and it is in the name's row, ahead of the name text.
    expect(nameLocks(renderer)).toHaveLength(1);
    expect(renderer.root.findAll(node => node.props.testID === 'collection-badge-locked')).toHaveLength(0);
    // The name's row: the nearest ancestor of the padlock that also holds the name text.
    let row = nameLocks(renderer)[0].parent!;
    while (!row.findAll(node => node.type === Text && node.props.children === 'All A').length) {
      row = row.parent!;
    }
    const children = row.findAll(node => node.type === Text || node.props.testID === 'collection-name-lock');
    expect(children[0].props.testID).toBe('collection-name-lock');
    expect(children.some(node => node.type === Text && node.props.children === 'All A')).toBe(true);
    const sharedBefore = badgeStyle(renderer, 'collection-badge-shared');

    await longPressRow(renderer, 'All A');

    expect(nameLocks(renderer)).toHaveLength(1);
    const sharedAfter = badgeStyle(renderer, 'collection-badge-shared');
    expect([sharedAfter.start, sharedAfter.bottom]).toEqual([sharedBefore.start, sharedBefore.bottom]);
    expect(sharedAfter.zIndex).toBeGreaterThan(StyleSheet.flatten(frames(renderer)[0].props.style).zIndex as number);
    // The top-start corner holds only the check: the same place whether or not the Collection is locked.
    const [lockedMark, plainMark] = marks(renderer).map(mark => StyleSheet.flatten(mark.props.style));
    expect([lockedMark.start, lockedMark.top]).toEqual([plainMark.start, plainMark.top]);
    // ...and that place is the same corner offset the shared badge uses on its own corner.
    expect(lockedMark.start).toBe(sharedAfter.start);
    expect(lockedMark.top).toBe(sharedAfter.bottom);

    await act(async () => renderer.root.findByProps({ testID: 'selection-exit' }).props.onPress());
    expect(nameLocks(renderer)).toHaveLength(1);
  });

  it.each(['grid', 'list'] as const)('%s: a locked Collection says "locked" in its spoken label, selecting or not', async mode => {
    setUpGetCollectionsMock();
    jest.mocked(getCollections).mockImplementation(async () => ({ items: [makeCollection({ id: 1, name: 'All A', isLocked: true, accessRole: 'owner' })], nextCursor: null }));
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange(mode));
    const labelled = () => renderer.root.findAll(node => typeof node.props.accessibilityLabel === 'string' && node.props.accessibilityLabel.includes(i18n.t('collections.lockedA11y')));
    expect(labelled().length).toBeGreaterThan(0);
    await longPressRow(renderer, 'All A');
    expect(labelled().length).toBeGreaterThan(0);
  });

  it('the whole card is one checkbox for assistive technology and reports whether it is chosen', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    await longPressRow(renderer, 'All A');
    const [chosen, plain] = overlays(renderer).map(node => node.props);
    expect(chosen.accessibilityRole).toBe('checkbox');
    expect(chosen.accessibilityState).toEqual({ checked: true, selected: true });
    expect(plain.accessibilityState).toEqual({ checked: false, selected: false });
  });

  it('a tap anywhere on the card (a full-card touch layer) chooses it', async () => {
    setUpGetCollectionsMock();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    await longPressRow(renderer, 'All A');
    expect(overlays(renderer)).toHaveLength(2);
    await act(async () => overlays(renderer)[1].props.onPress());
    expect(renderer.root.findByProps({ testID: 'selection-count' }).props.children).toBe(i18n.t('selection.selectedCount', { count: 2 }));
  });
});

describe('CollectionsScreen - the large grid (third view)', () => {
  beforeEach(() => {
    mockNavigate.mockClear();
    setUpGetCollectionsMock();
  });
  afterEach(() => jest.clearAllMocks());

  const largeCards = (renderer: ReactTestRenderer.ReactTestRenderer) =>
    renderer.root.findAll(node => typeof node.type === 'string' && /^collection-large-\d+$/.test(String(node.props.testID)));
  const hostById = (renderer: ReactTestRenderer.ReactTestRenderer, testID: string) =>
    renderer.root.findAll(node => node.props.testID === testID && typeof node.type === 'string');

  async function openLarge() {
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange('large'));
    return renderer;
  }

  it('the toggle offers list, grid and the large grid in that order; picking it lays two large cards per row on a phone', async () => {
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    const toggle = renderer.root.findByType(ViewModeToggle);
    expect(toggle.props.showLarge).toBe(true);
    const labels = toggle.findAll(node => node.props.accessibilityRole === 'button' && typeof node.props.onPress === 'function').map(node => node.props.accessibilityLabel);
    expect(labels).toEqual([i18n.t('common.viewList'), i18n.t('common.viewGrid'), i18n.t('common.viewLargeGrid')]);

    await act(async () => toggle.props.onChange('large'));

    expect(renderer.root.findByType(FlatList).props.numColumns).toBe(2);
    expect(largeCards(renderer)).toHaveLength(2);
  });

  it('switching to the large grid asks the server for nothing new - no per-Collection request', async () => {
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    const collectionsCalls = jest.mocked(getCollections).mock.calls.length;
    const api = jest.requireMock('../../collections/api/collectionsApi') as Record<string, jest.Mock>;
    const otherCalls = () => Object.entries(api).filter(([name, fn]) => name !== 'getCollections' && typeof fn?.mock === 'object').reduce((sum, [, fn]) => sum + fn.mock.calls.length, 0);
    const otherBefore = otherCalls();

    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange('large'));

    expect(jest.mocked(getCollections).mock.calls.length).toBe(collectionsCalls);
    expect(otherCalls()).toBe(otherBefore);
  });

  it('the profile is read at most once per visit: the long-press hint and the large cards share one request and its answer', async () => {
    jest.mocked(getMyProfile).mockClear();
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    // The hint (there are Collections to long-press) has made the screen's one read.
    expect(getMyProfile).toHaveBeenCalledTimes(1);

    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange('large'));
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange('grid'));
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange('large'));

    // Its answer is reused - the signed-in person is drawn, and no second request went out.
    expect(hostById(renderer, 'collection-large-person-ME000001').length).toBeGreaterThan(0);
    expect(getMyProfile).toHaveBeenCalledTimes(1);
  });

  it('a read still on its way is joined, not repeated: both users get the one answer when it arrives', async () => {
    let resolveProfile!: (profile: { jupleId: string; displayName: string; profileImageUrl: null; profileImageVersion: null }) => void;
    jest.mocked(getMyProfile).mockClear();
    jest.mocked(getMyProfile).mockImplementationOnce(() => new Promise(resolve => { resolveProfile = resolve as typeof resolveProfile; }) as ReturnType<typeof getMyProfile>);
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange('large'));
    expect(getMyProfile).toHaveBeenCalledTimes(1);
    expect(hostById(renderer, 'collection-large-person-ME000001')).toHaveLength(0);

    await act(async () => resolveProfile({ jupleId: 'ME000001', displayName: '나', profileImageUrl: null, profileImageVersion: null }));

    expect(hostById(renderer, 'collection-large-person-ME000001').length).toBeGreaterThan(0);
    expect(getMyProfile).toHaveBeenCalledTimes(1);
  });

  it('a new visit of the screen (e.g. after signing in as someone else) reads again and never shows the previous person', async () => {
    const first = await openLarge();
    expect(hostById(first, 'collection-large-person-ME000001').length).toBeGreaterThan(0);
    act(() => first.unmount());

    jest.mocked(getMyProfile).mockClear();
    jest.mocked(getMyProfile).mockResolvedValue({ jupleId: 'OTHER002', displayName: '다른 사람', profileImageUrl: null, profileImageVersion: null });
    try {
      const second = await openLarge();
      expect(getMyProfile).toHaveBeenCalledTimes(1);
      expect(hostById(second, 'collection-large-person-ME000001')).toHaveLength(0);
      expect(hostById(second, 'collection-large-person-OTHER002').length).toBeGreaterThan(0);
    } finally {
      jest.mocked(getMyProfile).mockResolvedValue({ jupleId: 'ME000001', displayName: '나', profileImageUrl: null, profileImageVersion: null });
    }
  });

  it('a shared card shows no shared mark - the people the list already reported, then +N; a personal card keeps an empty row of the same height', async () => {
    const renderer = await openLarge();

    const sharedRow = hostById(renderer, 'collection-large-people-2')[0];
    const order = sharedRow.findAll(node => typeof node.type === 'string' && /^collection-large-(shared|person-.+|more)$/.test(String(node.props.testID)))
      .map(node => node.props.testID);
    // A Contributor: the others (Owner first), then the signed-in person last - the Web's order.
    expect(order).toEqual(['collection-large-person-K7MP4Q8N', 'collection-large-person-CNTRB234', 'collection-large-person-ME000001', 'collection-large-more']);
    // 4 others + me = 5 people, three drawn -> +2.
    expect(sharedRow.findAll(node => node.type === Text && node.props.testID === 'collection-large-more')[0].props.children).toEqual(['+', 2]);
    expect(sharedRow.findAll(node => node.props.testID === 'collection-large-owner-crown').length).toBeGreaterThan(0);

    const personalRow = hostById(renderer, 'collection-large-people-1')[0];
    expect(personalRow.findAll(node => typeof node.type === 'string' && node.props.testID !== 'collection-large-people-1')).toHaveLength(0);
    expect(StyleSheet.flatten(personalRow.props.style).height).toBe(StyleSheet.flatten(sharedRow.props.style).height);
    // Decorative: the card's own label speaks for it.
    expect(sharedRow.props.importantForAccessibility).toBe('no-hide-descendants');
  });

  it('the Owner of a shared Collection leads the row (with the crown), and nobody is drawn twice', async () => {
    const owned = makeCollection({
      id: 7, name: 'Mine shared', accessRole: 'owner', hasCollaborators: true,
      participantPreview: [{ jupleId: 'CNTRB234', displayName: null, role: 'contributor' }, { jupleId: 'ME000001', displayName: '나', role: 'owner' }],
      otherParticipantCount: 1,
    });
    const ownedClean = makeCollection({ id: 8, name: 'Mine shared 2', accessRole: 'owner', hasCollaborators: true, participantPreview: [{ jupleId: 'CNTRB234', displayName: null, role: 'contributor' }], otherParticipantCount: 1 });
    jest.mocked(getCollections).mockImplementation(async () => ({ items: [owned, ownedClean], nextCursor: null }));
    const renderer = await openLarge();
    const people = (id: number) => hostById(renderer, `collection-large-people-${id}`)[0]
      .findAll(node => typeof node.type === 'string' && /^collection-large-(shared|person-.+|more)$/.test(String(node.props.testID))).map(node => node.props.testID);

    expect(people(8)).toEqual(['collection-large-person-ME000001', 'collection-large-person-CNTRB234']);
    expect(hostById(renderer, 'collection-large-person-ME000001')[1].findAll(node => node.props.testID === 'collection-large-owner-crown').length).toBeGreaterThan(0);
    // A preview that already holds the signed-in person is not given a second circle for them.
    expect(people(7).filter(id => id === 'collection-large-person-ME000001')).toHaveLength(1);
  });

  it('without the profile (its read failed) only the others are drawn - nothing else changes, and the failure is not retried in a loop', async () => {
    jest.mocked(getMyProfile).mockClear();
    jest.mocked(getMyProfile).mockRejectedValue(new Error('offline'));
    try {
      const renderer = await openLarge();
      const ids = hostById(renderer, 'collection-large-people-2')[0].findAll(node => typeof node.type === 'string' && /^collection-large-person-/.test(String(node.props.testID))).map(node => node.props.testID);
      expect(ids).toEqual(['collection-large-person-K7MP4Q8N', 'collection-large-person-CNTRB234']);
      // The cards, their names and opening them are unaffected.
      expect(largeCards(renderer)).toHaveLength(2);
      const card = hostById(renderer, 'collection-large-1')[0];
      await act(async () => card.findAll(node => node.props.accessibilityRole === 'button' && typeof node.props.onLongPress === 'function')[0].props.onPress());
      expect(mockNavigate).toHaveBeenCalledWith('CollectionDetails', expect.objectContaining({ collectionId: 1 }));
      expect(getMyProfile).toHaveBeenCalledTimes(1);
    } finally {
      jest.mocked(getMyProfile).mockResolvedValue({ jupleId: 'ME000001', displayName: '나', profileImageUrl: null, profileImageVersion: null });
    }
  });

  it('the list and small grid add no profile read of their own', async () => {
    const renderer = await renderScreen();
    await selectFilter(renderer, 'all');
    const profileBefore = jest.mocked(getMyProfile).mock.calls.length;
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange('list'));
    await act(async () => renderer.root.findByType(ViewModeToggle).props.onChange('grid'));
    expect(jest.mocked(getMyProfile).mock.calls.length).toBe(profileBefore);
  });

  it('the people row starts where the picture and the name start: no indent, no centering', async () => {
    const renderer = await openLarge();
    const row = StyleSheet.flatten(hostById(renderer, 'collection-large-people-2')[0].props.style);
    expect(row.justifyContent ?? 'flex-start').toBe('flex-start');
    expect(row.paddingStart ?? row.paddingLeft ?? row.paddingHorizontal ?? 0).toBe(0);
    // Only the 1dp card-coloured ring of the first circle is pulled outside the start edge, so the visible face meets the edge.
    expect(row.marginStart).toBe(-1);
    // No shared mark in front: the first person is the row's first circle and is not pulled back by an overlap.
    expect(hostById(renderer, 'collection-large-shared')).toHaveLength(0);
    const first = hostById(renderer, 'collection-large-person-K7MP4Q8N')[0];
    expect(StyleSheet.flatten(first.props.style).marginStart ?? 0).toBe(0);
  });

  it('each large card has the 보관함 2-column link card\'s frame, inner padding and gaps - no shadow', async () => {
    const renderer = await openLarge();
    const linkFrame = StyleSheet.flatten(savedLinkGridLayout.swipeContainer)!;
    const linkCell = StyleSheet.flatten(savedLinkGridLayout.cell)!;
    for (const [column, id] of [[0, 1], [1, 2]] as const) {
      const cell = StyleSheet.flatten(hostById(renderer, `collection-large-${id}`)[0].props.style);
      expect(cell.marginBottom).toBe(linkCell.marginBottom);
      expect({ paddingStart: cell.paddingStart, paddingEnd: cell.paddingEnd }).toEqual(edgeAlignedCellPadding(column, 2));
      const card = StyleSheet.flatten(hostById(renderer, `collection-large-card-${id}`)[0].props.style);
      expect(card).toMatchObject({
        backgroundColor: linkFrame.backgroundColor,
        borderColor: linkFrame.borderColor,
        borderRadius: linkFrame.borderRadius,
        borderWidth: linkFrame.borderWidth,
        paddingHorizontal: GRID_CARD_PADDING_H,
      });
      expect(card.shadowOpacity ?? 0).toBe(0);
      expect(card.elevation ?? 0).toBe(0);
    }
  });

  it('the people row is small - 16dp faces overlapping by 6dp in a 20dp row, a crown and +N to scale - while other screens keep 28dp', async () => {
    const renderer = await openLarge();
    const row = hostById(renderer, 'collection-large-people-2')[0];
    expect(StyleSheet.flatten(row.props.style).height).toBe(20);
    expect(row.findAllByType(UserAvatar).map(avatar => avatar.props.size)).toEqual([16, 16, 16]);
    const second = hostById(renderer, 'collection-large-person-CNTRB234')[0];
    expect(StyleSheet.flatten(second.props.style).marginStart).toBe(-6);
    expect(row.findAllByType(OwnerCrown).map(crown => crown.props.glyphSize)).toEqual([8]);
    const more = row.findAll(node => node.type === Text && node.props.testID === 'collection-large-more')[0];
    expect(StyleSheet.flatten(more.props.style).fontSize).toBe(7);
    // The shared stack used by the list and other screens is untouched.
    expect(PARTICIPANT_STACK_GEOMETRY.avatarSize).toBe(28);
    expect(PARTICIPANT_STACK_GEOMETRY.overlap).toBe(10);
  });

  it('the name is one ellipsized line, and no link count, date or description is added', async () => {
    const renderer = await openLarge();
    const card = hostById(renderer, 'collection-large-1')[0];
    const name = card.findAll(node => node.type === Text && node.props.children === 'All A')[0];
    expect(name.props.numberOfLines).toBe(1);
    const words = card.findAll(node => node.type === Text).map(node => String(node.props.children));
    expect(words).toEqual(['All A']);
  });

  it('tapping the star favorites without opening the Collection; tapping the card opens it', async () => {
    jest.mocked(setCollectionFavorite).mockResolvedValue({ ...sharedCollection, isFavorite: true });
    const renderer = await openLarge();

    await act(async () => {
      await renderer.root.findAll(node => node.props.testID === 'collection-large-star-2' && typeof node.props.onPress === 'function')[0].props.onPress();
    });
    expect(setCollectionFavorite).toHaveBeenCalledWith(expect.anything(), 2, true);
    expect(mockNavigate).not.toHaveBeenCalled();

    const card = hostById(renderer, 'collection-large-1')[0];
    await act(async () => card.findAll(node => node.props.accessibilityRole === 'button' && typeof node.props.onLongPress === 'function')[0].props.onPress());
    expect(mockNavigate).toHaveBeenCalledWith('CollectionDetails', expect.objectContaining({ collectionId: 1 }));
  });

  it('search results are drawn as large cards too', async () => {
    jest.useFakeTimers();
    try {
      const renderer = await openLarge();
      jest.mocked(getCollections).mockResolvedValue({ items: [sharedCollection], nextCursor: null });
      await act(async () => {
        renderer.root.findAllByType(ThemedTextInput).filter(input => input.props.testID === 'collections-search')[0].props.onChangeText('All B');
      });
      await act(async () => {
        jest.advanceTimersByTime(300);
      });
      expect((jest.mocked(getCollections).mock.calls.at(-1)?.[1] as GetCollectionsOptions).search).toBe('All B');
      expect(largeCards(renderer).map(node => node.props.testID)).toEqual(['collection-large-2']);
      act(() => renderer.unmount());
    } finally {
      jest.useRealTimers();
    }
  });

  it.each(['favorites', 'owned', 'shared'] as const)('%s: the large grid stays on when the filter changes', async filter => {
    const renderer = await openLarge();
    await selectFilter(renderer, filter);
    expect(renderer.root.findByType(ViewModeToggle).props.value).toBe('large');
    expect(largeCards(renderer).length).toBeGreaterThan(0);
  });
});
