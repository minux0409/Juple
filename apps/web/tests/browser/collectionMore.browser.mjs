// Real-Chrome check of the Collection page's ⋯ (더보기) button: the REAL CollectionDetailsView in the real shell on a stub API
// (never PROD / DEV). Opening it must show the menu and keep it open; it must be hidden when no action exists.
// Run: JUPLE_BROWSER_TEST=1 node --test tests/browser/collectionMore.browser.mjs
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { after, before, it } from 'node:test';
import { findChrome, openPage, closeAllPages } from './cdp.mjs';

const root = fileURLToPath(new URL('../../', import.meta.url));
const harness = `${root}app/polish-test-harness`;
const port = 3198;
const external = process.env.JUPLE_BROWSER_ORIGIN ?? null; // an already running `next dev` that serves the harness (optional)
const origin = external ?? `http://localhost:${port}`;
const shots = process.env.POLISH_SCREENSHOT_DIR ?? join(tmpdir(), 'juple-more-shots');
const enabled = process.env.JUPLE_BROWSER_TEST === '1' && findChrome() !== null;
let server;
let owned = false;

before(async () => {
  if (!enabled || external) return;
  assert.equal(existsSync(harness), false, 'Preserve any existing harness directory');
  mkdirSync(harness);
  owned = true;
  writeFileSync(`${harness}/page.tsx`, readFileSync(`${root}tests/browser/harness/polish.page.tsx.tpl`, 'utf8'));
  const shell = readFileSync(`${root}app/(app)/AppShell.tsx`, 'utf8')
    .replace("from 'next/navigation'", "from './navigationStub'")
    .replace(/from '\.\/(?!navigationStub)/g, "from '../(app)/");
  writeFileSync(`${harness}/AppShell.tsx`, shell);
  writeFileSync(`${harness}/navigationStub.ts`, "export const usePathname = () => (typeof window === 'undefined' ? '/' : (new URLSearchParams(window.location.search).get('at') ?? '/'));");
  server = spawn(process.execPath, [`${root}node_modules/next/dist/bin/next`, 'dev', '-p', String(port)], { cwd: root, stdio: 'ignore', env: { ...process.env, NEXT_TELEMETRY_DISABLED: '1' } });
  for (let attempt = 0; attempt < 240; attempt++) {
    try {
      if ((await fetch(`${origin}/polish-test-harness?scene=home`)).status === 200) return;
    } catch {
      /* local startup */
    }
    await new Promise(resolve => setTimeout(resolve, 1000));
  }
  throw new Error('Local server startup timeout');
});

after(async () => {
  await closeAllPages();
  if (owned) {
    rmSync(harness, { recursive: true, force: true });
    for (let attempt = 0; attempt < 30; attempt++) {
      const validator = `${root}.next/dev/types/validator.ts`;
      if (!existsSync(validator) || !readFileSync(validator, 'utf8').includes('polish-test-harness')) break;
      await new Promise(resolve => setTimeout(resolve, 300));
    }
  }
  if (server && process.platform === 'win32') {
    await new Promise(resolve => spawn('taskkill', ['/PID', String(server.pid), '/T', '/F'], { stdio: 'ignore' }).on('close', resolve));
  } else server?.kill();
});

let chromePort = 9850;
const READY = `document.readyState === 'complete' && !!document.querySelector('main') && document.querySelectorAll('[data-select-check]').length >= 1`;

async function open(cid, width, theme, lang = 'ko') {
  const url = `${origin}/polish-test-harness?scene=collection&at=%2Fcollections&cid=${cid}&lang=${lang}`;
  const tab = await openPage(findChrome(), url, chromePort++);
  await tab.send('Runtime.enable');
  await tab.send('Emulation.setDeviceMetricsOverride', { width, height: 844, deviceScaleFactor: 1, mobile: width < 600 });
  await tab.until(`document.readyState === 'complete' && !!document.querySelector('main h1')`, 60_000);
  await tab.evaluate(`localStorage.setItem('juple.themePreference', '${theme}'); true`);
  // The theme is read at start-up: reload so it really applies (a stored value alone leaves the page light).
  await tab.send('Page.enable');
  await tab.send('Page.reload');
  await tab.wait(1500);
  await tab.until(`document.readyState === 'complete' && !!document.querySelector('main h1')`, 60_000);
  assert.equal(await tab.evaluate(`document.documentElement.getAttribute('data-theme')`), theme, 'the theme really applied');
  await tab.wait(800);
  return tab;
}

async function shot(tab, name) {
  mkdirSync(shots, { recursive: true });
  const image = await tab.send('Page.captureScreenshot', { format: 'png' });
  writeFileSync(join(shots, `${name}.png`), Buffer.from(image.result.data, 'base64'));
}

const MENU_STATE = `(() => { const m = document.querySelector('[role=menu]'); if (!m) return null; const r = m.getBoundingClientRect(); const s = getComputedStyle(m); return { w: Math.round(r.width), h: Math.round(r.height), top: Math.round(r.top), left: Math.round(r.left), visibility: s.visibility, items: m.querySelectorAll('[role=menuitem]').length, inView: r.top >= 0 && r.left >= 0 && r.bottom <= innerHeight && r.right <= innerWidth }; })()`;

it('the menu closes on an outside click and on page scroll, and the page entry animation leaves no transform behind (dark)', { skip: !enabled }, async () => {
  const tab = await open(11, 390, 'dark', 'ko');
  try {
    const closed = `!document.querySelector('[role=menu]')`;
    await tab.evaluate(`document.querySelector('button[data-action-menu]').click(); true`);
    await tab.wait(500);
    assert.equal(await tab.evaluate(`!!document.querySelector('[role=menu]')`), true, 'opens');
    await tab.evaluate(`document.querySelector('main h1').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true })); true`);
    await tab.wait(400);
    assert.equal(await tab.evaluate(closed), true, 'outside pointerdown closes it');
    await tab.evaluate(`document.querySelector('button[data-action-menu]').click(); true`);
    await tab.wait(500);
    await tab.evaluate(`window.dispatchEvent(new Event('resize')); true`);
    await tab.wait(300);
    assert.equal(await tab.evaluate(closed), true, 'resize closes it');
    await tab.evaluate(`document.querySelector('button[data-action-menu]').click(); true`);
    await tab.wait(500);
    await tab.evaluate(`document.dispatchEvent(new Event('scroll')); true`);
    await tab.wait(300);
    assert.equal(await tab.evaluate(closed), true, 'a scroll closes it');
    const transform = await tab.evaluate(`getComputedStyle(document.querySelector('section.page, [class*="page"]')).transform`);
    assert.equal(transform, 'none', 'the finished page animation keeps no transform: ' + transform);
    await shot(tab, 'more-11-390-dark-ko-real');
  } finally {
    await tab.close();
  }
});

const ROLES = [[10, 'personal owner'], [11, 'shared owner'], [14, 'locked owner'], [15, 'contributor']];
for (const [cid, role] of ROLES) {
  for (const [theme, width, lang] of [['light', 1440, 'ko'], ['dark', 390, 'ko'], ['light', 360, 'ar'], ['light', 1024, 'en']]) {
    it(`${role}: the menu opens, stays open and fits the window (${width}px ${theme} ${lang})`, { skip: !enabled }, async () => {
      const tab = await open(cid, width, theme, lang);
      try {
        assert.equal(await tab.evaluate(`!!document.querySelector('button[data-action-menu]')`), true, 'the button exists');
        await tab.evaluate(`document.querySelector('button[data-action-menu]').click(); true`);
        await tab.wait(900);
        const state = await tab.evaluate(MENU_STATE);
        await shot(tab, `more-${cid}-${width}-${theme}-${lang}`);
        assert.ok(state, 'the menu stays in the document after opening');
        assert.equal(state.visibility, 'visible', JSON.stringify(state));
        assert.ok(state.items >= 1 && state.h > 0 && state.inView, JSON.stringify(state));
      } finally {
        await tab.close();
      }
    });
  }
}
