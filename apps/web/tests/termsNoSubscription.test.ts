import assert from 'node:assert/strict';
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { describe, it } from 'node:test';

const root = new URL('../', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');
const read = (path: string) => readFileSync(join(root, path), 'utf8');

function sources(dir: string, found: string[] = []): string[] {
  for (const name of readdirSync(dir)) {
    const full = join(dir, name);
    if (name === 'node_modules' || name === '.next') continue;
    if (statSync(full).isDirectory()) sources(full, found);
    else if (/\.tsx?$/.test(name)) found.push(full);
  }
  return found;
}

describe('약관 동의 screen ends at the terms checkboxes and 다음', () => {
  const terms = read('app/(app)/TermsAgreement.tsx').replace(/\/\*[\s\S]*?\*\//g, '');

  it('renders no subscription-management area and makes no subscription or restore request', () => {
    assert.doesNotMatch(terms, /SubscriptionRights|subscription|구독|restore|billing|play\.google\.com|apps\.apple\.com/i);
    // the only API paths it touches are the terms ones
    const paths = [...terms.matchAll(/path: [`'"]([^`'"?$]+)/g)].map(match => match[1]);
    assert.ok(paths.length > 0);
    for (const path of paths) assert.match(path, /^\/api\/v1\/(terms|users\/me\/terms)/);
  });

  it('the old-auth and new-auth flows reach the same single agreement component', () => {
    const importers = sources(join(root, 'app')).filter(file => /from '\.\/TermsAgreement'/.test(readFileSync(file, 'utf8')));
    assert.deepEqual(importers.map(file => file.slice(root.length).replaceAll('\\', '/')), ['app/(app)/AppRoot.tsx']);
  });

  it('the management component is not rendered anywhere in the Web app (only the status page of 내 페이지 shows subscription state)', () => {
    const users = sources(join(root, 'app')).filter(file => !file.endsWith('SubscriptionRights.tsx') && /<SubscriptionRights\b/.test(readFileSync(file, 'utf8')));
    assert.deepEqual(users, []);
  });

  it('the real membership page and the settings subscription section still exist', () => {
    assert.match(read('app/(app)/me/subscription/page.tsx'), /SubscriptionSection/);
    assert.match(read('app/(app)/me/MyPageSections.tsx'), /export function SubscriptionSection/);
  });

  it('the mobile agreement screens carry no subscription or restore-purchase code either', () => {
    const mobile = join(root, '..', 'mobile', 'src', 'safety');
    for (const name of ['TermsAgreement.tsx', 'TermsAgreementScreen.tsx', 'TermsReconsentOverlay.tsx']) {
      assert.doesNotMatch(readFileSync(join(mobile, name), 'utf8'), /subscription|restorePurchase|billing/i, name);
    }
  });
});
