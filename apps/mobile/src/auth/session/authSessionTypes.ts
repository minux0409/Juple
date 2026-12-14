/**
 * Minimal payload persisted in secure storage to restore a session.
 * Never include the access token here; it stays in memory only.
 */
export interface AuthSession {
  readonly refreshToken: string;
  /** Entra only: for display claims and the same-account check of a re-authentication. */
  readonly idToken?: string;
  /** Juple sign-in only: which button signed this session in, so a re-authentication uses the same one. */
  readonly provider?: 'google' | 'apple';
  /** Sign in with Apple on iOS only: Apple's identifier for the person, to ask iOS whether the authorization still stands. */
  readonly appleUserId?: string;
}
