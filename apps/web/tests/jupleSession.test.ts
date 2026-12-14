import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { describe, it } from 'node:test';
import { createJupleSession, safeReturnTo, type JupleSessionDeps, type TabChannel, type TabMessage } from '../lib/jupleSession.ts';
import { TokenUnavailableError } from '../lib/sessionValidation.ts';
import { readWebAppConfig } from '../lib/webAppConfig.ts';
import { RENEWAL_STRINGS } from '../lib/appDictionaryRenewal.ts';

const source = (path: string) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');

const API = 'https://api.juple.test';
const WEB = 'https://juple.test';
const ACCOUNT = '11111111-1111-1111-1111-111111111111';
const OTHER = '22222222-2222-2222-2222-222222222222';

function store(initial: Record<string, string> = {}) {
  const values = new Map(Object.entries(initial));
  return {
    values,
    getItem: (key: string) => values.get(key) ?? null,
    setItem: (key: string, value: string) => void values.set(key, value),
    removeItem: (key: string) => void values.delete(key),
  };
}

/** Tabs of one browser: what one posts, the others hear. */
function bus() {
  const listeners: ((message: TabMessage) => void)[] = [];
  return (): TabChannel => {
    let own: ((message: TabMessage) => void) | null = null;
    return {
      post: message => listeners.filter(listener => listener !== own).forEach(listener => listener(message)),
      listen: listener => {
        own = listener;
        listeners.push(listener);
      },
    };
  };
}

/** navigator.locks: one task at a time. */
function lock(): JupleSessionDeps['lock'] {
  let last: Promise<unknown> = Promise.resolve();
  return task => {
    const next = last.then(task, task);
    last = next.catch(() => undefined);
    return next;
  };
}

interface Call {
  readonly url: string;
  readonly init: RequestInit;
}

const json = (status: number, body: unknown) => new Response(status === 204 ? null : JSON.stringify(body), { status });
const tokens = (access: string, account = ACCOUNT, expiresIn = 600) => json(200, { access_token: access, expires_in: expiresIn, juple_account: account, juple_provider: 'google' });
const refused = (reason: string) => json(400, { error: 'invalid_grant', juple_reason: reason });

function tab(answers: ((call: Call) => Response)[], options: Partial<JupleSessionDeps> & { url?: string } = {}) {
  const calls: Call[] = [];
  const navigated: string[] = [];
  const clock = { now: 1_000_000 };
  const session = options.session ?? store();
  const local = options.local ?? store();
  const client = createJupleSession({
    apiBaseUrl: API,
    webBaseUrl: WEB,
    fetchImpl: (async (url: string, init: RequestInit = {}) => {
      calls.push({ url, init });
      const answer = answers.shift();
      if (!answer) throw new Error(`Unexpected request: ${url}`);
      return answer({ url, init });
    }) as typeof fetch,
    session,
    local,
    lock: options.lock ?? lock(),
    channel: options.channel ?? null,
    currentUrl: () => options.url ?? `${WEB}/`,
    navigate: url => void navigated.push(url),
    randomBytes: length => new Uint8Array(length).fill(7),
    sha256: async () => new Uint8Array([1, 2, 3]),
    now: () => clock.now,
    sleep: async () => undefined,
  });
  return { client, calls, navigated, clock, session: session as ReturnType<typeof store>, local: local as ReturnType<typeof store> };
}

const form = (call: Call) => new URLSearchParams(String(call.init.body));

