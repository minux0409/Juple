import assert from 'node:assert/strict';
import { test } from 'node:test';
import { contentSecurityPolicy } from '../lib/securityHeaders.ts';
import {
  DEFAULT_LINKS_QUERY,
  LINK_PAGE_SIZES,
  collectionLabel,
  linkPageCount,
  linkStateLabel,
  linkTitle,
  updatedAtLabel,
  userLinkPath,
  userLinksPath,
  userLinksRoute,
} from '../lib/userLinks.ts';

test('the list path carries the filters, the paging and only a trimmed, bounded search', () => {
  assert.equal(userLinksPath(7, DEFAULT_LINKS_QUERY), '/api/v1/admin/users/7/links?status=all&sort=savedDesc&page=1&pageSize=20');
  const path = userLinksPath(7, { ...DEFAULT_LINKS_QUERY, search: `  ${'a'.repeat(150)} `, searchField: 'site', status: 'trash', sort: 'savedAsc', page: 3, pageSize: 100 });
  const url = new URL(path, 'https://x.test');
  assert.equal(url.searchParams.get('search'), 'a'.repeat(100));
  assert.equal(url.searchParams.get('searchField'), 'site');
  assert.equal(url.searchParams.get('status'), 'trash');
  assert.equal(url.searchParams.get('pageSize'), '100');
  assert.equal(new URL(userLinksPath(7, { ...DEFAULT_LINKS_QUERY, search: '   ' }), 'https://x.test').searchParams.has('search'), false);
});

test('a link is read through its member; the original address is a separate, explicit request', () => {
  assert.equal(userLinkPath(7, 9), '/api/v1/admin/users/7/links/9');
  assert.equal(userLinkPath(7, 9, true), '/api/v1/admin/users/7/links/9?reveal=true');
  assert.equal(userLinksRoute(7), '/users/7/links');
});

test('page sizes are the three the API accepts, and the page count never drops below one', () => {
  assert.deepEqual([...LINK_PAGE_SIZES], [20, 50, 100]);
  assert.equal(linkPageCount(0, 20), 1);
  assert.equal(linkPageCount(41, 20), 3);
});

test('labels say what is known: state, other members Collections, and a missing edit time', () => {
  assert.equal(linkStateLabel({ inTrash: true }), '휴지통');
  assert.equal(linkStateLabel({ inTrash: false }), '정상 보관');
  assert.equal(collectionLabel({ collectionId: 1, name: '레시피', ownedByMember: true }), '레시피');
  assert.equal(collectionLabel({ collectionId: null, name: null, ownedByMember: false }), '다른 회원의 컬렉션');
  assert.equal(updatedAtLabel({ updatedAtUtc: null }, value => value), '기록 없음');
  assert.equal(updatedAtLabel({ updatedAtUtc: '2026-01-01T00:00:00Z' }, () => 'shown'), 'shown');
  assert.equal(linkTitle({ title: '  ', domain: 'a.com' }), '(제목 없음)');
});

test('the page may show images from the Azure blob hosts of a member photo and nowhere else on the web', () => {
  const policy = contentSecurityPolicy(null, false);
  const imgSrc = policy.split('; ').find(part => part.startsWith('img-src'));
  assert.equal(imgSrc, "img-src 'self' data: https://*.blob.core.windows.net");
});
