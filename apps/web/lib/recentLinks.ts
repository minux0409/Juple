import type { AppApi } from './appApi.ts';
import { displayTitleOf, isSafeHttpUrl, itemHref, sharedItemHref, siteIdOf, siteOf, type LinkView } from './savedLinks.ts';

/**
 * Home's 최근 조회한 링크 - the links the person OPENED (their original page, via 링크 열기 / the open button), newest first, from the
 * server (GET /api/v1/recently-opened-links; one row per link, only the signed-in person's own links). Saving a link is not opening it:
 * a freshly saved link is never listed here. A link behind a Collection's lock or share password is left out by the server, and a link in
 * the trash too.
 */
export const RECENT_LINKS_PATH = '/api/v1/recently-opened-links';
export const RECENT_LINKS_LIMIT = 10;

export interface RecentlyOpenedEntry {
  readonly itemId: number;
  readonly url: string;
  readonly title: string | null;
  readonly lastOpenedAtUtc: string;
  readonly previewImageUrl?: string | null;
  /** False for a link someone else added to a Collection the person belongs to: it opens in that Collection's read-only view. */
  readonly isMine?: boolean;
  readonly collectionId?: number | null;
}

export const recentLinksPath = (): string => `${RECENT_LINKS_PATH}?limit=${RECENT_LINKS_LIMIT}`;

/** The card the existing link list draws; opening it is the link's own details page. */
export function recentLinkView(entry: RecentlyOpenedEntry): LinkView {
  return {
    id: entry.itemId,
    locked: false,
    title: displayTitleOf(entry.title, entry.url),
    memo: null,
    site: siteOf(entry.url),
    siteId: siteIdOf(entry.url),
    thumbnailUrl: isSafeHttpUrl(entry.previewImageUrl) ? entry.previewImageUrl : null,
    timestampUtc: entry.lastOpenedAtUtc,
    // Someone else's link opens where the person can read it (the Collection the server named); their own opens its details.
    href: entry.isMine === false && typeof entry.collectionId === 'number' ? sharedItemHref(entry.collectionId, entry.itemId) : itemHref(entry.itemId),
    externalUrl: isSafeHttpUrl(entry.url) ? entry.url : null,
  };
}

/** The server's answer, checked: anything malformed is dropped rather than drawn. */
export function parseRecentLinks(raw: unknown): readonly RecentlyOpenedEntry[] | null {
  if (typeof raw !== 'object' || raw === null || !Array.isArray((raw as { items?: unknown }).items)) {
    return null;
  }
  return (raw as { items: unknown[] }).items.flatMap(entry => {
    if (typeof entry !== 'object' || entry === null) {
      return [];
    }
    const row = entry as Record<string, unknown>;
    if (typeof row.itemId !== 'number' || typeof row.url !== 'string' || typeof row.lastOpenedAtUtc !== 'string') {
      return [];
    }
    return [{
      itemId: row.itemId,
      url: row.url,
      title: typeof row.title === 'string' ? row.title : null,
      lastOpenedAtUtc: row.lastOpenedAtUtc,
      previewImageUrl: typeof row.previewImageUrl === 'string' ? row.previewImageUrl : null,
      isMine: row.isMine === false ? false : true,
      collectionId: typeof row.collectionId === 'number' ? row.collectionId : null,
    }];
  });
}

/** Fired on `window` after a link open was noted, so an already-open Home re-reads 최근 조회한 링크 (no polling). */
export const LINK_OPENED_EVENT = 'juple:link-opened';

/**
 * Notes that the person opened this saved link's original page (POST /api/v1/items/{id}/open) - their OWN link or one in a Collection they
 * belong to; the server decides whether they may currently see it (membership, lock / share password, block) and records it for them alone.
 * Best effort and silent: a failure never gets in the way of opening the page (the browser has already been sent there), and a link the server
 * does not allow is simply not recorded.
 */
export function recordLinkOpened(api: AppApi, itemId: number): Promise<void> {
  return api<void>({ method: 'POST', path: `/api/v1/items/${itemId}/open` }).then(
    () => {
      if (typeof window !== 'undefined') {
        window.dispatchEvent(new Event(LINK_OPENED_EVENT));
      }
    },
    () => undefined,
  );
}

/**
 * The click handlers of a link that opens a saved link's ORIGINAL page in a new tab. They only OBSERVE - nothing is prevented or delayed,
 * so a plain click, Ctrl/Cmd+click, Shift+click, Enter on the focused link and the middle button all keep the browser's own behaviour; the
 * note is sent alongside. The right button (a context menu, not an open) is not a visit.
 */
export function openedLinkHandlers(note: () => void): {
  readonly onClick: () => void;
  readonly onAuxClick: (event: { readonly button: number }) => void;
} {
  return {
    onClick: () => note(),
    onAuxClick: event => {
      if (event.button === 1) {
        note();
      }
    },
  };
}
