import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { describe, it } from 'node:test';
import { publicAssetPathGroup } from '../lib/securityHeaders.ts';
import { routePublicOnly } from '../lib/publicOnly.ts';
import { buildHomeMetadata, homeAcceptLanguage } from '../lib/siteMetadata.ts';

describe('search presence', () => {
  it('icons, brand images, manifest, robots and sitemap are not marked noindex', () => {
    const rule = new RegExp(`^(?!(?:${publicAssetPathGroup})(?:/|$)).+`);
    for (const path of ['favicon.ico', 'icon.png', 'apple-icon.png', 'manifest.webmanifest', 'robots.txt', 'sitemap.xml', 'brand/juple-app-icon-256.png']) {
      assert.equal(rule.test(path), false, path);
    }
    for (const path of ['c/AbC', 'collections', 'me']) assert.equal(rule.test(path), true, path);
  });

  it('serves the icon files, also in public-only mode', () => {
    const ico = readFileSync(new URL('../app/favicon.ico', import.meta.url));
    assert.deepEqual([...ico.subarray(0, 4)], [0, 0, 1, 0]);
    assert.deepEqual(routePublicOnly('/manifest.webmanifest'), { kind: 'serve' });
  });

  it('a request that names no language gets the Korean home; a named language is kept', () => {
    assert.equal(homeAcceptLanguage(null), 'ko');
    assert.equal(homeAcceptLanguage('en-US'), 'en-US');
    assert.match(String(buildHomeMetadata('ko').title), /링크 저장·관리·공유/);
    assert.match(String(buildHomeMetadata('en').title), /Save, Organize and Share Links/);
  });
});
