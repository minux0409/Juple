'use client';
// Test-only (copied to app/recent-test-harness/ by tests/browser/recentlyOpened.browser.mjs and deleted afterwards).
// The REAL Home / 보관함 / Collections / a shared Collection inside the real app shell on a STATEFUL local stub API: the stub keeps the
// recently-opened history in sessionStorage exactly as the server would (one row per link, newest first, delete one / all), so a test can
// open links on one screen and read the history on another. Never PROD or Azure DEV.
import { useMemo, useSyncExternalStore } from 'react';
import { useSearchParams } from 'next/navigation';
import { SignedInAppContext } from '../(app)/AppRoot';
import { ToastProvider } from '../(app)/Toaster';
import { SafetyProvider } from '../(app)/SafetyProvider';
import { HomeView } from '../(app)/HomeView';
import { ArchiveView } from '../(app)/archive/ArchiveView';
import { CollectionsView } from '../(app)/collections/CollectionsView';
import { CollectionDetailsView } from '../(app)/collections/[collectionId]/CollectionDetailsView';
import { ItemDetailsView } from '../(app)/items/[itemId]/ItemDetailsView';
import { SharedItemView } from '../(app)/collections/[collectionId]/items/[itemId]/SharedItemView';
import { getAppDictionary } from '../../lib/appDictionary';
import { isAppLanguage, isRtlLanguage, type AppLanguage } from '../../lib/appI18n';
import { resolveAppDownload } from '../../lib/appDownload';
import { AppShell } from './AppShell';

const COLLECTIONS = [
  { id: 10, name: 'My links', icon: 'Folder', color: 'Blue', itemCount: 4, isFavorite: true, accessRole: 'owner' },
  { id: 15, name: 'Shared by Mina', icon: 'Music', color: 'Teal', itemCount: 4, isFavorite: false, accessRole: 'contributor', hasCollaborators: true },
  { id: 16, name: 'Friend Jun', icon: 'Heart', color: 'Rose', itemCount: 4, isFavorite: false, accessRole: 'viewer', hasCollaborators: true },
];
// 1-4 are the person's own links, 5-8 were added by Mina to the shared Collection (15).
const TITLES = [
  ['https://example.test/own-1', 'Own link one'], ['https://example.test/own-2', 'Own link two'],
  ['https://example.test/own-3', 'Own link three'], ['https://example.test/own-4', 'Own link four'],
  ['https://example.test/mina-5', 'Mina link five'], ['https://example.test/mina-6', 'Mina link six'],
  ['https://example.test/mina-7', 'Mina link seven'], ['https://example.test/mina-8', 'Mina link eight'],
] as const;
const entry = (index: number) => ({ id: index + 1, url: TITLES[index][0], title: TITLES[index][1], memo: null, savedAtUtc: new Date(Date.now() - index * 3_600_000).toISOString(), representativeImage: null, previewImageUrl: null, coverImage: null });
const mine = (id: number) => id <= 4;

function read(key: string): any[] { return JSON.parse(sessionStorage.getItem(key) ?? '[]'); }
function write(key: string, value: unknown) { sessionStorage.setItem(key, JSON.stringify(value)); }
function record(key: string, value: string) { const list = read(key); list.push(value); write(key, list); }

