import type { ReauthenticationPurpose, ReauthenticationResult } from './msalClient.ts';
import { TokenUnavailableError, type SessionCheck } from './sessionValidation.ts';

/**
 * The Web side of Juple's own sign-in (Google / Apple, Authorization Code + PKCE against the Juple API).
 *
 *  - The refresh token is an HttpOnly cookie the API sets on its own host; this code never sees it and stores no token at all.
 *    The access token lives in memory only, so a reload asks for a new one with the cookie.
 *  - Tabs take turns refreshing (Web Locks) and hand each other the new access token, so a rotated refresh token is not reused.
 *  - "refresh_conflict" (another request used it first) is retried once; "session_ended" signs out; anything else (offline, 429,
 *    5xx) keeps the session and is reported as "try again" - never a loop.
 *
 * Everything the browser provides is injected, so the rules are tested without one.
 */
export type SocialProvider = 'google' | 'apple';

export interface JupleAccount {
  readonly id: string;
  readonly provider: SocialProvider;
}

export type SignInFailure = 'cancelled' | 'failed';

export type JupleStart =
  | { readonly kind: 'signedIn'; readonly account: JupleAccount; readonly reauthentication: ReauthenticationResult | null; readonly returnTo: string | null }
  | { readonly kind: 'signedOut'; readonly failure: SignInFailure | null; readonly returnTo: string | null }
  | { readonly kind: 'unavailable'; readonly returnTo: string | null };

export const JUPLE_CALLBACK_PATH = '/auth/juple/callback';

/** A tab's note about the sign-in it is in the middle of (session storage: PKCE verifier, state, where to return - no token). */
const PENDING_SIGN_IN_KEY = 'juple.web.signIn';
/** "Sign out" was asked for but the server could not be told yet: the next load finishes it. Not a secret. */
const PENDING_SIGN_OUT_KEY = 'juple.web.signOutPending';
const SCOPE = 'offline_access juple.api';
const CLIENT_ID = 'juple-web';
const EXPIRY_MARGIN_MS = 30_000;
const CONFLICT_RETRY_MS = 750;

