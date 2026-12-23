import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { describe, it } from 'node:test';
import type { AppApi, AppApiRequest } from '../lib/appApi.ts';
import { FAVORITES_MAX_PAGES, loadAllFavorites, sortFavorites } from '../lib/homeFavorites.ts';
import { LINK_OPENED_EVENT, openedLinkHandlers, parseRecentLinks, recentLinksPath, recentLinkView, recordLinkOpened } from '../lib/recentLinks.ts';
import type { CollectionSummary } from '../lib/collectionsView.ts';

const source = (path: string) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const collection = (id: number, name: string): CollectionSummary => ({ id, name, icon: 'Folder', color: null, itemCount: 0, isFavorite: true });

function pagedApi(pages: readonly (readonly CollectionSummary[])[]) {
  const requests: AppApiRequest[] = [];
  const api = (async (request: AppApiRequest) => {
    requests.push(request);
    const cursor = new URL(`http://x${request.path}`).searchParams.get('cursor');
    const index = cursor === null ? 0 : Number(cursor);
    return { items: pages[index], nextCursor: index + 1 < pages.length ? String(index + 1) : null };
  }) as AppApi;
  return { api, requests };
}

describe('Home 즐겨찾기: every favorite, not the first few', () => {
  it('reads the favorites scope page after page until the server has no more, each once', async () => {
    const { api, requests } = pagedApi([[collection(1, 'a'), collection(2, 'b')], [collection(2, 'b'), collection(3, 'c')], [collection(4, 'd')]]);

    const all = await loadAllFavorites(api);

    assert.deepEqual(all.map(item => item.id), [1, 2, 3, 4]);
    assert.equal(requests.length, 3);
    for (const request of requests) {
      assert.match(request.path, /^\/api\/v1\/collections\?scope=favorites&limit=\d+/);
    }
  });

  it('a failing page fails the whole read (never a half list presented as complete); a runaway cursor stops at the guard', async () => {
    const failing = (async () => {
      throw new Error('boom');
    }) as AppApi;
    await assert.rejects(loadAllFavorites(failing));
    let next = 0;
    const endless = (async () => ({ items: [collection((next += 1), 'x')], nextCursor: 'again' })) as AppApi;
    assert.equal((await loadAllFavorites(endless)).length, FAVORITES_MAX_PAGES);
  });

  it('시간순 is the server order or its reverse; 이름순 is by name in the person\'s language, numbers as numbers', () => {
    const items = [collection(1, 'Zoo'), collection(2, 'apple'), collection(3, 'Item 10'), collection(4, 'Item 2')];
    assert.deepEqual(sortFavorites(items, 'newest', 'en').map(i => i.id), [1, 2, 3, 4]);
    assert.deepEqual(sortFavorites(items, 'oldest', 'en').map(i => i.id), [4, 3, 2, 1]);
    assert.deepEqual(sortFavorites(items, 'title', 'en').map(i => i.id), [2, 4, 3, 1]);
    assert.deepEqual(sortFavorites(items, 'titleDesc', 'en').map(i => i.id), [1, 3, 4, 2]);
    assert.deepEqual(sortFavorites([collection(1, '나'), collection(2, '가')], 'title', 'ko').map(i => i.id), [2, 1]);
  });

  it('the component scrolls inside itself, keeps the view per browser (no sort control, as on mobile), and shows the empty sentence', () => {
    const favorites = source('app/(app)/HomeFavorites.tsx');
    assert.match(favorites, /COLLECTION_VIEW_MODE_STORAGE_KEY/);
    assert.doesNotMatch(favorites, /SortChips|HOME_FAVORITES_SORT_STORAGE_KEY/);
    assert.match(favorites, /role="region" tabIndex=\{0\}/);
    assert.match(favorites, /dictionary\.emptyFavorites/);
    assert.match(favorites, /<CollectionCard collection=\{collection\} dictionary=\{dictionary\} layout=\{layout\} \/>/);
    const css = source('app/(app)/app.module.css');
    assert.match(css, /\.homeFavScroll \{[^}]*max-height: 468px;/);
    assert.match(css, /\.homeFavScroll,\s*\.homeFavScrollGrid \{[^}]*overflow-y: auto;/);
  });
});

