/**
 * The account's subscription as the server reports it in the bootstrap answer (POST /api/v1/users/me/bootstrap: `entitlement` and
 * `storeSubscription`) - a port of the mobile reading (apps/mobile/src/auth/userBootstrapApi.ts parse*, billing/subscriptionStatus.ts
 * describeSubscription). Read-only on the Web: buying happens in the Android app's Google Play flow; nothing here is decided by the
 * browser, and no date is ever computed - a date appears only when the server sent it.
 */

import { ApiHttpError } from './appApi.ts';

export type EntitlementStatus = 'trial' | 'active' | 'gracePeriod' | 'expired';
export type EntitlementReason = 'none' | 'cancelled' | 'billingIssue' | 'refunded' | 'paused';

export interface Entitlement {
  readonly programEnabled: boolean;
  readonly status: EntitlementStatus | null;
  readonly reason: EntitlementReason | null;
  readonly trialEndsAtUtc: string | null;
  readonly accessFrozenAtUtc: string | null;
  readonly canWrite: boolean;
  readonly complimentaryAccessEndsAtUtc?: string;
  /** When the server computed this entitlement - the base of the free membership's days left (never the browser clock). */
  readonly verifiedAtUtc?: string;
}

export interface StoreSubscription {
  readonly state: 'none' | 'active' | 'gracePeriod';
  /** Which store owns the live subscription; null when none is live or the server did not name it (an older server: never guessed). */
  readonly platform: 'google' | 'apple' | null;
  readonly currentPeriodEndsAtUtc: string | null;
  readonly autoRenewing: boolean | null;
  readonly startedAtUtc: string | null;
  readonly endedState: 'expired' | 'revoked' | null;
  readonly endedAtUtc: string | null;
}

export type DataRetentionPhase = 'billingHold' | 'readOnly' | 'deletionDue';

export interface DataRetention {
  readonly phase: DataRetentionPhase;
  readonly basis: 'paidAccessEnded' | 'trialEnded' | null;
  readonly accessEndedAtUtc: string | null;
  readonly deletionScheduledAtUtc: string | null;
  readonly nextNoticeAtUtc: string | null;
  readonly readOnly: boolean;
}

const ENTITLEMENT_STATUSES: readonly EntitlementStatus[] = ['trial', 'active', 'gracePeriod', 'expired'];
const ENTITLEMENT_REASONS: readonly EntitlementReason[] = ['none', 'cancelled', 'billingIssue', 'refunded', 'paused'];
const timestampOrNull = (value: unknown): string | null => (typeof value === 'string' && value.length > 0 ? value : null);

/** Additive bootstrap state; an absent/malformed/newer phase is ignored instead of guessed. */
export function parseDataRetention(raw: unknown): DataRetention | null {
  if (typeof raw !== 'object' || raw === null) return null;
  const value = raw as Record<string, unknown>;
  const phase = (['billingHold', 'readOnly', 'deletionDue'] as const).find(candidate => candidate === value.phase);
  if (!phase) return null;
  return {
    phase,
    basis: value.basis === 'paidAccessEnded' || value.basis === 'trialEnded' ? value.basis : null,
    accessEndedAtUtc: timestampOrNull(value.accessEndedAtUtc),
    deletionScheduledAtUtc: timestampOrNull(value.deletionScheduledAtUtc),
    nextNoticeAtUtc: timestampOrNull(value.nextNoticeAtUtc),
    readOnly: value.readOnly === true,
  };
}

export function parseDataExportEnabled(raw: unknown): boolean {
  return typeof raw === 'object' && raw !== null && (raw as Record<string, unknown>).enabled === true;
}

