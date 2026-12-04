import { useSyncExternalStore } from 'react';
import { ApiError } from '../api/ApiError';

/**
 * Where the signed-in account stands with the current Terms, readable outside the navigator (Push handling) and from the plain API
 * client. No React tree is needed to report: a Headless JS task reports too, and simply has nobody listening.
 *   cleared    the current Terms are accepted: background reads (the bell) may run.
 *   reconsent  accepted before, but the server now asks again: the Agreement is shown over the open screens.
 */
let cleared = false;
let reconsent = false;
const listeners = new Set<() => void>();
const requiredListeners = new Set<() => void>();

export function setTermsGate(next: { readonly cleared: boolean; readonly reconsent: boolean }): void {
  if (next.cleared === cleared && next.reconsent === reconsent) {
    return;
  }
  cleared = next.cleared;
  reconsent = next.reconsent;
  for (const listener of [...listeners]) {
    listener();
  }
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

const getCleared = () => cleared;

export function useTermsCleared(): boolean {
  return useSyncExternalStore(subscribe, getCleared, getCleared);
}

export function isTermsReconsentPending(): boolean {
  return reconsent;
}

/** Whether a failure is the server asking for the current Terms first. */
export function isTermsRequiredError(error: unknown): boolean {
  return error instanceof ApiError && error.kind === 'forbidden' && error.code === 'termsAcceptanceRequired';
}

/** The server refused a request for the missing agreement. Many requests may report at once: the listener de-duplicates. */
export function reportTermsRequired(): void {
  for (const listener of [...requiredListeners]) {
    listener();
  }
}

export function subscribeTermsRequired(listener: () => void): () => void {
  requiredListeners.add(listener);
  return () => {
    requiredListeners.delete(listener);
  };
}
