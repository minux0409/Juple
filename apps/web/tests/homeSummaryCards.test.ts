import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { describe, it } from 'node:test';
import { collectionsTabHref, parseCollectionTab, COLLECTION_FILTERS } from '../lib/collectionsView.ts';

const source = (file: string): string => readFileSync(new URL(`../${file}`, import.meta.url), 'utf8');

describe('Home summary cards open the Collections page on their own tab', () => {
  it('each card\'s address is read back by the Collections page as exactly that tab', () => {
    for (const filter of COLLECTION_FILTERS) {
      const href = collectionsTabHref(filter);
      assert.ok(href.startsWith('/collections'), href);
      const tab = new URL(href, 'https://juple.example').searchParams.get('tab');
      assert.equal(parseCollectionTab(tab), filter, href);
    }
    assert.equal(collectionsTabHref('all'), '/collections?tab=all');
    assert.equal(collectionsTabHref('shared'), '/collections?tab=shared');
    // The page's default tab carries no parameter, so it opens on 즐겨찾기 whatever tab was open before.
    assert.equal(collectionsTabHref('favorites'), '/collections');
  });

  it('only 컬렉션 / 즐겨찾기 / 공유 컬렉션 are links - 오늘 저장한 링크 stays a plain card - and nothing else was added', () => {
    const home = source('app/(app)/HomeView.tsx');
    assert.match(home, /tab: 'all'/);
    assert.match(home, /tab: 'favorites'/);
    assert.match(home, /tab: 'shared'/);
    assert.doesNotMatch(home, /key: 'today'[^\n]*tab:/);
    assert.match(home, /card\.tab \? `\$\{styles\.summaryCard\} \$\{styles\.summaryCardLink\}`/);
  });

  it('only the linked cards get the pointer, with hover / pressed / keyboard-focus states from the app\'s tokens', () => {
    const css = source('app/(app)/app.module.css');
    assert.match(css, /\.summaryCardLink \{[^}]*cursor: pointer/);
    assert.match(css, /\.summaryCardLink:hover/);
    assert.match(css, /\.summaryCardLink:active/);
    assert.match(css, /\.summaryLinkCover \{[^}]*inset: 0/);
    assert.match(css, /summaryCardLink:has\(\.summaryLink:focus-visible\)/);
    assert.doesNotMatch(css.match(/\.summaryCard \{[^}]*\}/g)!.join('\n'), /cursor: pointer/);
  });
});