/** Absent or malformed = null; a status / reason this build does not know (a newer server) is null rather than guessed. */
export function parseEntitlement(raw: unknown): Entitlement | null {
  if (typeof raw !== 'object' || raw === null) {
    return null;
  }
  const value = raw as Record<string, unknown>;
  if (typeof value.programEnabled !== 'boolean' || typeof value.canWrite !== 'boolean') {
    return null;
  }
  const complimentaryAccessEndsAtUtc = timestampOrNull(value.complimentaryAccessEndsAtUtc);
  const verifiedAtUtc = timestampOrNull(value.verifiedAtUtc);
  return {
    programEnabled: value.programEnabled,
    status: ENTITLEMENT_STATUSES.find(status => status === value.status) ?? null,
    reason: ENTITLEMENT_REASONS.find(reason => reason === value.reason) ?? null,
    trialEndsAtUtc: timestampOrNull(value.trialEndsAtUtc),
    accessFrozenAtUtc: timestampOrNull(value.accessFrozenAtUtc),
    canWrite: value.canWrite,
    ...(complimentaryAccessEndsAtUtc ? { complimentaryAccessEndsAtUtc } : {}),
    ...(verifiedAtUtc ? { verifiedAtUtc } : {}),
  };
}

const DAY_MS = 24 * 60 * 60 * 1000;

/**
 * Whole days left of the free membership Juple granted (Admin) - the mobile describeComplimentaryAccess: the server's end measured at
 * the server's own instant, rounded up, at least 1 while it runs. Null without a live grant or readable server times.
 */
export function complimentaryDaysLeft(entitlement: Entitlement | null): number | null {
  if (!entitlement?.complimentaryAccessEndsAtUtc || !entitlement.verifiedAtUtc) {
    return null;
  }
  const endsAt = Date.parse(entitlement.complimentaryAccessEndsAtUtc);
  const now = Date.parse(entitlement.verifiedAtUtc);
  if (!Number.isFinite(endsAt) || !Number.isFinite(now) || endsAt <= now) {
    return null;
  }
  return Math.max(1, Math.ceil((endsAt - now) / DAY_MS));
}

/** Absent or unreadable = null; a state this build does not know is never guessed into "subscribed". */
export function parseStoreSubscription(raw: unknown): StoreSubscription | null {
  if (typeof raw !== 'object' || raw === null) {
    return null;
  }
  const value = raw as Record<string, unknown>;
  const state = (['none', 'active', 'gracePeriod'] as const).find(candidate => candidate === value.state);
  if (!state) {
    return null;
  }
  return {
    state,
    platform: value.platform === 'google' || value.platform === 'apple' ? value.platform : null,
    currentPeriodEndsAtUtc: timestampOrNull(value.currentPeriodEndsAtUtc),
    autoRenewing: typeof value.autoRenewing === 'boolean' ? value.autoRenewing : null,
    startedAtUtc: timestampOrNull(value.startedAtUtc),
    endedState: value.endedState === 'expired' || value.endedState === 'revoked' ? value.endedState : null,
    endedAtUtc: timestampOrNull(value.endedAtUtc),
  };
}

export type SubscriptionView =
  | { readonly kind: 'unknown' }
  | { readonly kind: 'none' }
  | { readonly kind: 'trial'; readonly endsAtUtc: string | null }
  | { readonly kind: 'active'; readonly startedAtUtc: string | null; readonly nextPaymentAtUtc: string | null }
  | { readonly kind: 'gracePeriod'; readonly startedAtUtc: string | null }
  | { readonly kind: 'canceled'; readonly startedAtUtc: string | null; readonly accessEndsAtUtc: string | null }
  | { readonly kind: 'expired'; readonly endedAtUtc: string | null }
  | { readonly kind: 'revoked'; readonly endedAtUtc: string | null };

