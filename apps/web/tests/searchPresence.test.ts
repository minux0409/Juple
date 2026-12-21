import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { describe, it } from 'node:test';
import { publicAssetPathGroup } from '../lib/securityHeaders.ts';
import { routePublicOnly } from '../lib/publicOnly.ts';
import { buildHomeMetadata } from '../lib/siteMetadata.ts';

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

  it('has a fixed address per language, each with its own canonical and the same hreflang set', () => {
    for (const [locale, path, title] of [['ko', '/ko', /링크 저장·관리·공유/], ['en', '/en', /Save, Organize and Share Links/]] as const) {
      const meta = buildHomeMetadata(locale, path);
      assert.equal(meta.alternates?.canonical, `https://juple.co.kr${path}`);
      assert.deepEqual(meta.alternates?.languages, { ko: 'https://juple.co.kr/ko', en: 'https://juple.co.kr/en', 'x-default': 'https://juple.co.kr/' });
      assert.match(String(meta.title), title);
      assert.deepEqual(routePublicOnly(path), { kind: 'serve' });
    }
    assert.equal(buildHomeMetadata('en').alternates?.canonical, 'https://juple.co.kr/');
  });
});