describe('Google / Apple sign-in: the browser never holds a refresh token', () => {
  it('restores a session with the cookie only, keeps the access token in memory and reuses it until it is nearly over', async () => {
    const one = tab([() => tokens('a1'), () => tokens('a2')]);
    const started = await one.client.start();
    assert.equal(started.kind, 'signedIn');
    assert.equal(one.calls[0].url, `${API}/connect/token`);
    assert.equal(one.calls[0].init.credentials, 'include');
    assert.deepEqual(Object.fromEntries(form(one.calls[0])), { client_id: 'juple-web', grant_type: 'refresh_token' });
    assert.equal(await one.client.getAccessToken(false), 'a1');
    one.clock.now += 600_000;
    assert.equal(await one.client.getAccessToken(false), 'a2');
    assert.equal(one.local.values.size + one.session.values.size, 0, 'no token in any browser storage');
  });

  it('a visitor without a cookie, a session past its end and a revoked one are signed out - one request, no retry', async () => {
    for (const answer of [json(400, { error: 'invalid_grant', error_description: 'no_session' }), refused('session_ended')]) {
      const one = tab([() => answer]);
      assert.equal((await one.client.start()).kind, 'signedOut');
      assert.equal(await one.client.getAccessToken(true), null);
      assert.equal(one.calls.length, 1);
    }
  });

  it('a refresh collision is retried once; offline, 429 and 5xx keep the session and never loop', async () => {
    const collided = tab([() => refused('refresh_conflict'), () => tokens('a1')]);
    assert.equal((await collided.client.start()).kind, 'signedIn');
    const twice = tab([() => refused('refresh_conflict'), () => refused('refresh_conflict')]);
    assert.equal((await twice.client.start()).kind, 'unavailable');
    assert.equal(twice.calls.length, 2);
    for (const answer of [() => json(429, {}), () => json(503, {}), () => json(400, { error: 'invalid_request' }), () => { throw new Error('offline'); }]) {
      const one = tab([answer, () => tokens('later')]);
      assert.equal((await one.client.start()).kind, 'unavailable');
      assert.equal(one.calls.length, 1);
      assert.equal(await one.client.getAccessToken(false), 'later', 'the session was not given up');
    }
    const broken = tab([() => tokens('a1'), () => json(503, {})]);
    await broken.client.start();
    await assert.rejects(broken.client.getAccessToken(true), TokenUnavailableError);
  });

  it('many requests in one tab share one refresh; a second tab gets the new token instead of refreshing again', async () => {
    const channel = bus();
    const shared = lock();
    const first = tab([() => tokens('a1'), () => tokens('a2')], { channel: channel(), lock: shared });
    const second = tab([() => tokens('b1')], { channel: channel(), lock: shared });
    await first.client.start();
    await second.client.start();
    const [x, y] = await Promise.all([first.client.getAccessToken(true), first.client.getAccessToken(true)]);
    assert.equal(x, 'a2');
    assert.equal(y, 'a2');
    assert.equal(first.calls.length, 2);
    assert.equal(await second.client.getAccessToken(false), 'a2');
    assert.equal(second.calls.length, 1);
  });

  it('signing out in one tab signs the others out; another account in the browser reloads them', async () => {
    const channel = bus();
    const first = tab([() => tokens('a1'), () => json(204, null)], { channel: channel() });
    const second = tab([() => tokens('a1')], { channel: channel() });
    const events: string[] = [];
    second.client.subscribe({ signedOut: () => events.push('signedOut'), accountChanged: () => events.push('accountChanged') });
    await first.client.start();
    await second.client.start();
    await first.client.signOut();
    assert.deepEqual(events, ['signedOut']);
    assert.equal(await second.client.getAccessToken(false), null);
    assert.equal(first.calls[1].url, `${API}/api/v1/auth/logout`);
    assert.equal(first.calls[1].init.credentials, 'include');
    assert.equal(first.local.values.size, 0);

    const switched = tab([() => tokens('a1'), () => tokens('z1', OTHER)]);
    const seen: string[] = [];
    switched.client.subscribe({ signedOut: () => undefined, accountChanged: () => seen.push('accountChanged') });
    await switched.client.start();
    await assert.rejects(switched.client.getAccessToken(true), TokenUnavailableError);
    assert.deepEqual(seen, ['accountChanged']);
    assert.equal(await switched.client.getAccessToken(false), null, 'the other account is never used by this tab');
  });

  it('a sign-out the server did not hear about is finished by the next load, which stays signed out', async () => {
    const local = store();
    const offline = tab([() => tokens('a1'), () => { throw new Error('offline'); }], { local });
    await offline.client.start();
    await offline.client.signOut();
    assert.equal(local.values.size, 1);
    const next = tab([() => tokens('a2'), () => json(204, null)], { local });
    assert.equal((await next.client.start()).kind, 'signedOut');
    assert.equal(next.calls[1].url, `${API}/api/v1/auth/logout`);
    assert.equal(local.values.size, 0);
  });

  it('the session check asks the API without rotating anything', async () => {
    const one = tab([() => tokens('a1'), () => json(204, null), () => json(401, {}), () => refused('session_ended')]);
    await one.client.start();
    assert.equal(await one.client.checkSession(), 'valid');
    assert.equal(one.calls[1].url, `${API}/api/v1/auth/session`);
    assert.equal(await one.client.checkSession(), 'reauthRequired');
  });
});

