import * as Keychain from 'react-native-keychain';
import { clearShareExtensionSession, mirrorShareExtensionSession } from '../../share/shareExtensionSession';
import { isJupleSignIn } from '../signInMode';
import type { AuthSession } from './authSessionTypes';

/**
 * The session lives in the iOS Keychain / an Android Keystore-encrypted store (react-native-keychain) - never AsyncStorage,
 * SharedPreferences, UserDefaults or a file.
 */

/** Dedicated Keychain/Keystore service for the Microsoft Entra session; never shared with other data. */
const ENTRA_SESSION_SERVICE = 'com.juple.app.auth.session';
/** The Juple (Google / Apple) session has its own, so one service's refresh token is never sent to the other. */
const JUPLE_SESSION_SERVICE = 'com.juple.app.auth.juple';

/** Fixed internal identifier; never a user email or other personal identifier. */
const SESSION_USERNAME = 'juple-mobile-session';

export async function saveAuthSession(session: AuthSession): Promise<void> {
  if (isJupleSignIn()) {
    await Keychain.setGenericPassword(SESSION_USERNAME, JSON.stringify({ refreshToken: session.refreshToken, provider: session.provider, appleUserId: session.appleUserId }), {
      service: JUPLE_SESSION_SERVICE,
      // Readable by a background task after a restart; never in a backup or on another device.
      accessible: Keychain.ACCESSIBLE.AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY,
    });
    // The Share extension never gets this token: it has a restricted session of its own (shareExtensionSession.ts).
    return;
  }
  await Keychain.setGenericPassword(SESSION_USERNAME, JSON.stringify(session), {
    service: ENTRA_SESSION_SERVICE,
  });
  // iOS: the Share extension's own copy follows every stored session (see shareExtensionSession.ts).
  await mirrorShareExtensionSession(session.refreshToken);
}

export async function loadAuthSession(): Promise<AuthSession | null> {
  const juple = isJupleSignIn();
  const credentials = await Keychain.getGenericPassword({
    service: juple ? JUPLE_SESSION_SERVICE : ENTRA_SESSION_SERVICE,
  });

  if (!credentials) {
    if (juple) {
      // An update from an Entra build: that session (and the extension's copy of it) must not keep working on this device.
      await removeEntraLeftovers();
    }
    return null;
  }

  try {
    const parsed = JSON.parse(credentials.password) as Partial<AuthSession>;
    if (!parsed.refreshToken) {
      return null;
    }
    if (juple) {
      return {
        refreshToken: parsed.refreshToken,
        provider: parsed.provider,
        ...(parsed.appleUserId ? { appleUserId: parsed.appleUserId } : {}),
      };
    }
    // A session restored after an update that predates the Share extension gets its copy too (no-op when unchanged).
    await mirrorShareExtensionSession(parsed.refreshToken);
    return { refreshToken: parsed.refreshToken, idToken: parsed.idToken };
  } catch {
    return null;
  }
}

async function removeEntraLeftovers(): Promise<void> {
  if (await Keychain.getGenericPassword({ service: ENTRA_SESSION_SERVICE })) {
    await Keychain.resetGenericPassword({ service: ENTRA_SESSION_SERVICE });
    await clearShareExtensionSession();
  }
}

export async function clearAuthSession(): Promise<void> {
  if (isJupleSignIn()) {
    await Keychain.resetGenericPassword({ service: JUPLE_SESSION_SERVICE });
  }
  await Keychain.resetGenericPassword({ service: ENTRA_SESSION_SERVICE });
  await clearShareExtensionSession();
}
