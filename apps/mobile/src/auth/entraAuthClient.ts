import {
  authorize,
  logout,
  refresh,
  type AppAuthError,
  type AuthorizeResult,
  type RefreshResult,
} from 'react-native-app-auth';
import i18n from '../i18n';
import { selectedEntraAuthConfig } from './entraAuthConfig';
import { signInLanguageParameters } from './signInLanguage';

export class EntraAuthError extends Error {
  constructor(message: string, readonly cause?: unknown) {
    super(message);
    this.name = 'EntraAuthError';
  }
}

/** OAuth token-exchange error codes (react-native-app-auth AppAuthError) that mean the session is truly invalid. */
const SESSION_INVALID_ERROR_CODES = new Set([
  'invalid_grant',
  'invalid_client',
  'unauthorized_client',
  'invalid_request',
]);

/**
 * Best-effort check for a session that must be discarded (revoked/expired refresh token),
 * as opposed to a transient network failure that should be retried later.
 */
export function isEntraSessionInvalidError(error: unknown): boolean {
  const code = (error as Partial<AppAuthError> | undefined)?.code;
  return typeof code === 'string' && SESSION_INVALID_ERROR_CODES.has(code);
}

/**
 * Forces a genuinely interactive sign-in: prompt=login makes Entra ignore any existing browser SSO
 * session. max_age asks for an authentication no older than the API's own recent-sign-in window
 * (RecentAuthentication.MaxAge, 5 minutes). It must not be 0: Entra is reported to cap the ID token's
 * exp at auth_time + max_age, so max_age=0 yields a token already expired on arrival, which AppAuth
 * correctly refuses ("ID Token expired") - see docs/auth-session-lifecycle.md. The server's auth_time
 * check stays the only proof; the app never treats a completed re-authentication as proof of anything.
 */
export const REAUTHENTICATION_PARAMETERS: Readonly<Record<string, string>> = {
  prompt: 'login',
  max_age: '300',
};

/**
 * The ordinary sign-in: prompt=login always shows the sign-in page (e-mail, then password, or 계정 만들기) and never
 * continues from a remembered browser session. The account picker's tiles are the browser's SSO cookies: a tile of an
 * account that was deleted or whose password was just reset sends Entra into consent screens and ends in a failed
 * sign-in, so no tile is ever offered. Someone who wants another account simply types its e-mail. Deliberately no
 * login_hint (it would pre-select one account) and no max_age; the same-account re-authentication above keeps its own
 * prompt=login / max_age / login_hint.
 */
export const SIGN_IN_PARAMETERS: Readonly<Record<string, string>> = {
  prompt: 'login',
};

/**
 * Runs the Authorization Code + PKCE flow against Microsoft Entra External ID.
 * Does not persist, log, or decode any token. Callers own what happens next.
 */
export async function authorizeWithEntra(
  additionalParameters?: Readonly<Record<string, string>>,
): Promise<AuthorizeResult> {
  const config = selectedEntraAuthConfig;
  // Only the interactive page speaks a language: the refresh below carries none.
  const parameters = { ...signInLanguageParameters(i18n.language), ...additionalParameters };

  try {
    return await authorize({
      issuer: config.issuer,
      serviceConfiguration: {
        authorizationEndpoint: config.authorizationEndpoint,
        tokenEndpoint: config.tokenEndpoint,
        endSessionEndpoint: config.endSessionEndpoint,
      },
      clientId: config.clientId,
      redirectUrl: config.redirectUrl,
      scopes: [...config.scopes],
      usePKCE: true,
      useNonce: true,
      // A fresh copy each call - the native side consumes/mutates the map it is handed.
      ...(Object.keys(parameters).length > 0 ? { additionalParameters: parameters } : {}),
    });
  } catch (error) {
    throw new EntraAuthError(
      'Microsoft Entra authorization failed. Check network connectivity and Entra app registration configuration.',
      error,
    );
  }
}

/**
 * Exchanges a stored refresh token for a new access token via react-native-app-auth's
 * official refresh API. Never performs a direct HTTP call to the token endpoint.
 */
export async function refreshEntraSession(
  refreshToken: string,
): Promise<RefreshResult> {
  const config = selectedEntraAuthConfig;

  try {
    return await refresh(
      {
        issuer: config.issuer,
        serviceConfiguration: {
          authorizationEndpoint: config.authorizationEndpoint,
          tokenEndpoint: config.tokenEndpoint,
          endSessionEndpoint: config.endSessionEndpoint,
        },
        clientId: config.clientId,
        redirectUrl: config.redirectUrl,
        scopes: [...config.scopes],
        usePKCE: true,
        useNonce: true,
      },
      { refreshToken },
    );
  } catch (error) {
    throw new EntraAuthError(
      'Microsoft Entra session refresh failed.',
      error,
    );
  }
}


/**
 * Ends the browser's Entra session (the sign-in cookies the account picker reads) for the account the ID token names.
 * Only used after the account was DELETED: the server deletes the Entra sign-in account too (and retries until Entra
 * confirms), but the browser's session cookie for it would otherwise linger - the picker keeps offering the deleted account
 * as "signed in" and, before the deletion lands, one tap could sign straight back in (an ordinary sign-out deliberately
 * keeps the picker, so a person can pick another account without clearing browser data). The post-logout redirect is the
 * app's already-registered redirect URI. Best effort and never throws: a cancelled or failed browser step changes nothing
 * about the local sign-out that already happened.
 */
export async function endEntraBrowserSession(idToken: string | null | undefined): Promise<boolean> {
  if (!idToken) {
    return false;
  }
  const config = selectedEntraAuthConfig;
  try {
    await logout(
      {
        issuer: config.issuer,
        serviceConfiguration: {
          authorizationEndpoint: config.authorizationEndpoint,
          tokenEndpoint: config.tokenEndpoint,
          endSessionEndpoint: config.endSessionEndpoint,
        },
        clientId: config.clientId,
      },
      { idToken, postLogoutRedirectUrl: config.redirectUrl },
    );
    return true;
  } catch {
    return false;
  }
}