describe('Google / Apple sign-in: the authorization round trip', () => {
  const signInFrom = async (returnTo: string, reauthentication?: { ticket: string; purpose: 'deleteAccount' }, answers: ((call: Call) => Response)[] = []) => {
    const session = store();
    const leaving = tab(answers, { session });
    if (answers.length > 0) await leaving.client.start();
    await leaving.client.startSignIn('apple', { returnTo, language: 'ar', timeZone: 'Asia/Seoul', reauthentication });
    return { session, url: new URL(leaving.navigated[0]) };
  };

  it('uses PKCE and state, and names the provider, language and time zone', async () => {
    const { session, url } = await signInFrom('/me?x=1');
    assert.equal(url.origin + url.pathname, `${API}/connect/authorize`);
    const query = url.searchParams;
    assert.equal(query.get('client_id'), 'juple-web');
    assert.equal(query.get('redirect_uri'), `${WEB}/auth/juple/callback`);
    assert.equal(query.get('code_challenge_method'), 'S256');
    assert.ok(query.get('code_challenge') && query.get('state'));
    assert.equal(query.get('provider'), 'apple');
    assert.equal(query.get('ui_locales'), 'ar');
    assert.equal(query.get('juple_tz'), 'Asia/Seoul');
    const pending = JSON.parse(session.getItem('juple.web.signIn')!) as { verifier: string };
    assert.ok(pending.verifier.length >= 43);
    assert.equal(url.href.includes(pending.verifier), false, 'the verifier never leaves the browser in the URL');
  });

  it('exchanges the code once and returns to the page that asked', async () => {
    const { session, url } = await signInFrom('/collections/5?view=grid');
    const back = tab([() => tokens('a1')], { session, url: `${WEB}/auth/juple/callback?code=c1&state=${url.searchParams.get('state')}` });
    const [first, again] = await Promise.all([back.client.start(), back.client.start()]);
    assert.equal(first, again);
    assert.equal(first.kind, 'signedIn');
    assert.equal(first.returnTo, '/collections/5?view=grid');
    assert.equal(back.calls.length, 1);
    assert.equal(form(back.calls[0]).get('grant_type'), 'authorization_code');
    assert.equal(form(back.calls[0]).get('code'), 'c1');
    assert.equal(session.values.size, 0);
  });

  it('never exchanges a code it did not ask for; cancel and failure are told apart', async () => {
    const forged = tab([() => json(400, { error: 'invalid_grant', error_description: 'no_session' })], { url: `${WEB}/auth/juple/callback?code=stolen&state=x` });
    const result = await forged.client.start();
    assert.equal(result.kind, 'signedOut');
    assert.equal(result.kind === 'signedOut' && result.failure, 'failed');
    assert.equal(form(forged.calls[0]).get('grant_type'), 'refresh_token');
    for (const [query, failure] of [['error=access_denied&error_description=access_denied', 'cancelled'], ['error=expired_request', 'failed']] as const) {
      const one = tab([() => json(400, { error: 'invalid_grant', error_description: 'no_session' })], { url: `${WEB}/auth/juple/callback?${query}` });
      const started = await one.client.start();
      assert.equal(started.kind === 'signedOut' && started.failure, failure, query);
    }
  });

  it('a re-authentication that came back as another account keeps the current session', async () => {
    const { session, url } = await signInFrom('/me/account/delete', { ticket: 'T', purpose: 'deleteAccount' }, [() => tokens('a1')]);
    assert.equal(url.searchParams.get('juple_reauth'), 'T');
    const back = tab([() => tokens('a2')], {
      session,
      url: `${WEB}/auth/juple/callback?error=access_denied&error_description=account_mismatch&state=${url.searchParams.get('state')}`,
    });
    const started = await back.client.start();
    assert.equal(started.kind, 'signedIn');
    assert.deepEqual(started.kind === 'signedIn' && started.reauthentication, { purpose: 'deleteAccount', outcome: 'differentAccount' });
  });

  it('a successful re-authentication reports it to the page that asked', async () => {
    const { session, url } = await signInFrom('/me', { ticket: 'T', purpose: 'deleteAccount' }, [() => tokens('a1')]);
    const back = tab([() => tokens('a2')], { session, url: `${WEB}/auth/juple/callback?code=c&state=${url.searchParams.get('state')}` });
    const started = await back.client.start();
    assert.deepEqual(started.kind === 'signedIn' && started.reauthentication, { purpose: 'deleteAccount', outcome: 'reauthenticated' });
  });

  it('returns only to a page of this site', () => {
    for (const bad of [null, '', 'https://evil.example/', '//evil.example', '/\\evil.example', '/auth/juple/callback?code=1', 'javascript:alert(1)', '/a/..//evil.example']) {
      assert.equal(safeReturnTo(bad), '/', String(bad));
    }
    assert.equal(safeReturnTo('/shared/abc?x=1#y'), '/shared/abc?x=1#y');
  });
});

