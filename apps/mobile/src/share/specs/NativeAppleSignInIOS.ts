import type { CodegenTypes, TurboModule } from 'react-native';
import { Platform, TurboModuleRegistry } from 'react-native';

/**
 * What Apple hands the app. The token and code are sent to the server once and never stored or logged; `user` is Apple's stable
 * identifier for this person in this app, kept with the session (secure storage) only to ask iOS about it later.
 */
export interface AppleCredential {
  readonly identityToken: string;
  readonly authorizationCode: string;
  readonly user: string;
}

/** 'unknown': iOS could not say. */
export type AppleCredentialState = 'authorized' | 'revoked' | 'notFound' | 'transferred' | 'unknown';

/**
 * iOS-only (null elsewhere; the "IOS" name suffix keeps it out of Android codegen): the system "Sign in with Apple" sheet
 * (ios/JupleMobile/JupleAppleSignInModule.mm). Rejects with code `user_cancelled` when the person closes it.
 */
export interface Spec extends TurboModule {
  /** `nonce` is the server's one-time value; Apple puts it into the identity token unchanged. */
  signIn(nonce: string): Promise<AppleCredential>;
  /** Resolves an AppleCredentialState (typed as string for codegen). */
  getCredentialState(userId: string): Promise<string>;
  /** iOS says the authorization was revoked while the app runs (ASAuthorizationAppleIDProvider.credentialRevokedNotification). */
  readonly onCredentialRevoked: CodegenTypes.EventEmitter<void>;
}

const nativeAppleSignInIOS = Platform.OS === 'ios' ? TurboModuleRegistry.get<Spec>('NativeAppleSignInIOS') : null;

export default nativeAppleSignInIOS;
