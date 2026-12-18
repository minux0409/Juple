/**
 * The Owner's read-only view of the links one member saved (사용자 > 저장 링크). Pure helpers and the API contract; the screens and the
 * Juple API (AdminUserLinksController) are the only users. The API masks addresses; nothing here ever builds a link a browser would
 * open on its own, and no page asks the web for a preview image.
 */
export type LinkStatusFilter = 'all' | 'active' | 'trash';
export type LinkSearchField = 'all' | 'title' | 'url' | 'site';
export type LinkSort = 'savedDesc' | 'savedAsc';

export const LINK_PAGE_SIZES = [20, 50, 100] as const;
export type LinkPageSize = (typeof LINK_PAGE_SIZES)[number];

export const MAX_LINK_SEARCH_LENGTH = 100;

export interface LinkCollection {
  readonly collectionId: number | null;
  readonly name: string | null;
  readonly ownedByMember: boolean;
}

export interface UserLink {
  readonly id: number;
  readonly title: string | null;
  readonly url: string;
  readonly urlMasked: boolean;
  readonly domain: string;
  readonly savedAtUtc: string;
  /** Always null today: Juple does not record when a link was edited, and the Admin never invents a time. */
  readonly updatedAtUtc: string | null;
  readonly inTrash: boolean;
  readonly trashedAtUtc: string | null;
  readonly collections: readonly LinkCollection[];
  readonly thumbnailUrl: string | null;
  readonly hasExternalPreview: boolean;
  readonly memo: string | null;
}

export interface UserLinkCounts {
  readonly total: number;
  readonly active: number;
  readonly trash: number;
}

export interface UserLinksPage {
  readonly userId: number;
  readonly jupleId: string;
  readonly displayName: string | null;
  readonly counts: UserLinkCounts;
  readonly total: number;
  readonly page: number;
  readonly pageSize: number;
  readonly items: readonly UserLink[];
}

export interface UserLinksQuery {
  readonly search: string;
  readonly searchField: LinkSearchField;
  readonly status: LinkStatusFilter;
  readonly sort: LinkSort;
  readonly page: number;
  readonly pageSize: LinkPageSize;
}

export const DEFAULT_LINKS_QUERY: UserLinksQuery = {
  search: '',
  searchField: 'all',
  status: 'all',
  sort: 'savedDesc',
  page: 1,
  pageSize: 20,
};

const base = (userId: number) => `/api/v1/admin/users/${encodeURIComponent(String(userId))}/links`;

export function userLinksPath(userId: number, query: UserLinksQuery): string {
  const params = new URLSearchParams({ status: query.status, sort: query.sort, page: String(query.page), pageSize: String(query.pageSize) });
  const search = query.search.trim().slice(0, MAX_LINK_SEARCH_LENGTH);
  if (search) {
    params.set('search', search);
    params.set('searchField', query.searchField);
  }
  return `${base(userId)}?${params}`;
}

export function userLinkPath(userId: number, linkId: number, reveal = false): string {
  return `${base(userId)}/${encodeURIComponent(String(linkId))}${reveal ? '?reveal=true' : ''}`;
}

/** The screens route: the member's own saved-link list. */
export function userLinksRoute(userId: number): string {
  return `/users/${encodeURIComponent(String(userId))}/links`;
}

export function linkPageCount(total: number, pageSize: number): number {
  return Math.max(1, Math.ceil(total / Math.max(1, pageSize)));
}

export function linkStateLabel(link: Pick<UserLink, 'inTrash'>): string {
  return link.inTrash ? '휴지통' : '정상 보관';
}

/** What a collection chip says: the member's own Collection by name, another person's only as "다른 회원의 컬렉션". */
export function collectionLabel(collection: LinkCollection): string {
  return collection.ownedByMember && collection.name ? collection.name : '다른 회원의 컬렉션';
}

/** The 수정 일시 cell: a real time when the API ever sends one, otherwise the plain fact that none is recorded. */
export function updatedAtLabel(link: Pick<UserLink, 'updatedAtUtc'>, format: (value: string) => string): string {
  return link.updatedAtUtc ? format(link.updatedAtUtc) : '기록 없음';
}

export function linkTitle(link: Pick<UserLink, 'title' | 'domain'>): string {
  return link.title?.trim() || '(제목 없음)';
}
