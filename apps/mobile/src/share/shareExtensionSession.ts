import { Platform } from 'react-native';
import * as Keychain from 'react-native-keychain';
import { apiConfig } from '../api/apiConfig';
import { selectedEntraAuthConfig } from '../auth/entraAuthConfig';
import { issueShareSessionToken, jupleClientId, jupleTokenEndpoint } from '../auth/jupleAuthClient';
import { publicWebConfig } from '../config/publicWebConfig';

/**
 * iOS only: what the Juple Share extension (ios/JupleShareExtension) needs to save a shared link to the signed-in account - read by
 * its ShareSession.swift. One Keychain item in the App Group's access group (the extension cannot read the app's own items):
 *  - the current refresh token, so the extension can get a short-lived access token for that one share (it never writes back);
 *  - the public settings that go with it: the same Entra token endpoint / client / scopes and API address the app uses, the web host.
 * The above is version 1 (Microsoft Entra). With Juple's own sign-in the item is version 2 and holds NOT the app's token but a
 * second, restricted session issued for the extension (it can only save shared links, ends with the app's session). That token is
 * single-use, so the extension writes the rotated one back; the app only replaces the item when it is missing or old.
 *
 * Written whenever the app stores a session (sign-in, token renewal) and on start (so an update keeps working without signing in
 * again); deleted with the app's own session on every sign-out, so the extension never saves to an account that left - and a
 * different account signing in replaces it. Device-only and readable after the first unlock (no backup / other device).
 */

const SERVICE = 'com.juple.app.share-extension.session';
const USERNAME = 'juple-share-extension-session';
/** The App Group the app and the extension share (JupleMobile.entitlements / JupleShareExtension.entitlements). */
export const SHARE_EXTENSION_ACCESS_GROUP = 'group.com.juple.app';

let lastMirroredRefreshToken: string | null = null;
/** Bumped by every clear: a share session still being issued for the session that just left is thrown away. */
let generation = 0;
let issuingGeneration: number | null = null;
/** An unused share session expires after 60 days, so one this old is replaced while the app is in use. */
const SHARE_SESSION_MAX_AGE_SECONDS = 30 * 24 * 60 * 60;

/** What the extension reads (version 1). Exported for tests; nothing else should build it. */
export function shareExtensionSessionPayload(refreshToken: string): string {
  return JSON.stringify({
    version: 1,
    refreshToken,
    tokenEndpoint: selectedEntraAuthConfig.tokenEndpoint,
    clientId: selectedEntraAuthConfig.clientId,
    scopes: [...selectedEntraAuthConfig.scopes],
    apiBaseUrl: apiConfig.baseUrl ?? '',
    publicWebHost: publicWebConfig.host ?? null,
  });
}

/** Stores (or replaces) the extension's copy. Best effort: a failure only means the extension asks to open the app. */
export async function mirrorShareExtensionSession(refreshToken: string): Promise<void> {
  if (Platform.OS !== 'ios' || !refreshToken || !apiConfig.baseUrl || refreshToken === lastMirroredRefreshToken) {
    return;
  }
  try {
    await Keychain.setGenericPassword(USERNAME, shareExtensionSessionPayload(refreshToken), {
      service: SERVICE,
      accessGroup: SHARE_EXTENSION_ACCESS_GROUP,
      accessible: Keychain.ACCESSIBLE.AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY,
    });
    lastMirroredRefreshToken = refreshToken;
  } catch {
    // The extension then treats the person as signed out and hands the link to the app - never an error here.
  }
}

function isRecentJupleShareSession(payload: string, nowSeconds: number): boolean {
  try {
    const parsed = JSON.parse(payload) as { version?: unknown; refreshedAt?: unknown };
    return parsed.version === 2 && typeof parsed.refreshedAt === 'number' && nowSeconds - parsed.refreshedAt < SHARE_SESSION_MAX_AGE_SECONDS;
  } catch {
    return false;
  }
}

/**
 * Juple sign-in: gives the extension its own restricted session unless it already has a recent one. Best effort - without one the
 * extension keeps the link and asks to open Juple.
 */
export async function ensureJupleShareSession(accessToken: string): Promise<void> {
  if (Platform.OS !== 'ios' || !apiConfig.baseUrl || issuingGeneration === generation) {
    return;
  }
  const started = generation;
  issuingGeneration = started;
  try {
    const existing = await Keychain.getGenericPassword({ service: SERVICE, accessGroup: SHARE_EXTENSION_ACCESS_GROUP });
    const now = Math.floor(Date.now() / 1000);
    if (existing && isRecentJupleShareSession(existing.password, now)) {
      return;
    }
    const refreshToken = await issueShareSessionToken(accessToken);
    if (started !== generation) {
      return;
    }
    await Keychain.setGenericPassword(
      USERNAME,
      JSON.stringify({
        version: 2,
        refreshToken,
        tokenEndpoint: jupleTokenEndpoint(),
        clientId: jupleClientId(),
        scopes: [],
        apiBaseUrl: apiConfig.baseUrl,
        publicWebHost: publicWebConfig.host ?? null,
        refreshedAt: now,
      }),
      { service: SERVICE, accessGroup: SHARE_EXTENSION_ACCESS_GROUP, accessible: Keychain.ACCESSIBLE.AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY },
    );
  } catch {
    // Offline, rate limited or the Keychain refused: the next token refresh tries again.
  } finally {
    if (issuingGeneration === started) {
      issuingGeneration = null;
    }
  }
}

/** Removes the extension's copy (every sign-out / session loss). */
export async function clearShareExtensionSession(): Promise<void> {
  lastMirroredRefreshToken = null;
  generation += 1;
  if (Platform.OS !== 'ios') {
    return;
  }
  try {
    await Keychain.resetGenericPassword({ service: SERVICE, accessGroup: SHARE_EXTENSION_ACCESS_GROUP });
  } catch {
    // Nothing stored, or the Keychain is unavailable: nothing to remove.
  }
}
