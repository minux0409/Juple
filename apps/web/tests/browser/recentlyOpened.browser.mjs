// Local browser check of 최근 조회한 링크 and the Home summary cards: the REAL Home / 보관함 / Collections / shared Collection screens in the
// real app shell on a STATEFUL stub API (the history lives in sessionStorage like the server's table) - never PROD or Azure DEV.
// Real mouse / keyboard input through CDP. Screenshots go to RECENT_SCREENSHOT_DIR (default: the OS temp folder, juple-recent-shots).
// Run: node --test tests/browser/recentlyOpened.browser.mjs
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { after, before, it } from 'node:test';
import { findChrome, openPage, closeAllPages } from './cdp.mjs';

const root = fileURLToPath(new URL('../../', import.meta.url));
const harness = `${root}app/recent-test-harness`;
const port = 3198;
const origin = `http://localhost:${port}`;
const shots = process.env.RECENT_SCREENSHOT_DIR ?? join(tmpdir(), 'juple-recent-shots');
let server;
let owned = false;
// This Next.js version's dev server 404s every page outside the (app) group (strict route matching vs the @modal slot) - so the dev server
// used here runs with loose matching. next.config.ts is patched for the run and restored byte for byte afterwards.
const configPath = `${root}next.config.ts`;
let originalConfig = null;

