import NativeAppleSignInIOS from '../share/specs/NativeAppleSignInIOS';
import { loadAuthSession } from './session/authSessionStorage';
import { isJupleSignIn } from './signInMode';

/**
 * Sign in with Apple on iOS (TN3194): whether the authorization behind the stored session still stands. Only a clear "revoked" or
 * "not found" from iOS counts; transferred, unknown, an error or a session that did not come from the Apple sheet keep the person
 * signed in. Always false elsewhere (there is no native module).
 */
export async function isAppleCredentialGone(): Promise<boolean> {
  if (!NativeAppleSignInIOS || !canCheckAppleCredential()) {
    return false;
  }
  try {
    const appleUserId = await storedAppleUserId();
    if (!appleUserId) {
      return false;
    }
    const state = await NativeAppleSignInIOS.getCredentialState(appleUserId);
    // Another sign-in may have replaced the session while iOS answered.
    return (state === 'revoked' || state === 'notFound') && (await storedAppleUserId()) === appleUserId;
  } catch {
    return false;
  }
}

async function storedAppleUserId(): Promise<string | undefined> {
  const session = await loadAuthSession();
  return session?.provider === 'apple' ? session.appleUserId : undefined;
}

/** Whether there is anything to ask: an iOS build with Juple's own sign-in. */
export function canCheckAppleCredential(): boolean {
  return Boolean(NativeAppleSignInIOS) && isJupleSignIn();
}

/** iOS's own notice that the authorization was revoked. Returns an unsubscribe function. */
export function onAppleCredentialRevoked(listener: () => void): () => void {
  const subscription = NativeAppleSignInIOS?.onCredentialRevoked?.(listener);
  return () => subscription?.remove();
}
