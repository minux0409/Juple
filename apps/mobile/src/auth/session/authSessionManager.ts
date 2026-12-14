import {
  refreshEntraSession,
  isEntraSessionInvalidError,
  EntraAuthError,
} from '../entraAuthClient';
import { refreshJupleSession } from '../jupleAuthClient';
import { isJupleSignIn } from '../signInMode';
import { clearShareExtensionSession, ensureJupleShareSession } from '../../share/shareExtensionSession';
import { AuthSessionError } from './authSessionErrors';
import { clearAuthSession, loadAuthSession, saveAuthSession } from './authSessionStorage';

/**
 * Owns the auth session lifecycle - Microsoft Entra, or Juple's own sign-in when the build uses it (see signInMode.ts) (in-memory access token cache, secure
 * refresh-token storage, refresh/single-flight, session invalidation) without
 * depending on React. Callable from any context, including a future
 * Headless JS task with no mounted React tree.
 */

const ACCESS_TOKEN_REFRESH_SKEW_MS = 60_000;

export interface AuthorizedSession {
  readonly accessToken: string;
  readonly accessTokenExpirationDate: string;
  readonly refreshToken: string;
  readonly idToken?: string;
  readonly provider?: 'google' | 'apple';
  readonly appleUserId?: string;
}

/**
 * The two real sub-phases refreshAccessToken() below goes through on a cold start (reading the
 * persisted session, then the network round trip to Entra) - exposed via GetValidAccessTokenOptions
 * so the Startup Progress UI (see auth/bootstrapProgress.ts) can show determinate progress driven by
 * these actual transitions instead of a fake timer.
 */
export type SessionRestoreStep = 'sessionRestore' | 'entraRefresh';

export interface GetValidAccessTokenOptions {
  readonly forceRefresh?: boolean;
  readonly onStep?: (step: SessionRestoreStep) => void;
}

let accessToken: string | null = null;
let accessTokenExpirationDate: string | null = null;
/** The most recently known idToken - only for reading display-only claims client-side (see idTokenClaims.ts), never used for API authorization. */
let cachedIdToken: string | null = null;
let refreshInFlight: Promise<string> | null = null;
/**
 * Counts session replacements (an interactive sign-in saved, or the session cleared). A refresh that started under an older
 * generation must not write its result: on iOS, closing the sign-in sheet of a re-authentication brings the app back to the
 * foreground, whose session check starts a forced refresh with the OLD refresh token - and when that refresh finished after the new
 * sign-in was saved, it put back an access token from the old sign-in (old auth_time) and the old refresh token chain, so the
 * server kept answering "sign in again" for the lock password, again and again.
 */
let sessionGeneration = 0;
/** Interactive sign-ins (the Entra sheet) currently on screen - see runInteractiveSignIn. */
let interactiveSignIns = 0;
const sessionInvalidatedListeners = new Set<() => void>();

function isAccessTokenUsable(expirationDate: string | null): boolean {
  if (!expirationDate) {
    return false;
  }

  const expirationMs = Date.parse(expirationDate);
  return (
    Number.isFinite(expirationMs) &&
    expirationMs > Date.now() + ACCESS_TOKEN_REFRESH_SKEW_MS
  );
}

function setCachedAccessToken(token: string, expirationDate: string): void {
  accessToken = token;
  accessTokenExpirationDate = expirationDate;
}

function clearCachedAccessToken(): void {
  accessToken = null;
  accessTokenExpirationDate = null;
}

async function clearSessionInternal(): Promise<void> {
  sessionGeneration += 1;
  await clearAuthSession().catch(() => undefined);
  clearCachedAccessToken();
  cachedIdToken = null;
}

/** The most recently known idToken (from sign-in, refresh, or the persisted session), or null if never available. */
export function getCachedIdToken(): string | null {
  return cachedIdToken;
}

function notifySessionInvalidated(): void {
  for (const listener of sessionInvalidatedListeners) {
    listener();
  }
}

/** Subscribes to session invalidation (revoked/expired refresh token). Returns an unsubscribe function. */
export function onSessionInvalidated(listener: () => void): () => void {
  sessionInvalidatedListeners.add(listener);
  return () => {
    sessionInvalidatedListeners.delete(listener);
  };
}

/** Persists a freshly authorized session (interactive sign-in) and caches its access token in memory. */
export async function saveAuthorizedSession(
  session: AuthorizedSession,
): Promise<void> {
  sessionGeneration += 1;
  setCachedAccessToken(session.accessToken, session.accessTokenExpirationDate);
  cachedIdToken = session.idToken ?? cachedIdToken;
  await saveAuthSession({
    refreshToken: session.refreshToken,
    idToken: session.idToken,
    ...(session.provider ? { provider: session.provider } : {}),
    ...(session.appleUserId ? { appleUserId: session.appleUserId } : {}),
  });
  if (isJupleSignIn()) {
    // A new interactive sign-in: whatever the Share extension held belongs to the previous one.
    await clearShareExtensionSession();
    ensureJupleShareSession(session.accessToken).catch(() => undefined);
  }
}