before(async () => {
  assert.ok(findChrome(), 'Chrome is required for this explicit browser test');
  assert.equal(existsSync(harness), false, 'Preserve any existing harness directory');
  mkdirSync(harness);
  owned = true;
  originalConfig = readFileSync(configPath, 'utf8');
  writeFileSync(configPath, originalConfig.replace('const nextConfig: NextConfig = {', 'const nextConfig: NextConfig = {\n  deprecated: { looseRouteMatching: true },'));
  writeFileSync(`${harness}/page.tsx`, readFileSync(`${root}tests/browser/harness/recentlyOpened.page.tsx.tpl`, 'utf8'));
  const shell = readFileSync(`${root}app/(app)/AppShell.tsx`, 'utf8')
    .replace("from 'next/navigation'", "from './navigationStub'")
    .replace(/from '\.\/(?!navigationStub)/g, "from '../(app)/");
  writeFileSync(`${harness}/AppShell.tsx`, shell);
  writeFileSync(`${harness}/navigationStub.ts`, "export const usePathname = () => '/';");
  server = spawn(process.execPath, [`${root}node_modules/next/dist/bin/next`, 'dev', '-p', String(port)], { cwd: root, stdio: 'ignore', env: { ...process.env, NEXT_TELEMETRY_DISABLED: '1' } });
  for (let attempt = 0; attempt < 240; attempt++) {
    try {
      if ((await fetch(`${origin}/recent-test-harness?scene=home`)).status === 200) return;
    } catch { /* local startup */ }
    await new Promise(resolve => setTimeout(resolve, 1000));
  }
  throw new Error('Local server startup timeout');
});

after(async () => {
  await closeAllPages();
  if (originalConfig !== null) writeFileSync(configPath, originalConfig);
  if (owned) {
    rmSync(harness, { recursive: true, force: true });
    for (let attempt = 0; attempt < 30; attempt++) {
      const validator = `${root}.next/dev/types/validator.ts`;
      if (!existsSync(validator) || !readFileSync(validator, 'utf8').includes('recent-test-harness')) break;
      await new Promise(resolve => setTimeout(resolve, 300));
    }
  }
  if (server && process.platform === 'win32') {
    await new Promise(resolve => spawn('taskkill', ['/PID', String(server.pid), '/T', '/F'], { stdio: 'ignore' }).on('close', resolve));
  } else server?.kill();
});

let chromePort = 9900;
const READY = `document.readyState === 'complete' && !!document.querySelector('main') && document.fonts.status === 'loaded'`;
const EXT = 'a[target=_blank][href*=example]';

async function open(scene, { width = 1440, theme = 'light', lang = 'ko', extra = '', keep = null } = {}) {
  const url = `${origin}/recent-test-harness?scene=${scene}&lang=${lang}${extra}`;
  const tab = keep ?? await openPage(findChrome(), url, chromePort++);
  if (!keep) {
    await tab.send('Runtime.enable');
    await tab.send('Page.enable');
    // Every click on an "original page" link is observed (was the default left alone?) and then blocked so no real site is opened.
    await tab.send('Page.addScriptToEvaluateOnNewDocument', { source: `
      window.__clicks = [];
      window.__errors = [];
      window.addEventListener('error', e => window.__errors.push(String(e.message)));
      window.addEventListener('unhandledrejection', e => window.__errors.push(String(e.reason)));
      for (const type of ['click', 'auxclick']) document.addEventListener(type, e => {
        const a = e.target.closest && e.target.closest('a[target="_blank"]');
        if (!a) return;
        window.__clicks.push({ type, button: e.button, ctrl: e.ctrlKey, href: a.getAttribute('href'), prevented: e.defaultPrevented });
        e.preventDefault();
      });` });
    await tab.send('Emulation.setDeviceMetricsOverride', { width, height: width >= 1024 ? 900 : 844, deviceScaleFactor: 1, mobile: width < 600 });
    await tab.send('Page.navigate', { url });
    await tab.until(READY, 60_000);
    await tab.evaluate(`localStorage.setItem('juple.themePreference', '${theme}'); localStorage.setItem('juple.desktopSidebar', 'expanded'); window.__b = true; setTimeout(() => location.reload(), 50); true`);
    await tab.until(`window.__b === undefined && document.documentElement.dataset.theme === '${theme}' && ${READY}`, 60_000);
  } else {
    await tab.send('Page.navigate', { url });
    await tab.until(`window.__clicks !== undefined && ${READY}`, 60_000);
  }
  if (scene === 'home') await tab.until(`document.querySelectorAll('[data-summary-card]').length === 4 && !!document.querySelector('[data-home-recent]')`, 30_000).catch(async error => { throw new Error(error.message + ' | page: ' + (await tab.evaluate(`document.body.innerText.slice(0, 600) + ' | cards=' + document.querySelectorAll('[data-summary-card]').length + ' recent=' + !!document.querySelector('[data-home-recent]')`)) + ' | calls=' + JSON.stringify(await store(tab, 'calls'))); });
  if (scene === 'archive') await tab.until(`document.querySelectorAll('${EXT}').length >= 4`, 30_000);
  await tab.wait(600);
  return tab;
}

async function shot(tab, name) {
  mkdirSync(shots, { recursive: true });
  await tab.evaluate(`document.fonts.ready.then(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r))))`);
  const image = await tab.send('Page.captureScreenshot', { format: 'png' });
  writeFileSync(join(shots, `${name}.png`), Buffer.from(image.result.data, 'base64'));
}

/** A real mouse click at the centre (or an offset) of the first match - button: left | middle, modifiers: 2 = Ctrl. */
async function mouse(tab, selector, { button = 'left', modifiers = 0, nth = 0, at = 'center' } = {}) {
  const point = await tab.evaluate(`(() => {
    const el = document.querySelectorAll(${JSON.stringify(selector)})[${nth}];
    el.scrollIntoView({ block: 'center' });
    const b = el.getBoundingClientRect();
    const pick = ${JSON.stringify(at)};
    return { x: pick === 'corner' ? b.left + 6 : b.left + b.width / 2, y: pick === 'corner' ? b.top + 6 : b.top + b.height / 2 };
  })()`);
  await tab.send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: point.x, y: point.y });
  const buttons = button === 'middle' ? 4 : 1;
  await tab.send('Input.dispatchMouseEvent', { type: 'mousePressed', x: point.x, y: point.y, button, buttons, clickCount: 1, modifiers });
  await tab.send('Input.dispatchMouseEvent', { type: 'mouseReleased', x: point.x, y: point.y, button, buttons: 0, clickCount: 1, modifiers });
  await tab.wait(250);
}

const store = (tab, key) => tab.evaluate(`JSON.parse(sessionStorage.getItem(${JSON.stringify(key)}) ?? '[]')`);
const recentIds = async tab => (await store(tab, 'recent')).sort((a, b) => b.at.localeCompare(a.at)).map(row => row.id);
const homeTitles = tab => tab.evaluate(`[...document.querySelectorAll('[data-home-recent] ${EXT}')].map(a => a.getAttribute('href'))`);

// ---- Home summary cards ---------------------------------------------------------------------------------------------------------

