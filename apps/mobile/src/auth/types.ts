import type { MobileVersionPolicy } from '../appUpdate/versionPolicy';
import type { GetValidAccessTokenOptions, SessionRestoreStep } from './session/authSessionManager';

export type { SessionRestoreStep };

export type BackendAuthStatus =
  | 'notChecked'
  | 'checking'
  | 'valid'
  | 'unauthorized'
  | 'forbidden'
  | 'unavailable';

export type UserBootstrapStatus =
  | 'notStarted'
  | 'checking'
  | 'ready'
  | 'invalidDeviceSettings'
  /** No Juple account exists yet and this sign-in is too old to create one (see bootstrapCurrentUser / AuthContext). */
  | 'signInRequired'
  | 'unavailable';

/** The current user's entitlement tier, as returned by the bootstrap endpoint (see userBootstrapApi.ts) - matches backend UserPlan.ToString() exactly. */
export type UserPlan = 'Free' | 'Plus';

/** What the backend says the account may do (see Entitlement in backend/Juple.Domain/Billing) - presentation state only: the backend decides every write. */
export type EntitlementStatus = 'trial' | 'active' | 'gracePeriod' | 'expired';

/** Why the status is what it is - copy only, never access. */
export type EntitlementReason = 'none' | 'cancelled' | 'billingIssue' | 'refunded' | 'paused';

/**
 * The bootstrap `entitlement` object. While the subscription program is not launched (`programEnabled` false) `status` and
 * `reason` are null and `canWrite` is true - that is NOT "active": nothing is restricted and nothing should be shown.
 * Typed here for later (R39-D) use; no screen reads it yet, so today's behavior is unchanged.
 */
/**
 * Whether the account owns a verified store subscription - a DIFFERENT fact from the Entitlement (is a subscription required / granted):
 * with the program off the entitlement says "not required" while the account may well pay. Presentation state only; the server decides.
 * No token, order id or internal id is ever part of it.
 */
export type StoreSubscriptionState = 'none' | 'active' | 'gracePeriod';

export interface StoreSubscription {
  readonly state: StoreSubscriptionState;
  /** The store that holds it while owned ('google' = Google Play, 'apple' = the App Store); null otherwise (or a store this build does not know). */
  readonly platform: 'google' | 'apple' | null;
  readonly productId: string | null;
  /** The base plan from the verified Google Play purchase, when available. */
  readonly basePlanId?: string;
  /** When the paid period ends (server time); null when not owned. */
  readonly currentPeriodEndsAtUtc: string | null;
  /** false: cancelled, will not renew. null: not said. */
  readonly autoRenewing: boolean | null;
  /** The store's own subscription start time (as last verified by the Backend); null when not reported. Never derived. */
  readonly startedAtUtc: string | null;
  /** How the last subscription ended when none is owned now ('expired' also covers on hold / paused); null otherwise. Descriptive only. */
  readonly endedState: 'expired' | 'revoked' | null;
  /** When that subscription's access ended; null when unknown or not applicable. */
  readonly endedAtUtc: string | null;
}

export interface Entitlement {
  readonly programEnabled: boolean;
  readonly status: EntitlementStatus | null;
  readonly reason: EntitlementReason | null;
  readonly trialStartedAtUtc: string | null;
  readonly trialEndsAtUtc: string | null;
  readonly currentPeriodEndsAtUtc: string | null;
  /** Set only while expired: the instant live access ended. */
  readonly accessFrozenAtUtc: string | null;
  readonly canWrite: boolean;
  readonly complimentaryAccessEndsAtUtc?: string;
  /** When the server computed this - the base of any later offline-cache window (never device time). */
  readonly verifiedAtUtc: string | null;
}