export interface KeyValueStore {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

export type TabMessage =
  | { readonly type: 'token'; readonly accessToken: string; readonly expiresAt: number; readonly accountId: string; readonly provider: SocialProvider }
  | { readonly type: 'signedOut' };

export interface TabChannel {
  post(message: TabMessage): void;
  listen(listener: (message: TabMessage) => void): void;
}

export interface JupleSessionDeps {
  readonly apiBaseUrl: string;
  readonly webBaseUrl: string;
  readonly fetchImpl: typeof fetch;
  readonly session: KeyValueStore;
  readonly local: KeyValueStore;
  /** Runs one task at a time across this browser's tabs. */
  readonly lock: <T>(task: () => Promise<T>) => Promise<T>;
  readonly channel: TabChannel | null;
  readonly currentUrl: () => string;
  readonly navigate: (url: string) => void;
  readonly randomBytes: (length: number) => Uint8Array;
  readonly sha256: (text: string) => Promise<Uint8Array>;
  readonly now?: () => number;
  readonly sleep?: (milliseconds: number) => Promise<void>;
}

export interface SignInRequest {
  readonly returnTo: string;
  readonly language: string;
  readonly timeZone: string | undefined;
  readonly reauthentication?: { readonly ticket: string; readonly purpose: ReauthenticationPurpose };
}

export interface JupleSessionEvents {
  /** Another tab signed out. */
  readonly signedOut: () => void;
  /** The browser is now signed in as someone else: nothing this tab holds may be shown any more. */
  readonly accountChanged: () => void;
}

export interface JupleSession {
  /** Once per page load: finishes a returning sign-in, or restores the session from the cookie. */
  start(): Promise<JupleStart>;
  startSignIn(provider: SocialProvider, request: SignInRequest): Promise<void>;
  /** Null = no session (sign in again); throws TokenUnavailableError when it could not tell. */
  getAccessToken(forceRefresh: boolean): Promise<string | null>;
  checkSession(): Promise<SessionCheck>;
  /** Ends the session on the server (or remembers to) and tells the other tabs. */
  signOut(): Promise<void>;
  subscribe(events: JupleSessionEvents): () => void;
}

/** Only a path of this site, never another origin and never the callback again. */
export function safeReturnTo(value: unknown): string {
  if (typeof value !== 'string' || !value.startsWith('/')) {
    return '/';
  }
  try {
    const base = 'https://juple.invalid';
    const url = new URL(value, base);
    const path = `${url.pathname}${url.search}${url.hash}`;
    return url.origin === base && !path.startsWith('//') && !path.startsWith('/auth/') ? path : '/';
  } catch {
    return '/';
  }
}

export function base64Url(bytes: Uint8Array): string {
  return btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

interface Pending {
  readonly state: string;
  readonly verifier: string;
  readonly returnTo: string;
  readonly purpose: ReauthenticationPurpose | null;
  readonly accountId: string | null;
}

type TokenAnswer =
  | { readonly kind: 'ok'; readonly accessToken: string; readonly expiresAt: number; readonly account: JupleAccount }
  | { readonly kind: 'ended' | 'conflict' | 'failed' };

export function createJupleSession(deps: JupleSessionDeps): JupleSession {
  const now = deps.now ?? (() => Date.now());
  const sleep = deps.sleep ?? (milliseconds => new Promise<void>(resolve => setTimeout(resolve, milliseconds)));
  const redirectUri = `${deps.webBaseUrl}${JUPLE_CALLBACK_PATH}`;
  let token: { readonly value: string; readonly expiresAt: number } | null = null;
  let account: JupleAccount | null = null;
  let ended = false;
  let events: JupleSessionEvents | null = null;
  let started: Promise<JupleStart> | null = null;
  let refreshing: Promise<string | null> | null = null;

  const usable = () => token !== null && token.expiresAt - EXPIRY_MARGIN_MS > now();

  const end = () => {
    ended = true;
    token = null;
  };

  deps.channel?.listen(message => {
    if (message.type === 'signedOut') {
      if (account) {
        end();
        events?.signedOut();
      }
      return;
    }
    if (!account) {
      return;
    }
    if (message.accountId !== account.id) {
      end();
      events?.accountChanged();
      return;
    }
    token = { value: message.accessToken, expiresAt: message.expiresAt };
  });

  const requestToken = async (body: Record<string, string>): Promise<TokenAnswer> => {
    try {
      const response = await deps.fetchImpl(`${deps.apiBaseUrl}/connect/token`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
        body: new URLSearchParams({ client_id: CLIENT_ID, ...body }).toString(),
        credentials: 'include',
        cache: 'no-store',
      });
      const answer = (await response.json()) as Record<string, unknown>;
      if (response.ok) {
        const { access_token: accessToken, expires_in: expiresIn, juple_account: id, juple_provider: provider } = answer;
        return typeof accessToken === 'string' && typeof id === 'string' && (provider === 'google' || provider === 'apple')
          ? { kind: 'ok', accessToken, expiresAt: now() + (typeof expiresIn === 'number' ? expiresIn : 600) * 1000, account: { id, provider } }
          : { kind: 'failed' };
      }
      if (response.status !== 400) {
        return { kind: 'failed' };
      }
      if (answer.juple_reason === 'refresh_conflict') {
        return { kind: 'conflict' };
      }
      return { kind: answer.juple_reason === 'session_ended' || answer.error_description === 'no_session' ? 'ended' : 'failed' };
    } catch {
      return { kind: 'failed' };
    }
  };

  const accept = (answer: Extract<TokenAnswer, { kind: 'ok' }>) => {
    if (account && account.id !== answer.account.id) {
      end();
      events?.accountChanged();
      throw new TokenUnavailableError();
    }
    ended = false;
    account = answer.account;
    token = { value: answer.accessToken, expiresAt: answer.expiresAt };
    deps.channel?.post({ type: 'token', accessToken: answer.accessToken, expiresAt: answer.expiresAt, accountId: account.id, provider: account.provider });
  };

  /** One refresh at a time: in this tab (shared promise) and across tabs (lock). */
  const refresh = (): Promise<string | null> => {
    if (refreshing) {
      return refreshing;
    }
    const stale = token?.value ?? null;
    refreshing = deps
      .lock(async () => {
        if (ended) {
          return null;
        }
        // Another tab refreshed while this one waited for its turn.
        if (token && token.value !== stale && usable()) {
          return token.value;
        }
        let answer = await requestToken({ grant_type: 'refresh_token' });
        if (answer.kind === 'conflict') {
          await sleep(CONFLICT_RETRY_MS);
          answer = await requestToken({ grant_type: 'refresh_token' });
        }
        if (answer.kind === 'ok') {
          accept(answer);
          return answer.accessToken;
        }
        if (answer.kind === 'ended') {
          end();
          return null;
        }
        throw new TokenUnavailableError();
      })
      .finally(() => {
        refreshing = null;
      });
    return refreshing;
  };

  const getAccessToken = async (forceRefresh: boolean): Promise<string | null> => {
    if (ended) {
      return null;
    }
    return !forceRefresh && usable() ? token!.value : refresh();
  };

  const restore = async (returnTo: string | null): Promise<JupleStart> => {
    try {
      const value = await refresh();
      return value && account
        ? { kind: 'signedIn', account, reauthentication: null, returnTo }
        : { kind: 'signedOut', failure: null, returnTo };
    } catch {
      return { kind: 'unavailable', returnTo };
    }
  };

  const takePending = (): Pending | null => {
    try {
      const raw = deps.session.getItem(PENDING_SIGN_IN_KEY);
      deps.session.removeItem(PENDING_SIGN_IN_KEY);
      const parsed = raw ? (JSON.parse(raw) as Pending) : null;
      return parsed && typeof parsed.state === 'string' && typeof parsed.verifier === 'string' ? parsed : null;
    } catch {
      return null;
    }
  };

  /** The page load that returned from Google / Apple (through the API). */
  const complete = async (url: URL): Promise<JupleStart> => {
    const pending = takePending();
    const returnTo = safeReturnTo(pending?.returnTo);
    const code = url.searchParams.get('code');
    const reason = url.searchParams.get('error_description') ?? url.searchParams.get('error');

    if (code && pending && url.searchParams.get('state') === pending.state) {
      const answer = await requestToken({ grant_type: 'authorization_code', code, code_verifier: pending.verifier, redirect_uri: redirectUri });
      if (answer.kind === 'ok') {
        deps.local.removeItem(PENDING_SIGN_OUT_KEY);
        accept(answer);
        const reauthentication: ReauthenticationResult | null = pending.purpose
          ? { purpose: pending.purpose, outcome: pending.accountId === answer.account.id ? 'reauthenticated' : 'differentAccount' }
          : null;
        return { kind: 'signedIn', account: answer.account, reauthentication, returnTo };
      }
    }

    const failure: SignInFailure | null = !code && !reason ? null : reason === 'access_denied' ? 'cancelled' : 'failed';
    // A cancelled or refused attempt leaves whatever session the browser already had (a re-authentication, most often).
    const restored = await restore(returnTo);
    if (restored.kind === 'signedIn' && pending?.purpose) {
      return { ...restored, reauthentication: { purpose: pending.purpose, outcome: reason === 'account_mismatch' ? 'differentAccount' : 'incomplete' } };
    }
    return restored.kind === 'signedOut' ? { ...restored, failure } : restored;
  };

  const signOutOnServer = async (): Promise<void> => {
    try {
      let value = await getAccessToken(false);
      const logout = (bearer: string) =>
        deps.fetchImpl(`${deps.apiBaseUrl}/api/v1/auth/logout`, { method: 'POST', headers: { Authorization: `Bearer ${bearer}` }, credentials: 'include', cache: 'no-store' });
      if (value) {
        let response = await logout(value);
        if (response.status === 401) {
          value = await refresh();
          response = value ? await logout(value) : response;
        }
        if (value && !response.ok) {
          return;
        }
      }
      deps.local.removeItem(PENDING_SIGN_OUT_KEY);
    } catch {
      // Offline or the API is down: the marker stays and the next load finishes the sign-out.
    }
  };

  return {
    start() {
      started ??= (async (): Promise<JupleStart> => {
        const url = new URL(deps.currentUrl());
        if (url.pathname === JUPLE_CALLBACK_PATH) {
          return complete(url);
        }
        if (deps.local.getItem(PENDING_SIGN_OUT_KEY)) {
          await signOutOnServer();
          end();
          return { kind: 'signedOut', failure: null, returnTo: null };
        }
        return restore(null);
      })();
      return started;
    },

    async startSignIn(provider, request) {
      const verifier = base64Url(deps.randomBytes(32));
      const state = base64Url(deps.randomBytes(16));
      const pending: Pending = {
        state,
        verifier,
        returnTo: safeReturnTo(request.returnTo),
        purpose: request.reauthentication?.purpose ?? null,
        accountId: account?.id ?? null,
      };
      deps.session.setItem(PENDING_SIGN_IN_KEY, JSON.stringify(pending));
      const query = new URLSearchParams({
        client_id: CLIENT_ID,
        response_type: 'code',
        redirect_uri: redirectUri,
        scope: SCOPE,
        state,
        code_challenge: base64Url(await deps.sha256(verifier)),
        code_challenge_method: 'S256',
        provider,
        ui_locales: request.language,
      });
      if (request.timeZone) {
        query.set('juple_tz', request.timeZone);
      }
      if (request.reauthentication) {
        query.set('juple_reauth', request.reauthentication.ticket);
      }
      deps.navigate(`${deps.apiBaseUrl}/connect/authorize?${query.toString()}`);
    },

    getAccessToken,

    async checkSession() {
      try {
        let value = await getAccessToken(false);
        const ask = (bearer: string) => deps.fetchImpl(`${deps.apiBaseUrl}/api/v1/auth/session`, { headers: { Authorization: `Bearer ${bearer}` }, cache: 'no-store' });
        if (!value) {
          return 'reauthRequired';
        }
        let response = await ask(value);
        if (response.status === 401) {
          value = await refresh();
          if (!value) {
            return 'reauthRequired';
          }
          response = await ask(value);
        }
        return response.ok ? 'valid' : response.status === 401 ? 'reauthRequired' : 'transient';
      } catch {
        return 'transient';
      }
    },

    async signOut() {
      deps.local.setItem(PENDING_SIGN_OUT_KEY, '1');
      await signOutOnServer();
      end();
      deps.channel?.post({ type: 'signedOut' });
    },

    subscribe(listener) {
      events = listener;
      return () => {
        if (events === listener) {
          events = null;
        }
      };
    },
  };
}

let browserSession: { readonly key: string; readonly session: JupleSession } | null = null;

/** The one session client of this page (a sign-in's return must be handled exactly once, whatever React re-renders). */
export function getBrowserJupleSession(config: { readonly apiBaseUrl: string; readonly webBaseUrl: string }): JupleSession {
  const key = `${config.apiBaseUrl} ${config.webBaseUrl}`;
  if (browserSession?.key === key) {
    return browserSession.session;
  }
  const channel = typeof BroadcastChannel === 'function' ? new BroadcastChannel('juple.web.session') : null;
  const session = createJupleSession({
    apiBaseUrl: config.apiBaseUrl,
    webBaseUrl: config.webBaseUrl,
    fetchImpl: (input, init) => fetch(input, init),
    // Looked up on use: a browser that blocks storage throws on the property itself, which must not break the page.
    session: {
      getItem: key => window.sessionStorage.getItem(key),
      setItem: (key, value) => window.sessionStorage.setItem(key, value),
      removeItem: key => window.sessionStorage.removeItem(key),
    },
    // Only the "sign-out pending" note lives here: without storage a sign-out still happens, it just cannot be retried later.
    local: {
      getItem: key => { try { return window.localStorage.getItem(key); } catch { return null; } },
      setItem: (key, value) => { try { window.localStorage.setItem(key, value); } catch { /* optional */ } },
      removeItem: key => { try { window.localStorage.removeItem(key); } catch { /* optional */ } },
    },
    // Browsers without Web Locks refresh unserialized; a collision then ends in "refresh_conflict", which is retried.
    lock: task => (navigator.locks ? (navigator.locks.request('juple.web.refresh', task) as ReturnType<typeof task>) : task()),
    channel: channel && {
      post: message => channel.postMessage(message),
      listen: listener => {
        channel.onmessage = event => listener(event.data as TabMessage);
      },
    },
    currentUrl: () => window.location.href,
    navigate: url => {
      // Coming "back" from Google / Apple restores this page from memory with its spinner: start it over instead.
      window.addEventListener('pageshow', event => { if (event.persisted) window.location.reload(); }, { once: true });
      window.location.assign(url);
    },
    randomBytes: length => crypto.getRandomValues(new Uint8Array(length)),
    sha256: async text => new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text))),
  });
  browserSession = { key, session };
  return session;
}