describe('Home 최근 조회한 링크: only links the person opened', () => {
  it('reads the server list (newest first, ten) and draws the ordinary card for the link\'s own page', () => {
    assert.equal(recentLinksPath(), '/api/v1/recently-opened-links?limit=10');
    const entries = parseRecentLinks({
      items: [{ itemId: 7, url: 'https://shop.test/a', title: 'A', lastOpenedAtUtc: '2026-10-24T01:00:00Z', previewImageUrl: 'https://img.test/a.png' }, { bad: true }, 'x'],
      nextCursor: null,
    });
    assert.equal(entries?.length, 1, 'malformed rows are dropped');
    const view = recentLinkView(entries![0]);
    assert.equal(view.id, 7);
    assert.equal(view.href, '/items/7');
    assert.equal(view.externalUrl, 'https://shop.test/a');
    assert.equal(view.thumbnailUrl, 'https://img.test/a.png');
    assert.equal(view.locked, false);
    assert.equal(parseRecentLinks(null), null);
    assert.equal(parseRecentLinks({}), null);
  });

  it('an unsafe address is never offered as an external link or a picture', () => {
    const view = recentLinkView({ itemId: 1, url: 'javascript:alert(1)', title: null, lastOpenedAtUtc: '2026-10-24T01:00:00Z', previewImageUrl: 'javascript:x' });
    assert.equal(view.externalUrl, null);
    assert.equal(view.thumbnailUrl, null);
  });

  it('opening notes POST /items/{id}/open, silently, and never throws', async () => {
    const calls: AppApiRequest[] = [];
    const ok = (async (request: AppApiRequest) => void calls.push(request)) as AppApi;
    await recordLinkOpened(ok, 5);
    assert.deepEqual(calls.map(call => `${call.method} ${call.path}`), ['POST /api/v1/items/5/open']);
    const failing = (async () => {
      throw new Error('offline');
    }) as AppApi;
    await assert.doesNotReject(recordLinkOpened(failing, 5));
  });

  it('every place that opens a saved link\'s original page notes it, through the one hook - and nothing else does', () => {
    // The shared list (Home, 보관함, Collections, 최근 조회한 링크, search) and the details pages go through useLinkOpenRecorder.
    for (const file of [
      'app/(app)/SavedLinkList.tsx',
      'app/(app)/items/[itemId]/ItemDetailContent.tsx',
      'app/(app)/collections/CollectionSearchBox.tsx',
      'app/(app)/collections/[collectionId]/items/[itemId]/SharedItemContent.tsx',
      'app/(app)/collections/[collectionId]/items/[itemId]/SharedItemView.tsx',
    ]) {
      assert.match(source(file), /useLinkOpenRecorder\(\)/, file);
    }
    for (const file of ['app/(app)/SavedLinkList.tsx', 'app/(app)/items/[itemId]/ItemDetailContent.tsx', 'app/(app)/collections/CollectionSearchBox.tsx', 'app/(app)/collections/[collectionId]/items/[itemId]/SharedItemContent.tsx', 'app/(app)/ItemParts.tsx']) {
      assert.match(source(file), /openedLinkHandlers\(/, file);
    }
    // No screen keeps its own copy of the call.
    for (const file of ['app/(app)/HomeView.tsx', 'app/(app)/archive/ArchiveView.tsx', 'app/(app)/collections/[collectionId]/CollectionLinks.tsx']) {
      assert.doesNotMatch(source(file), /recordLinkOpened/, file);
    }
    // A request's proposed link is not a saved link of the person: opening it is never a visit.
    assert.doesNotMatch(source('app/(app)/collections/OpenOriginalLink.tsx'), /recordLinkOpened|useLinkOpenRecorder/);
  });

  it('the handlers only observe: click and the middle button note the open, the right button does not, nothing is prevented', () => {
    let noted = 0;
    const handlers = openedLinkHandlers(() => {
      noted += 1;
    });
    handlers.onClick();
    handlers.onAuxClick({ button: 1 });
    handlers.onAuxClick({ button: 2 });
    assert.equal(noted, 2);
    assert.equal(handlers.onClick.length, 0);
  });

  it('a noted open announces itself so an open Home re-reads its list; a failed note announces nothing', async () => {
    const events: string[] = [];
    const target = new EventTarget();
    (globalThis as { window?: unknown }).window = { dispatchEvent: (event: Event) => target.dispatchEvent(event) };
    target.addEventListener(LINK_OPENED_EVENT, () => events.push('opened'));
    try {
      await recordLinkOpened((async () => undefined) as AppApi, 7);
      await recordLinkOpened((async () => { throw new Error('403'); }) as AppApi, 8);
    } finally {
      delete (globalThis as { window?: unknown }).window;
    }
    assert.deepEqual(events, ['opened']);
  });

  it('someone else\'s link opens in the Collection the server named; the person\'s own opens its details', () => {
    const base = { itemId: 9, url: 'https://shop.example/a', title: 'A', lastOpenedAtUtc: '2026-12-23T00:00:00Z' };
    assert.equal(recentLinkView({ ...base, isMine: false, collectionId: 4 }).href, '/collections/4/items/9');
    assert.equal(recentLinkView({ ...base, isMine: true, collectionId: null }).href, '/items/9');
    // An older answer (no such fields) keeps today's behaviour.
    assert.equal(recentLinkView(base).href, '/items/9');
    const parsed = parseRecentLinks({ items: [{ ...base, isMine: false, collectionId: 4 }, base] });
    assert.deepEqual(parsed?.map(entry => [entry.isMine, entry.collectionId]), [[false, 4], [true, null]]);
  });

  it('clearing the history is confirmed first and removes only the history', () => {
    const recent = source('app/(app)/HomeRecentLinks.tsx');
    assert.match(recent, /method: 'DELETE', path: RECENT_LINKS_PATH/);
    assert.match(recent, /onConfirm=\{\(\) => void clear\(\)\}/);
    assert.match(recent, /dictionary\.homeRecentEmpty/);
  });
});