it('the three Collection cards are whole-card links to the exact tab; 오늘 저장한 링크 stays plain', async () => {
  const tab = await open('home');
  const facts = await tab.evaluate(`(() => {
    const card = key => document.querySelector('[data-summary-card="' + key + '"]');
    return {
      hrefs: ['all', 'favorites', 'shared'].map(k => card(k).querySelector('a')?.getAttribute('href')),
      todayLink: !!card('today').querySelector('a'),
      todayCursor: getComputedStyle(card('today')).cursor,
      linkCursor: getComputedStyle(card('all')).cursor,
      values: ['today', 'all', 'favorites', 'shared'].map(k => card(k).querySelector('dd').textContent.trim()),
    };
  })()`);
  assert.equal(facts.hrefs[0], '/collections?tab=all');
  assert.ok(facts.hrefs[1] === '/collections' || facts.hrefs[1] === '/collections?tab=favorites', `favorites href ${facts.hrefs[1]}`);
  assert.equal(facts.hrefs[2], '/collections?tab=shared');
  assert.equal(facts.todayLink, false);
  assert.notEqual(facts.todayCursor, 'pointer');
  assert.equal(facts.linkCursor, 'pointer');
  assert.deepEqual(facts.values, ['4', '3', '1', '2'], 'the numbers are unchanged');
  await shot(tab, 'web-home-light-1440');
  await tab.close();
});

for (const [card, expectTab] of [['all', 'all'], ['favorites', 'favorites'], ['shared', 'shared']]) {
  it(`clicking anywhere on the ${card} card opens the ${expectTab} tab, and Back returns to Home`, async () => {
    const tab = await open('home');
    for (const at of ['center', 'corner']) {
      await tab.evaluate(`sessionStorage.setItem('mark', '1'); true`);
      const before = await tab.evaluate(`location.href`);
      await mouse(tab, `[data-summary-card="${card}"]`, { at });
      await tab.until(`location.pathname === '/collections'`, 30_000);
      const search = await tab.evaluate(`location.search`);
      if (expectTab === 'favorites') assert.ok(search === '' || search === '?tab=favorites', `favorites search ${search}`);
      else assert.equal(search, `?tab=${expectTab}`);
      await tab.evaluate('history.back(); true');
      await tab.until(`location.pathname === '/recent-test-harness'`, 30_000);
      assert.equal(await tab.evaluate('location.href'), before, 'Back returns to Home');
      await tab.until(`${READY} && document.querySelectorAll('[data-summary-card]').length === 4`, 30_000);
    }
    await tab.close();
  });
}

it('keyboard: Tab reaches the cards in order with a visible focus ring; Enter opens the tab', async () => {
  const tab = await open('home');
  await tab.evaluate(`document.body.focus(); true`);
  let reached = [];
  for (let step = 0; step < 40 && reached.length < 3; step++) {
    await tab.key('Tab', 'Tab', 9);
    const now = await tab.evaluate(`(() => { const a = document.activeElement; const card = a && a.closest('[data-summary-card]'); return card ? { key: card.dataset.summaryCard, outline: getComputedStyle(card).outlineStyle + ' ' + getComputedStyle(card).outlineWidth, shadow: getComputedStyle(card).boxShadow, a: a.tagName } : null; })()`);
    if (now && !reached.some(entry => entry.key === now.key)) reached.push(now);
  }
  assert.deepEqual(reached.map(entry => entry.key), ['all', 'favorites', 'shared']);
  assert.ok(reached.every(entry => (entry.outline && !entry.outline.startsWith('none')) || entry.shadow !== 'none'), `focus ring visible ${JSON.stringify(reached)}`);
  await shot(tab, 'web-home-focus-light-1440');
  await tab.key('Enter', 'Enter', 13, '\r');
  await tab.until(`location.pathname === '/collections' && location.search === '?tab=shared'`, 30_000);
  await tab.close();
});