/** The ONE thing said about the account's subscription - exactly the mobile describeSubscription. */
export function describeSubscription(storeSubscription: StoreSubscription | null, entitlement: Entitlement | null): SubscriptionView {
  if (storeSubscription?.state === 'active') {
    return storeSubscription.autoRenewing === false
      ? { kind: 'canceled', startedAtUtc: storeSubscription.startedAtUtc, accessEndsAtUtc: storeSubscription.currentPeriodEndsAtUtc }
      : {
          kind: 'active',
          startedAtUtc: storeSubscription.startedAtUtc,
          nextPaymentAtUtc: storeSubscription.autoRenewing === true ? storeSubscription.currentPeriodEndsAtUtc : null,
        };
  }
  if (storeSubscription?.state === 'gracePeriod') {
    return { kind: 'gracePeriod', startedAtUtc: storeSubscription.startedAtUtc };
  }
  if (!storeSubscription && !entitlement) {
    return { kind: 'unknown' };
  }
  if (entitlement?.programEnabled && entitlement.status === 'trial') {
    return { kind: 'trial', endsAtUtc: entitlement.trialEndsAtUtc };
  }
  if (storeSubscription?.endedState === 'revoked') {
    return { kind: 'revoked', endedAtUtc: storeSubscription.endedAtUtc };
  }
  if (storeSubscription?.endedState === 'expired') {
    return { kind: 'expired', endedAtUtc: storeSubscription.endedAtUtc };
  }
  if (!storeSubscription && entitlement?.programEnabled) {
    if (entitlement.status === 'active') {
      return { kind: 'active', startedAtUtc: null, nextPaymentAtUtc: null };
    }
    if (entitlement.status === 'gracePeriod') {
      return { kind: 'gracePeriod', startedAtUtc: null };
    }
    if (entitlement.status === 'expired' && entitlement.reason === 'refunded') {
      return { kind: 'revoked', endedAtUtc: entitlement.accessFrozenAtUtc };
    }
  }
  return { kind: 'none' };
}

/** Where a Google Play subscription is managed (mobile useSubscriptionStore PLAY_SUBSCRIPTIONS_URL) - a public Play page. */
export const PLAY_SUBSCRIPTIONS_URL = 'https://play.google.com/store/account/subscriptions';

/** The App Store's own subscription-management page (mobile useSubscriptionStore APP_STORE_SUBSCRIPTIONS_URL) - a public Apple page. */
export const APP_STORE_SUBSCRIPTIONS_URL = 'https://apps.apple.com/account/subscriptions';

/**
 * Whether the Web shows 구독 at all (the settings entry and its page): only while the server says the paid program is live
 * (bootstrap entitlement.programEnabled - the authoritative flag, the same one the mobile app reads). Before that there is nothing to
 * show or manage, and the Web never sells: no subscription or payment entry appears.
 */
export function isSubscriptionEntryShown(entitlement: Entitlement | null): boolean {
  return entitlement?.programEnabled === true;
}

/** The server's two answers to a content change it refuses for lack of access (403 + ProblemDetails code), as on mobile. */
export const SUBSCRIPTION_REQUIRED_CODE = 'subscriptionRequired';
export const OWNER_SUBSCRIPTION_REQUIRED_CODE = 'collectionOwnerSubscriptionRequired';

/** 'actor': this account's access ended; 'owner': the Collection's owner's did. Null for every other failure. */
export function subscriptionRefusalOf(error: unknown): 'actor' | 'owner' | null {
  if (!(error instanceof ApiHttpError) || error.status !== 403) {
    return null;
  }
  if (error.code === SUBSCRIPTION_REQUIRED_CODE) {
    return 'actor';
  }
  return error.code === OWNER_SUBSCRIPTION_REQUIRED_CODE ? 'owner' : null;
}

/**
 * Whether what ended is the FREE period (access ended at the trial end, and no store subscription is live or ever ended) - the mobile
 * isFreePeriodEnded. A lapsed paid membership is told its membership ended instead.
 */
export function isFreePeriodEnded(entitlement: Entitlement | null, storeSubscription: StoreSubscription | null): boolean {
  if (!entitlement?.programEnabled || entitlement.status !== 'expired' || !entitlement.trialEndsAtUtc || !entitlement.accessFrozenAtUtc) {
    return false;
  }
  if (storeSubscription && (storeSubscription.state !== 'none' || storeSubscription.endedState !== null)) {
    return false;
  }
  return Date.parse(entitlement.trialEndsAtUtc) === Date.parse(entitlement.accessFrozenAtUtc);
}
