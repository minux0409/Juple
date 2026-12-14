import { Platform } from 'react-native';
import { authorize } from 'react-native-app-auth';
import i18n from '../i18n';
import { apiConfig } from '../api/apiConfig';
import { requestApi } from '../api/apiClient';
import { getDeviceRegionalSettings } from '../device/regionalSettings';
import NativeAppleSignInIOS from '../share/specs/NativeAppleSignInIOS';
// The one "the sign-in service failed" error the session code already understands (the name predates the second service).
import { EntraAuthError } from './entraAuthClient';

/**
 * Juple's own sign-in (Google / Apple), against the authorization server built into the Juple API (docs/juple-sign-in.md).
 * Google (both platforms) and Apple (Android) run in the system browser - Custom Tabs / ASWebAuthenticationSession through
 * AppAuth, authorization code + PKCE, never a WebView. Apple on iOS is the system Sign in with Apple sheet. Tokens are never
 * logged; storing them is the session manager's job.
 */

export type SocialProvider = 'google' | 'apple';

/** Registered for juple-android / juple-ios in the API's configuration; the same scheme the app already owns. */
export const JUPLE_REDIRECT_URL = 'com.juple.app.auth://oauthredirect';

const SCOPES = ['offline_access', 'juple.api'];
const APPLE_NATIVE_GRANT = 'urn:juple:grant:apple_native';
const SHARE_SESSION_GRANT = 'urn:juple:grant:share_session';
const TOKEN_TIMEOUT_MS = 20_000;

export function jupleClientId(): string {
  return Platform.OS === 'ios' ? 'juple-ios' : 'juple-android';
}

export function jupleTokenEndpoint(): string {
  return `${requireBaseUrl()}/connect/token`;
}

function requireBaseUrl(): string {
  if (!apiConfig.baseUrl) {
    throw new EntraAuthError('The Juple API address is not configured.');
  }
  return apiConfig.baseUrl.replace(/\/+$/, '');
}

export interface JupleTokens {
  readonly accessToken: string;
  readonly accessTokenExpirationDate: string;
  readonly refreshToken: string;
  /** The iOS Sign in with Apple sheet only (see appleCredentialState.ts). */
  readonly appleUserId?: string;
}

/** Why a sign-in was refused, for the screens. 'cancelled' is the person's own choice and shows nothing. */
export type JupleSignInFailure = 'cancelled' | 'accountMismatch' | 'failed';

export function jupleSignInFailure(error: unknown): JupleSignInFailure {
  const candidates = [error, (error as { cause?: unknown } | null)?.cause];
  const text = candidates
    .map(candidate => {
      const { code, message } = (candidate ?? {}) as { code?: unknown; message?: unknown };
      return `${typeof code === 'string' ? code : ''} ${typeof message === 'string' ? message : ''}`;
    })
    .join(' ');
  if (/account_mismatch/.test(text)) {
    return 'accountMismatch';
  }
  // A cancel at Google / Apple comes back from the server as error_description=access_denied.
  return /access_denied|user_cancel|cancell?ed|dismiss/i.test(text) ? 'cancelled' : 'failed';
}

/** A cancel is normalised so every screen recognises it the way it already does (see signInErrors.ts). */
function signInError(error: unknown): EntraAuthError {
  const cause = jupleSignInFailure(error) === 'cancelled' ? Object.assign(new Error('User cancelled flow'), { code: 'user_cancelled' }) : error;
  return new EntraAuthError('Sign-in failed.', cause);
}

function regionalParameters(): Record<string, string> {
  try {
    return { juple_tz: getDeviceRegionalSettings().timeZoneId };
  } catch {
    return {};
  }
}

async function authorizeInBrowser(provider: SocialProvider, reauthenticationTicket?: string): Promise<JupleTokens> {
  const base = requireBaseUrl();
  const result = await authorize({
    serviceConfiguration: {
      authorizationEndpoint: `${base}/connect/authorize`,
      tokenEndpoint: `${base}/connect/token`,
    },
    clientId: jupleClientId(),
    redirectUrl: JUPLE_REDIRECT_URL,
    scopes: [...SCOPES],
    usePKCE: true,
    // Local development only (the API on this PC is plain http); a release build never allows it. Android's AppAuth refuses
    // an http token endpoint by crashing the app.
    ...(__DEV__ && base.startsWith('http://') ? { dangerouslyAllowInsecureHttpRequests: true } : {}),
    // No ID token is asked for (no openid scope): the access token is opaque and the account is read from the profile API.
    useNonce: false,
    additionalParameters: {
      provider,
      ui_locales: i18n.language,
      ...regionalParameters(),
      ...(reauthenticationTicket ? { juple_reauth: reauthenticationTicket } : {}),
    },
  });
  if (!result.accessToken || !result.refreshToken) {
    throw new EntraAuthError('The sign-in completed without the tokens required for a session.');
  }
  return {
    accessToken: result.accessToken,
    accessTokenExpirationDate: result.accessTokenExpirationDate,
    refreshToken: result.refreshToken,
  };
}

interface TokenResponse {
  readonly status: number;
  readonly body: {
    readonly access_token?: string;
    readonly refresh_token?: string;
    readonly expires_in?: number;
    readonly error?: string;
    readonly error_description?: string;
    readonly juple_reason?: string;
  };
}