export interface AuthState {
  readonly isInitializing: boolean;
  readonly isSigningIn: boolean;
  readonly isAuthenticated: boolean;
  readonly error: string | null;
  readonly backendAuthStatus: BackendAuthStatus;
  readonly userBootstrapStatus: UserBootstrapStatus;
  /** Only meaningful before backendAuthStatus leaves 'notChecked' - see bootstrapProgress.ts. */
  readonly sessionRestoreStep: SessionRestoreStep;
  /** Null until userBootstrapStatus reaches 'ready' at least once - never guessed/defaulted client-side. Legacy: mirrors the backend's retained UserPlan field only - no screen may branch on it (every active user gets the same features; see docs/product-overview.md). */
  readonly plan: UserPlan | null;
  /** Null until bootstrap reaches 'ready' at least once, or when the backend (an older one) sent none. Never guessed client-side; nothing branches on it yet. */
  readonly entitlement: Entitlement | null;
  /** Null until bootstrap reaches 'ready', or when the backend (an older one) sent none - never guessed. Separate from `entitlement`. */
  readonly storeSubscription: StoreSubscription | null;
  /** The server's app-version policy from the last successful bootstrap (see appUpdate/versionPolicy.ts). Null: none received or not understood - which never prompts or blocks. */
  readonly mobileVersionPolicy?: MobileVersionPolicy | null;
  /** The account's place in the data retention policy - null whenever nothing is scheduled (billing off, policy not in effect, live access). Presentation only. */
  readonly dataRetention?: DataRetention | null;
  /** Whether the server offers the data export (DataExport:Enabled). False until the bootstrap says otherwise. */
  readonly dataExportEnabled?: boolean;
  /**
   * True only from the bootstrap response that CREATED this account and gave it its own fresh free period (the server's rule). The
   * one-time welcome reads it; every later bootstrap - and every other device - answers false. See billing/welcomeTrialStore.ts.
   */
  readonly newAccountTrialGranted?: boolean;
  /**
   * Whether this account is offered the membership purchase (the server's MembershipOffer): everyone once the program is launched, and
   * before that only the server's preview accounts (App Review, internal testers). It starts no trial and restricts nothing - those stay
   * `entitlement.programEnabled`. False from an older server.
   */
  readonly membershipOffered?: boolean;
}

/**
 * The post-subscription data retention state (see DataRetentionResponse in the backend's bootstrap). billingHold: a payment is being
 * retried or the subscription is paused (read-only, no dates); readOnly: saved data is kept read-only until deletionScheduledAtUtc;
 * deletionDue: that date has passed. Every date is the server's; the app computes none.
 */
export type DataRetentionPhase = 'billingHold' | 'readOnly' | 'deletionDue';

export interface DataRetention {
  readonly phase: DataRetentionPhase;
  readonly basis: 'paidAccessEnded' | 'trialEnded' | null;
  readonly accessEndedAtUtc: string | null;
  readonly deletionScheduledAtUtc: string | null;
  readonly nextNoticeAtUtc: string | null;
  readonly readOnly: boolean;
}

export type { GetValidAccessTokenOptions };

export interface AuthContextValue extends AuthState {
  /** Juple sign-in: the chosen button (required there). Microsoft Entra ignores it - its own page asks. */
  signIn: (provider?: 'google' | 'apple') => Promise<void>;
  signOut: () => Promise<void>;
  /** The account was deleted on the server: clear everything local (each step best effort) and land on the sign-in screen. */
  completeAccountDeletion: (outcome?: { readonly appleManualRevocationAdvised: boolean }) => Promise<void>;
  getValidAccessToken: (
    options?: GetValidAccessTokenOptions,
  ) => Promise<string>;
  /** Re-runs the session-restore/backend-check bootstrap - see AuthenticatedPlaceholder's retry action. */
  retryBootstrap: () => Promise<void>;
  /** Refreshes just the plan/entitlement from the server (after a verified purchase / restore) - no startup states, best effort, never throws. */
  refreshEntitlement: () => Promise<void>;
  /** Email-like claim (email, then preferred_username, then upn) decoded from the current id token, or null if unauthenticated/not present. Display-only, never used for authorization. */
  readonly userEmail: string | null;
}