it('hover and pressed change the card; dark mode and RTL keep the cards whole', async () => {
  const tab = await open('home');
  const base = await tab.evaluate(`getComputedStyle(document.querySelector('[data-summary-card="shared"]')).backgroundColor`);
  const rect = await tab.evaluate(`(() => { const b = document.querySelector('[data-summary-card="shared"]').getBoundingClientRect(); return { x: b.left + b.width / 2, y: b.top + b.height / 2 }; })()`);
  await tab.send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: rect.x, y: rect.y });
  await tab.wait(300);
  const hover = await tab.evaluate(`getComputedStyle(document.querySelector('[data-summary-card="shared"]')).backgroundColor`);
  assert.notEqual(hover, base, 'hover changes the background');
  await shot(tab, 'web-home-hover-light-1440');
  await tab.send('Input.dispatchMouseEvent', { type: 'mousePressed', x: rect.x, y: rect.y, button: 'left', buttons: 1, clickCount: 1 });
  await tab.wait(200);
  const pressed = await tab.evaluate(`getComputedStyle(document.querySelector('[data-summary-card="shared"]')).backgroundColor`);
  assert.notEqual(pressed, hover, 'pressed is visibly different from hover');
  await shot(tab, 'web-home-pressed-light-1440');
  await tab.send('Input.dispatchMouseEvent', { type: 'mouseReleased', x: rect.x, y: rect.y, button: 'left', buttons: 0, clickCount: 1 });
  await tab.close();
  for (const [theme, lang, width] of [['dark', 'ko', 1440], ['dark', 'ar', 390], ['light', 'en', 768], ['light', 'ar', 1024]]) {
    const page = await open('home', { theme, lang, width });
    const wide = await page.evaluate(`document.documentElement.scrollWidth <= innerWidth`);
    assert.ok(wide, `${lang} ${theme} ${width}: no sideways scroll`);
    assert.equal(await page.evaluate(`document.querySelectorAll('[data-summary-card] a').length`), 3);
    await shot(page, `web-home-${lang}-${theme}-${width}`);
    await page.close();
  }
});

it('Collections page shows the exact tab from the address, whatever tab was used before', async () => {
  const tab = await open('collections', { extra: '&tab=favorites' });
  for (const wanted of ['all', 'shared', 'favorites', 'all']) {
    await tab.evaluate(`history.replaceState(null, '', location.pathname + '?scene=collections&lang=ko&tab=${wanted}'); true`);
    const keep = await open('collections', { extra: `&tab=${wanted}`, keep: tab });
    assert.equal(await keep.evaluate(`document.querySelector('[data-collection-filter][aria-pressed="true"]').dataset.collectionFilter`), wanted);
  }
  await shot(tab, 'web-collections-tab-all-light-1440');
  await tab.close();
});

// ---- recently opened ------------------------------------------------------------------------------------------------------------

it('every open path is recorded for the person, newest first, and Home shows it after the return', async () => {
  const tab = await open('archive');
  await mouse(tab, EXT, { nth: 0 });                       // 보관함: own link 1
  assert.deepEqual(await recentIds(tab), [1]);

  await open('collection', { extra: '&cid=10', keep: tab });
  await mouse(tab, EXT, { nth: 1 });                       // 내 컬렉션: own link 2
  assert.deepEqual(await recentIds(tab), [2, 1]);

  await open('collection', { extra: '&cid=15', keep: tab });
  await mouse(tab, EXT, { nth: 0 });                       // 공유 컬렉션: Mina's link 5
  assert.deepEqual(await recentIds(tab), [5, 2, 1]);

  await open('collection', { extra: '&cid=16', keep: tab });
  await mouse(tab, EXT, { nth: 1 });                       // 친구 컬렉션: Mina's link 6
  assert.deepEqual(await recentIds(tab), [6, 5, 2, 1]);

  await open('collections', { extra: '&tab=all', keep: tab });
  await tab.evaluate(`(() => { const i = document.querySelector('input[type="search"], input'); i.focus(); true; })()`);
  await tab.send('Input.insertText', { text: 'mina' });
  await tab.until(`document.querySelectorAll('[data-collection-suggestions] ${EXT}').length >= 2`, 15_000);
  await shot(tab, 'web-collections-search-light-1440');
  await mouse(tab, `[data-collection-suggestions] ${EXT}`, { nth: 1 }); // 컬렉션 검색 결과: own link 1 again -> moves to the top
  assert.deepEqual(await recentIds(tab), [1, 6, 5, 2], 'a repeated open moves the row, never duplicates it');

  await open('home', { keep: tab });
  assert.deepEqual((await homeTitles(tab)).map(href => href.split('/').pop()), ['own-1', 'mina-6', 'mina-5', 'own-2']);
  await shot(tab, 'web-home-recent-light-1440');

  // Someone else's link opens in the Collection's read-only view (not a private details page).
  const hrefs = await tab.evaluate(`[...document.querySelectorAll('[data-home-recent] a')].map(a => a.getAttribute('href')).filter(h => h && h.startsWith('/'))`);
  assert.ok(hrefs.some(href => href.startsWith('/collections/15/items/6')), `shared link detail href: ${JSON.stringify(hrefs)}`);
  assert.ok(hrefs.some(href => href.startsWith('/items/1')), `own link detail href: ${JSON.stringify(hrefs)}`);

  // Re-opening from the recent list itself re-orders it and Home re-reads without a reload.
  await mouse(tab, `[data-home-recent] ${EXT}`, { nth: 3 });
  await tab.until(`document.querySelector('[data-home-recent] ${EXT}').getAttribute('href').endsWith('own-2')`, 10_000);
  assert.deepEqual(await recentIds(tab), [2, 1, 6, 5]);
  await tab.close();
});