/** A form POST to the token endpoint. Rejects only when no answer arrived. */
async function postToken(form: Record<string, string>): Promise<TokenResponse> {
  const endpoint = jupleTokenEndpoint();
  const abort = new AbortController();
  const timer = setTimeout(() => abort.abort(), TOKEN_TIMEOUT_MS);
  try {
    const response = await fetch(endpoint, {
      method: 'POST',
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
      body: Object.entries(form)
        .map(([key, value]) => `${encodeURIComponent(key)}=${encodeURIComponent(value)}`)
        .join('&'),
      signal: abort.signal,
    });
    let body: TokenResponse['body'] = {};
    try {
      body = (await response.json()) as TokenResponse['body'];
    } catch {
      // A refusal without a readable body (e.g. a proxy error page) is judged by its status alone.
    }
    return { status: response.status, body };
  } catch (cause) {
    throw new EntraAuthError('The Juple sign-in service could not be reached.', cause);
  } finally {
    clearTimeout(timer);
  }
}

function tokensFrom(response: TokenResponse): JupleTokens {
  const { access_token: accessToken, refresh_token: refreshToken, expires_in: expiresIn } = response.body;
  if (response.status !== 200 || !accessToken || !refreshToken) {
    throw new EntraAuthError('The Juple sign-in service refused the request.', {
      message: response.body.error_description ?? response.body.error ?? `status ${response.status}`,
    });
  }
  return {
    accessToken,
    refreshToken,
    accessTokenExpirationDate: new Date(Date.now() + (expiresIn ?? 600) * 1000).toISOString(),
  };
}

async function signInWithAppleSheet(reauthenticationTicket?: string): Promise<JupleTokens> {
  if (!NativeAppleSignInIOS) {
    throw new EntraAuthError('Sign in with Apple is not available on this device.');
  }
  const nonce = (await requestApi<{ nonce: string }>({ method: 'POST', path: '/api/v1/auth/apple/nonce' })).body?.nonce;
  if (!nonce) {
    throw new EntraAuthError('The Juple sign-in service returned no nonce.');
  }
  const credential = await NativeAppleSignInIOS.signIn(nonce);
  const tokens = tokensFrom(
    await postToken({
      grant_type: APPLE_NATIVE_GRANT,
      client_id: jupleClientId(),
      identity_token: credential.identityToken,
      apple_code: credential.authorizationCode,
      nonce,
      ui_locales: i18n.language,
      ...regionalParameters(),
      ...(reauthenticationTicket ? { juple_reauth: reauthenticationTicket } : {}),
    }),
  );
  return { ...tokens, appleUserId: credential.user };
}

/** One interactive sign-in (a first sign-in creates the account). `reauthenticationTicket`: it must be the same account again. */
export async function authorizeWithJuple(provider: SocialProvider, reauthenticationTicket?: string): Promise<JupleTokens> {
  try {
    return provider === 'apple' && Platform.OS === 'ios'
      ? await signInWithAppleSheet(reauthenticationTicket)
      : await authorizeInBrowser(provider, reauthenticationTicket);
  } catch (error) {
    throw signInError(error);
  }
}

/**
 * Rotates the stored refresh token (single use). The error's cause carries `code: 'invalid_grant'` - the session really is over -
 * only when the server says juple_reason=session_ended. Everything else (network, 5xx, 429, another 400) keeps the session.
 * refresh_conflict means this token was already used by another request: `reread` is asked for the token stored since, and only a
 * changed one is tried, once.
 */
export async function refreshJupleSession(refreshToken: string, reread: () => Promise<string | null>): Promise<JupleTokens> {
  const attempt = (token: string) => postToken({ grant_type: 'refresh_token', client_id: jupleClientId(), refresh_token: token });
  let response = await attempt(refreshToken);
  if (response.body.juple_reason === 'refresh_conflict') {
    const latest = await reread();
    if (latest && latest !== refreshToken) {
      response = await attempt(latest);
    }
  }
  if (response.body.juple_reason === 'session_ended') {
    throw new EntraAuthError('The Juple session has ended.', { code: 'invalid_grant' });
  }
  return tokensFrom(response);
}

/** What a fresh sign-in may then be used for - once, and only for this (server: AuthSessionController). */
export type SensitiveActionPurpose = 'deleteAccount' | 'dataExport' | 'collectionLockReset';

/** A one-time ticket for "prove it is still you" - goes into the next authorizeWithJuple. */
export async function requestReauthenticationTicket(accessToken: string, purpose: SensitiveActionPurpose): Promise<string> {
  const ticket = (await requestApi<{ ticket: string }>({ method: 'POST', path: '/api/v1/auth/reauthentication', accessToken, body: { purpose } })).body?.ticket;
  if (!ticket) {
    throw new EntraAuthError('The Juple sign-in service returned no ticket.');
  }
  return ticket;
}

/** Ends this session (and the Share extension's) on the server. Best effort: signing out of the device never depends on it. */
export async function endJupleSessionBestEffort(accessToken: string): Promise<void> {
  try {
    await requestApi({ method: 'POST', path: '/api/v1/auth/logout', accessToken, timeoutMs: 5_000 });
  } catch {
    // Offline or already ended: the tokens are removed from the device either way.
  }
}

/** A second, restricted session (saving shared links only) for the iOS Share extension. Returns its refresh token. */
export async function issueShareSessionToken(accessToken: string): Promise<string> {
  return tokensFrom(await postToken({ grant_type: SHARE_SESSION_GRANT, client_id: jupleClientId(), subject_token: accessToken })).refreshToken;
}