describe('Google / Apple sign-in: what the Web shows', () => {
  it('needs no Entra value, and is off unless asked for', () => {
    const on = readWebAppConfig({ JUPLE_WEB_SIGN_IN: 'true', JUPLE_API_BASE_URL: API, JUPLE_WEB_BASE_URL: WEB });
    assert.equal(on.ok && on.config.jupleSignIn, true);
    assert.deepEqual(readWebAppConfig({ JUPLE_WEB_SIGN_IN: 'true' }), { ok: false, missing: ['JUPLE_API_BASE_URL', 'JUPLE_WEB_BASE_URL'] });
    assert.equal(readWebAppConfig({ JUPLE_WEB_SIGN_IN: 'yes', JUPLE_WEB_BASE_URL: WEB }).ok, false);
  });

  it('the sign-in page offers Google and Apple only - no e-mail, password or separate sign-up', () => {
    const buttons = source('app/(app)/SocialSignInButtons.tsx');
    assert.equal(buttons.match(/<button/g)?.length, 2);
    assert.doesNotMatch(buttons, /<input|password|signInMicrosoftNote|signUp/i);
    assert.match(source('app/(app)/Landing.tsx'), /onSocialSignIn \? \(\s*<SocialSignInButtons/);
    assert.doesNotMatch(source('app/(app)/TermsAgreement.tsx'), /SubscriptionRights/);
  });

  it('has its words in all 17 languages', () => {
    assert.equal(Object.keys(RENEWAL_STRINGS).length, 17);
    for (const [language, strings] of Object.entries(RENEWAL_STRINGS)) {
      assert.match(strings.continueWithGoogle, /Google/, language);
      assert.match(strings.continueWithApple, /Apple/, language);
      assert.ok(strings.signInEmailLabel.trim(), language);
    }
  });
});