it('new tab, Ctrl-click and middle click keep the browser behaviour (the app never cancels them) and are recorded', async () => {
  const tab = await open('archive');
  await mouse(tab, EXT, { nth: 0, modifiers: 2 });
  await mouse(tab, EXT, { nth: 1, button: 'middle' });
  await mouse(tab, EXT, { nth: 2 });
  const clicks = await tab.evaluate('window.__clicks');
  assert.ok(clicks.length >= 3 && clicks.every(entry => entry.prevented === false), `the app left every click's default alone: ${JSON.stringify(clicks)}`);
  assert.ok(clicks.some(entry => entry.ctrl) && clicks.some(entry => entry.button === 1));
  assert.deepEqual(await recentIds(tab), [3, 2, 1]);
  await tab.close();
});

it('an API failure never blocks the open', async () => {
  const tab = await open('archive', { extra: '&openFails=1' });
  await mouse(tab, EXT, { nth: 0 });
  const clicks = await tab.evaluate('window.__clicks');
  assert.equal(clicks.length, 1);
  assert.equal(clicks[0].prevented, false);
  assert.deepEqual(await recentIds(tab), []);
  await tab.close();
});

it('기록 지우기 clears the history only - the links stay', async () => {
  const tab = await open('archive');
  await mouse(tab, EXT, { nth: 0 });
  await mouse(tab, EXT, { nth: 1 });
  await open('home', { keep: tab });
  assert.equal((await homeTitles(tab)).length, 2);
  await mouse(tab, '[data-home-recent] button.linkButton, [data-home-recent] button:not([aria-pressed])', { nth: 0 }).catch(() => undefined);
  const clear = await tab.evaluate(`[...document.querySelectorAll('[data-home-recent] button')].some(b => b.textContent.trim() === '기록 지우기')`);
  assert.ok(clear, 'the clear button is offered while there is history');
  await tab.evaluate(`[...document.querySelectorAll('[data-home-recent] button')].find(b => b.textContent.trim() === '기록 지우기').click(); true`);
  await tab.until(`!!document.querySelector('dialog[open], [role="dialog"], [role="alertdialog"]')`, 10_000);
  await shot(tab, 'web-home-clear-confirm-light-1440');
  await tab.evaluate(`[...document.querySelectorAll('dialog[open] button, [role="dialog"] button, [role="alertdialog"] button')].find(b => b.textContent.trim() === '기록 지우기').click(); true`);
  await tab.until(`document.querySelectorAll('[data-home-recent] ${EXT}').length === 0`, 10_000);
  assert.deepEqual(await recentIds(tab), []);
  assert.deepEqual(await store(tab, 'deletes'), ['all']);
  await shot(tab, 'web-home-recent-empty-light-1440');
  await open('archive', { keep: tab });
  assert.equal(await tab.evaluate(`document.querySelectorAll('${EXT}').length`), 4, 'the saved links are untouched');
  await tab.close();
});

it('each entry can be removed from the history on its own - the link, the other entries and the Collections stay', async () => {
  const tab = await open('archive');
  await mouse(tab, EXT, { nth: 0 });
  await mouse(tab, EXT, { nth: 1 });
  await mouse(tab, EXT, { nth: 2 });
  await open('home', { keep: tab });
  const before = await recentIds(tab);
  assert.equal(before.length, 3);
  const buttons = await tab.evaluate(`document.querySelectorAll('[data-home-recent] [data-link-remove]').length`);
  assert.equal(buttons, 3, 'every entry carries its own remove button');
  assert.equal(await tab.evaluate(`document.querySelector('[data-home-recent] [data-link-remove]').getAttribute('aria-label')`), '조회 기록에서 삭제');
  await shot(tab, 'web-home-recent-remove-light-1440');
  await mouse(tab, '[data-home-recent] [data-link-remove]', { nth: 1 });
  await tab.until(`document.querySelectorAll('[data-home-recent] [data-link-remove]').length === 2`, 10_000);
  const after = await recentIds(tab);
  assert.deepEqual(after, [before[0], before[2]], 'only the chosen entry is gone, the order of the rest is kept');
  assert.deepEqual(await store(tab, 'deletes'), [String(before[1])]);
  assert.equal(await tab.evaluate(`location.pathname`), '/recent-test-harness', 'removing from the history does not open the link');
  await open('archive', { keep: tab });
  assert.equal(await tab.evaluate(`document.querySelectorAll('${EXT}').length`), 4, 'the saved links are untouched');
  await tab.close();
});