/**
 * Runs an interactive sign-in (the Entra sign-in sheet) and marks it as in progress until it settles, success or not. While one is
 * on screen nothing else should start token work for the session it is about to replace: on iOS the sheet's own system prompt
 * makes the app inactive and active again, which used to start the foreground session check's forced refresh in the middle of the
 * sign-in (see isInteractiveSignInInProgress, AuthContext's session validator).
 */
export async function runInteractiveSignIn<T>(signIn: () => Promise<T>): Promise<T> {
  interactiveSignIns += 1;
  try {
    return await signIn();
  } finally {
    interactiveSignIns -= 1;
  }
}

/** An interactive sign-in is on screen right now (see runInteractiveSignIn). */
export function isInteractiveSignInInProgress(): boolean {
  return interactiveSignIns > 0;
}

/** Clears the secure session and the in-memory access token (logout). */
export async function clearSession(): Promise<void> {
  await clearSessionInternal();
}

async function refreshAccessToken(onStep?: (step: SessionRestoreStep) => void): Promise<string> {
  if (refreshInFlight) {
    return refreshInFlight;
  }

  const generation = sessionGeneration;
  /** A newer session was saved (or the session cleared) while this refresh ran: its result belongs to the replaced session. */
  const superseded = () => generation !== sessionGeneration;
  /** What a superseded refresh hands its callers instead of its own (older) token. */
  const currentSessionToken = () => {
    if (accessToken && isAccessTokenUsable(accessTokenExpirationDate)) {
      return accessToken;
    }
    throw new AuthSessionError('sessionUnavailable');
  };

  const refreshPromise = (async () => {
    onStep?.('sessionRestore');
    const session = await loadAuthSession();
    if (superseded()) {
      return currentSessionToken();
    }
    if (!session) {
      throw new AuthSessionError('sessionUnavailable');
    }
    // Populates the in-memory cache from the persisted session on a cold start, even before this
    // refresh call itself resolves - so getCachedIdToken() works right after app launch/restore.
    cachedIdToken = session.idToken ?? cachedIdToken;

    try {
      onStep?.('entraRefresh');
      const juple = isJupleSignIn();
      const result: { accessToken: string; accessTokenExpirationDate: string; refreshToken?: string | null; idToken?: string } = juple
        ? await refreshJupleSession(session.refreshToken, async () => (await loadAuthSession())?.refreshToken ?? null)
        : await refreshEntraSession(session.refreshToken);
      if (superseded()) {
        return currentSessionToken();
      }
      if (!result.accessToken) {
        throw new Error('Entra refresh completed without an access token.');
      }

      if (result.refreshToken) {
        const idToken = result.idToken ?? session.idToken;
        // Started with no await after the check above, so a newer sign-in's own write is queued after this one and wins.
        await saveAuthSession({
          refreshToken: result.refreshToken,
          idToken,
          ...(session.provider ? { provider: session.provider } : {}),
          ...(session.appleUserId ? { appleUserId: session.appleUserId } : {}),
        });
        if (superseded()) {
          return currentSessionToken();
        }
        cachedIdToken = idToken ?? cachedIdToken;
      }

      setCachedAccessToken(result.accessToken, result.accessTokenExpirationDate);
      if (juple) {
        // Reissues the Share extension's session when it is missing or old (a cheap Keychain read otherwise).
        ensureJupleShareSession(result.accessToken).catch(() => undefined);
      }
      return result.accessToken;
    } catch (caughtError) {
      if (superseded()) {
        // The OLD session's refresh failed after it was replaced: that says nothing about the new session.
        return currentSessionToken();
      }
      const cause =
        caughtError instanceof EntraAuthError
          ? caughtError.cause
          : caughtError;
      // Juple: a re-authentication ends the previous session on the server before its tokens reach the app. While that sign-in is
      // still on screen, the old session's end is expected and says nothing about the person being signed out.
      if (isEntraSessionInvalidError(cause) && !(isJupleSignIn() && isInteractiveSignInInProgress())) {
        await clearSessionInternal();
        notifySessionInvalidated();
      }

      throw caughtError;
    }
  })();

  refreshInFlight = refreshPromise;
  try {
    return await refreshPromise;
  } finally {
    if (refreshInFlight === refreshPromise) {
      refreshInFlight = null;
    }
  }
}

/**
 * Returns a usable access token: the cached token when it is still valid outside the
 * 60s safety window, otherwise refreshes using the stored session. Concurrent callers
 * share a single in-flight refresh.
 */
export async function getValidAccessToken(
  options: GetValidAccessTokenOptions = {},
): Promise<string> {
  if (
    !options.forceRefresh &&
    accessToken &&
    isAccessTokenUsable(accessTokenExpirationDate)
  ) {
    return accessToken;
  }

  return refreshAccessToken(options.onStep);
}
