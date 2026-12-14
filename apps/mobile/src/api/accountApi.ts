import { ApiError } from './ApiError';
import type { AuthenticatedApiRequest } from './useAuthenticatedApi';

export interface AccountDeletionOutcome {
  /** The account signed in with Apple and Apple's authorization may still exist: tell the person how to remove it. */
  readonly appleManualRevocationAdvised: boolean;
}

/**
 * Permanently deletes the current user's Juple account and all data Juple owns for it (Backend
 * AccountController/IDeleteAccountService). Not soft delete, not recoverable. A 'conflict' (409)
 * means the identity no longer resolves to a Juple user - already deleted by an earlier call
 * (e.g. a retried tap after a lost response) - so it is treated as a no-op success, the same way
 * unregisterPushDevice already treats a 404 as a no-op.
 */
export async function deleteAccount(request: AuthenticatedApiRequest): Promise<AccountDeletionOutcome> {
  try {
    const response = await request<{ appleManualRevocationAdvised?: boolean } | undefined>({
      method: 'DELETE',
      path: '/api/v1/account',
    });
    return { appleManualRevocationAdvised: response.body?.appleManualRevocationAdvised === true };
  } catch (error) {
    if (error instanceof ApiError && error.kind === 'conflict') {
      return { appleManualRevocationAdvised: false };
    }
    throw error;
  }
}