function createApi() {
  return async (request: { path: string; method?: string; body?: unknown }) => {
    const method = request.method ?? 'GET';
    const path = request.path;
    const clean = path.split('?')[0];
    record('calls', `${method} ${path}`);
    await new Promise(resolve => setTimeout(resolve, 30));
    const flags = new URLSearchParams(window.location.search);
    const single = /^\/api\/v1\/recently-opened-links\/(\d+)$/.exec(clean);
    if (single && method === 'DELETE') {
      if (flags.get('removeFails') === '1') throw new Error('offline');
      write('recent', read('recent').filter(row => row.id !== Number(single[1])));
      record('deletes', single[1]);
      return undefined;
    }
    if (clean === '/api/v1/recently-opened-links') {
      if (method === 'DELETE') { write('recent', []); record('deletes', 'all'); return undefined; }
      const limit = Number(new URLSearchParams(path.split('?')[1] ?? '').get('limit') ?? 10);
      const rows = read('recent').sort((a, b) => b.at.localeCompare(a.at)).slice(0, limit);
      return { items: rows.map(row => ({ itemId: row.id, url: TITLES[row.id - 1][0], title: TITLES[row.id - 1][1], lastOpenedAtUtc: row.at, previewImageUrl: null, isMine: mine(row.id), collectionId: mine(row.id) ? null : 15 })), nextCursor: null };
    }
    const open = /^\/api\/v1\/items\/(\d+)\/open$/.exec(clean);
    if (open && method === 'POST') {
      if (flags.get('openFails') === '1') throw new Error('offline');
      const id = Number(open[1]);
      const rows = read('recent').filter(row => row.id !== id);
      rows.push({ id, at: new Date().toISOString() });
      write('recent', rows);
      record('opens', String(id));
      return undefined;
    }
    // The details screens (own link, and another member's link read IN a Collection). The memo edit is kept so a test can see it saved.
    const own = /^\/api\/v1\/items\/(\d+)$/.exec(clean);
    if (own) {
      const id = Number(own[1]);
      if (method === 'PUT') { write('memo', [{ id, body: request.body }]); record('puts', String(id)); return undefined; }
      if (!mine(id)) { const error: any = new Error('not found'); error.status = 404; throw error; }
      return { id, url: TITLES[id - 1][0], title: TITLES[id - 1][1], memo: 'A memo of mine', savedAtUtc: entry(id - 1).savedAtUtc, previewImageUrl: null, coverImage: null };
    }
    if (/^\/api\/v1\/items\/\d+\/images$/.test(clean)) return { images: [] };
    const shared = /^\/api\/v1\/collections\/(\d+)\/items\/(\d+)$/.exec(clean);
    if (shared && method === 'GET') {
      const id = Number(shared[2]);
      return { itemId: id, url: TITLES[id - 1][0], title: TITLES[id - 1][1], previewImageUrl: null, addedAtUtc: entry(id - 1).savedAtUtc, isMine: mine(id), addedBy: { kind: 'member', jupleId: 'MINA', displayName: 'Mina' }, reactions: [], myReaction: null };
    }
    if (clean === '/api/v1/home/summary') return { collectionCount: 3, favoriteCollectionCount: 1, sharedCollectionCount: 2, favoriteCollections: [] };
    if (clean === '/api/v1/items/history/count') return { count: 4 };
    if (clean === '/api/v1/items/history/sections') return { sections: [{ key: 'today', kind: 'today', year: null, month: null, fromUtc: new Date(Date.now() - 86_400_000).toISOString(), toUtc: null, count: 4 }] };
    if (clean === '/api/v1/items/history') return { items: [0, 1, 2, 3].map(entry), nextCursor: null };
    if (clean === '/api/v1/collections/search-suggestions') return { collections: [], links: [
      { itemId: 5, collectionId: 15, collectionName: 'Shared by Mina', title: 'Mina link five', hostname: 'example.test', isMine: false, url: TITLES[4][0] },
      { itemId: 1, collectionId: 10, collectionName: 'My links', title: 'Own link one', hostname: 'example.test', isMine: true, url: TITLES[0][0] }] };
    if (clean === '/api/v1/collections') {
      const scope = new URLSearchParams(path.split('?')[1] ?? '').get('scope');
      const list = scope === 'favorites' ? COLLECTIONS.filter(c => c.isFavorite) : scope === 'shared' ? COLLECTIONS.filter(c => c.accessRole !== 'owner' || c.hasCollaborators) : COLLECTIONS;
      return { items: list, nextCursor: null };
    }
    if (/^\/api\/v1\/collections\/\d+$/.test(clean)) return COLLECTIONS.find(c => `/api/v1/collections/${c.id}` === clean) ?? COLLECTIONS[0];
    if (/^\/api\/v1\/collections\/\d+\/items\/sections$/.test(clean)) return { sections: [{ key: 'today', kind: 'today', year: null, month: null, fromUtc: new Date(Date.now() - 86_400_000).toISOString(), toUtc: null, count: 4 }] };
    const items = /^\/api\/v1\/collections\/(\d+)\/items$/.exec(clean);
    if (items) {
      const ids = items[1] === '10' ? [0, 1, 2, 3] : [4, 5, 6, 7];
      return { items: ids.map(i => ({ itemId: i + 1, url: TITLES[i][0], title: TITLES[i][1], memo: null, previewImageUrl: null, coverImage: null, addedAtUtc: entry(i).savedAtUtc, isMine: mine(i + 1), addedBy: mine(i + 1) ? { kind: 'me', jupleId: 'ME', displayName: 'Me' } : { kind: 'member', jupleId: 'MINA', displayName: 'Mina' } })), nextCursor: null };
    }
    if (/^\/api\/v1\/collections\/\d+\/participants$/.test(clean)) return { participants: [], pending: [] };
    if (clean.includes('unread')) return { unreadCount: 0 };
    return { items: [], nextCursor: null };
  };
}

export default function Page() {
  const query = useSearchParams();
  const language: AppLanguage = isAppLanguage(query.get('lang')) ? (query.get('lang') as AppLanguage) : 'ko';
  const scene = query.get('scene') ?? 'home';
  const dictionary = getAppDictionary(language);
  const value = useMemo(() => ({
    api: createApi(), dictionary, locale: language, languagePreference: 'system', setLanguagePreference() {}, account: { homeAccountId: 'fixture' }, profile: null,
    updateProfile() {}, entitlement: null, storeSubscription: null, dataRetention: null, dataExportEnabled: false, reauthentication: null,
    clearReauthentication() {}, reauthenticate() {}, onSessionLost() {}, signOut() {}, publicWebHost: null, apiBaseUrl: '', appDownload: resolveAppDownload({}),
  }), [dictionary, language]);
  const mounted = useSyncExternalStore(() => () => undefined, () => true, () => false);
  if (!mounted) return null;
  let content: React.ReactNode = null;
  if (scene === 'home') content = <HomeView />;
  else if (scene === 'archive') content = <ArchiveView />;
  else if (scene === 'collections') content = <CollectionsView />;
  else if (scene === 'details') content = <ItemDetailsView fromCollectionId={query.get('collectionId') ? Number(query.get('collectionId')) : null} itemIdParam={query.get('item') ?? '1'} lockedBy={null} />;
  else if (scene === 'shareddetails') content = <SharedItemView collectionIdParam={query.get('cid') ?? '15'} itemIdParam={query.get('item') ?? '5'} />;
  else if (scene === 'collection') content = <CollectionDetailsView collectionIdParam={query.get('cid') ?? '10'} />;
  return (
    <div dir={isRtlLanguage(language) ? 'rtl' : 'ltr'} lang={language}>
      <SignedInAppContext.Provider value={value as never}>
        <ToastProvider><SafetyProvider><AppShell>{content}</AppShell></SafetyProvider></ToastProvider>
      </SignedInAppContext.Provider>
    </div>
  );
}