it('a failed removal keeps the entry and says so; dark and Arabic RTL keep the buttons inside the cards', async () => {
  const tab = await open('archive');
  await mouse(tab, EXT, { nth: 0 });
  await open('home', { keep: tab, extra: '&removeFails=1' });
  await mouse(tab, '[data-home-recent] [data-link-remove]', { nth: 0 });
  await tab.wait(600);
  assert.equal(await tab.evaluate(`document.querySelectorAll('[data-home-recent] [data-link-remove]').length`), 1, 'the entry stays when the server fails');
  await tab.close();
  for (const [theme, lang, width, name] of [['dark', 'ko', 1440, 'web-home-recent-remove-dark-1440'], ['dark', 'ar', 390, 'web-home-recent-remove-ar-dark-390']]) {
    const t = await open('archive', { theme, lang, width });
    await mouse(t, EXT, { nth: 0 });
    await open('home', { keep: t, lang, theme, width });
    await t.evaluate(`document.querySelector('[data-home-recent]').scrollIntoView({ block: 'center' }); true`);
    await t.wait(300);
    const inside = await t.evaluate(`(() => {
      const card = document.querySelector('[data-home-recent] li');
      const btn = card.querySelector('[data-link-remove]');
      const c = card.getBoundingClientRect(), b = btn.getBoundingClientRect();
      return b.left >= c.left - 1 && b.right <= c.right + 1 && b.top >= c.top - 1 && b.bottom <= c.bottom + 1 && document.documentElement.scrollWidth <= window.innerWidth;
    })()`);
    assert.ok(inside, `${name}: the remove button stays inside its card and the page does not scroll sideways`);
    await shot(t, name);
    await t.close();
  }
});

it('recent list with history in dark, Arabic RTL, English and narrow widths', async () => {
  for (const [theme, lang, width] of [['dark', 'ko', 1440], ['dark', 'ar', 390], ['light', 'ar', 1024], ['light', 'en', 768], ['light', 'ko', 360]]) {
    const tab = await open('archive', { theme, lang, width });
    for (const nth of [0, 1, 2]) await mouse(tab, EXT, { nth });
    await open('home', { keep: tab, lang, theme, width });
    await tab.until(`document.querySelectorAll('[data-home-recent] ${EXT}').length === 3`, 15_000);
    assert.ok(await tab.evaluate(`document.documentElement.scrollWidth <= innerWidth`), `${lang} ${theme} ${width}: no sideways scroll`);
    await shot(tab, `web-home-recent-${lang}-${theme}-${width}`);
    await tab.close();
  }
});

// ---- Link DETAIL pages (regression: d5e53e28 called a hook after the loading / failed early returns in ItemDetailContent, so the page threw
// "Rendered more hooks than during the previous render" the moment the link finished loading and showed the generic load error) ------------
// These mount the REAL details screens, so the loading -> loaded transition really happens. A list-only test cannot catch this.

const DETAIL = '[data-item-detail]';
// What a person can read on the page: the text AND the values of the editable fields (the title and memo live in inputs).
const PAGE_TEXT = `(document.body.innerText + ' ' + [...document.querySelectorAll('input, textarea')].map(e => e.value).join(' '))`;
/** Waits for the real details screen with the given title; on a timeout the error says what the page showed instead. */
async function detailReady(tab, title) {
  await tab.until(`!!document.querySelector('${DETAIL}') && ${PAGE_TEXT}.includes(${JSON.stringify(title)})`, 30_000).catch(async error => {
    throw new Error(error.message + ' | page: ' + (await tab.evaluate(`(document.querySelector('main')?.innerText ?? 'NO MAIN').slice(0, 400) + ' | errors=' + JSON.stringify(window.__errors) + ' | calls=' + sessionStorage.getItem('calls')`)));
  });
}
const detailFacts = tab => tab.evaluate(`(() => ({
  hasDetail: !!document.querySelector('${DETAIL}'),
  text: ${PAGE_TEXT},
  errors: window.__errors,
  open: document.querySelectorAll('${DETAIL} a[target=_blank][href*=example]').length,
  edit: [...document.querySelectorAll('${DETAIL} a')].some(a => /\\/edit/.test(a.getAttribute('href') || '')),
}))()`);

it('own link details render after loading, entering them records nothing, and opening the original page does', async () => {
  const tab = await open('details', { extra: '&item=2' });
  await detailReady(tab, 'Own link two');
  const facts = await detailFacts(tab);
  assert.equal(facts.hasDetail, true);
  assert.ok(!/couldn.t load|Rendered more hooks/i.test(facts.text), facts.text.slice(0, 300));
  assert.deepEqual(facts.errors, [], 'no page error while the details load');
  assert.ok(facts.open >= 1, 'the open-original action is there');
  assert.ok(facts.text.includes('A memo of mine'), 'the details content (memo) is shown');
  assert.deepEqual(await store(tab, 'opens'), [], 'merely entering the details is not an open');
  await shot(tab, 'web-detail-own-light-1440');
  await mouse(tab, `${DETAIL} a[target=_blank][href*=example]`);
  assert.deepEqual(await store(tab, 'opens'), ['2'], 'a real open of the original page is recorded');
  const clicks = await tab.evaluate(`window.__clicks`);
  assert.equal(clicks[0].href, 'https://example.test/own-2');
  await tab.close();
});

it('the details also render when opened from a Collection, again after a reload, and when recording the open fails', async () => {
  const tab = await open('details', { extra: '&item=1&collectionId=10' });
  await detailReady(tab, 'Own link one');
  await tab.send('Page.reload');
  await detailReady(tab, 'Own link one');
  assert.deepEqual(await tab.evaluate(`window.__errors ?? []`), []);

  const failing = await open('details', { extra: '&item=3&openFails=1', keep: tab });
  await detailReady(tab, 'Own link three');
  await mouse(failing, `${DETAIL} a[target=_blank][href*=example]`);
  const clicks = await tab.evaluate(`window.__clicks`);
  assert.equal(clicks.at(-1).href, 'https://example.test/own-3', 'the open itself is never blocked by a failing history call');
  assert.ok(!/couldn.t load/i.test(await tab.evaluate(`document.body.innerText`)));
  assert.ok(await tab.evaluate(`!!document.querySelector('${DETAIL}')`), 'the details stay on screen');
  await tab.close();
});

it('details: edit stays reachable, dark mode and Arabic RTL render', async () => {
  for (const [lang, theme, width] of [['en', 'dark', 1440], ['ar', 'dark', 390]]) {
    const tab = await open('details', { extra: '&item=4', lang, theme, width });
    await detailReady(tab, 'Own link four');
    const facts = await detailFacts(tab);
    assert.ok(facts.edit || (await tab.evaluate(`!!document.querySelector('${DETAIL} [data-detail-save], ${DETAIL} textarea, ${DETAIL} input')`)), `${lang}: the edit controls are present`);
    assert.deepEqual(facts.errors, []);
    assert.ok(await tab.evaluate(`document.documentElement.scrollWidth <= innerWidth`), `${lang}: no sideways scroll`);
    await shot(tab, `web-detail-own-${lang}-${theme}-${width}`);
    await tab.close();
  }
});

it("another member's link details (read in the Collection) render and an open of it is recorded", async () => {
  const tab = await open('shareddetails', { extra: '&cid=15&item=5' });
  await tab.until(`document.body.innerText.includes('Mina link five') && !!document.querySelector('a[target=_blank][href*=example]')`, 30_000);
  const text = await tab.evaluate(`document.body.innerText`);
  assert.ok(!/couldn.t load|Rendered more hooks/i.test(text), text.slice(0, 300));
  assert.deepEqual(await tab.evaluate(`window.__errors`), []);
  assert.deepEqual(await store(tab, 'opens'), [], 'entering is not an open');
  await shot(tab, 'web-detail-shared-light-1440');
  await mouse(tab, 'a[target=_blank][href*=example]');
  assert.deepEqual(await store(tab, 'opens'), ['5']);
  await tab.close();
});
