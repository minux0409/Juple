import { AppRegistry, Platform, ToastAndroid } from 'react-native';
import i18n from '../i18n';
import { loadLanguagePreference, resolveLanguageForPreference } from '../i18n/languagePreference';
import { isTermsRequiredError } from '../safety/termsGate';
import NativeIncomingShare from './specs/NativeIncomingShare';
import { notifyAutoSaveSettled } from './autoSaveInFlight';
import { resolveIncomingShare } from './resolveIncomingShare';
import { COLLECTION_SHARE_URL_NOT_SAVABLE_CODE, parseCollectionShareUrl } from './collectionShareUrl';
import { resolveShareDestination } from './resolveShareDestination';
import { SHORTCUT_NOTICE_SAVED_WITHOUT_COLLECTION } from '../shortcuts/shortcutLaunchNotice';
import { isDetailedShareDiagnosticsEnabled } from '../api/apiConfig';
import { requestAuthenticatedApi } from '../api/authenticatedApiClient';
import { ApiError } from '../api/ApiError';
import { subscriptionRequiredKindOf } from '../billing/subscriptionRequired';
import { EntraAuthError, isEntraSessionInvalidError } from '../auth/entraAuthClient';
import { AuthSessionError } from '../auth/session/authSessionErrors';
import { addItemToCollection } from '../collections/api/collectionsApi';
import { saveInboxEntry } from '../inbox/api/inboxApi';
import { updateItemDetails } from '../items/api/itemsApi';
import { getHostnameFromUrl } from '../items/savedLinkPrimaryText';
import type { ResolvedUrlMetadata } from '../urlMetadata/api/urlMetadataApi';
import { enrichItemPreviewImageFromUrlMetadata, enrichItemTitleFromUrlMetadata } from '../urlMetadata/enrichItemTitle';
import { applyInstagramDeviceFallback, needsInstagramDeviceFallback } from '../urlMetadata/instagramDeviceFallback';

/**
 * Coarse, non-identifying shape for diagnostics only - never the URL itself (path/query can carry
 * a video/post id or tracking params, both of which count as "content" for this round's privacy
 * hardening, not just the classification this exists to provide).
 */
type UrlShape = 'watch' | 'shorts' | 'other';

function classifyUrlShape(url: string): UrlShape {
  try {
    const { pathname, searchParams } = new URL(url);
    if (pathname.includes('/shorts/')) {
      return 'shorts';
    }
    if (pathname === '/watch' && searchParams.has('v')) {
      return 'watch';
    }
  } catch {
    // Falls through to 'other' below - an unparseable URL is still just "other" for this purpose.
  }
  return 'other';
}

/** Must match IncomingShareHeadlessService.TaskKey exactly. */
const TASK_KEY = 'JupleIncomingShareTask';

interface IncomingShareTaskData {
  readonly pendingShareId?: string;
}

/**
 * Outcome reported to the native retry Worker when a share is still pending after this task
 * runs, so it can decide whether the failure is worth a delayed retry. Success has no separate
 * outcome - it is signaled implicitly by the share's removal from the pending queue.
 */
type AttemptOutcome =
  | 'reviewRequired'
  | 'authenticationRequired'
  | 'retryableFailure'
  | 'permanentFailure';

/**
 * Classifies a failed saveInboxEntry attempt using only the current, real error types
 * (ApiError, EntraAuthError, AuthSessionError) - never raw exception details are reported
 * further than this.
 */
function classifySaveFailure(error: unknown): AttemptOutcome {
  // Nothing is lost: the share stays queued and opens for review once the Terms are accepted in the app. Never saved by itself.
  if (isTermsRequiredError(error)) {
    return 'reviewRequired';
  }
  if (error instanceof ApiError) {
    // The server's Collection-share-link invariant: nothing to retry or give up on - the app opens the Collection.
    if (error.kind === 'badRequest' && error.code === COLLECTION_SHARE_URL_NOT_SAVABLE_CODE) {
      return 'reviewRequired';
    }
    // The free period ended and no subscription is owned: nothing is lost - the app opens the review screen with the link, where
    // saving explains and offers the subscription.
    if (error.kind === 'forbidden' && subscriptionRequiredKindOf(error.code) !== null) {
      return 'reviewRequired';
    }
    switch (error.kind) {
      case 'unauthorized':
        return 'authenticationRequired';
      case 'timeout':
      case 'unavailable':
        return 'retryableFailure';
      case 'badRequest':
      case 'forbidden':
      case 'conflict':
        return 'permanentFailure';
    }
  }

  if (error instanceof EntraAuthError) {
    // A network/timeout failure while refreshing does not mean the session itself is invalid.
    return isEntraSessionInvalidError(error.cause)
      ? 'authenticationRequired'
      : 'retryableFailure';
  }

  if (error instanceof AuthSessionError) {
    return 'authenticationRequired';
  }

  // Anything else (e.g. an empty/malformed API response body) is unexpected but not known to be
  // permanent, so it gets the same bounded-retry treatment as a genuine infrastructure failure.
  return 'retryableFailure';
}

async function reportOutcome(
  pendingShareId: string,
  outcome: AttemptOutcome,
): Promise<void> {
  if (!NativeIncomingShare) {
    return;
  }
  await NativeIncomingShare.reportAttemptOutcome(pendingShareId, outcome);
  // Not saved: the share may now be shown for review (see autoSaveInFlight.ts).
  notifyAutoSaveSettled();
}

/** Quick Save has no screen of its own, so a short system message says why nothing was saved. In the app's chosen language. */
async function announceTermsRequired(error: unknown): Promise<void> {
  if (!isTermsRequiredError(error) || Platform.OS !== 'android') {
    return;
  }
  const t = i18n.getFixedT(resolveLanguageForPreference(await loadLanguagePreference()));
  ToastAndroid.show(t('agreement.shareTermsRequired'), ToastAndroid.LONG);
}

/**
 * Looks up the pending share captured by ShareReceiverActivity and, only when its text yields
 * exactly one http/https URL (bare, or alongside a description/title/caption - see
 * parseSharedText; never decided by the sharing app), saves that URL in the background using the
 * same authenticated client and
 * clientRequestId idempotency the manual/foreground share flow uses. Runs immediately for every
 * Quick Save ON share (see ShareReceiverActivity/IncomingShareSaveScheduler). When the sharing
 * app itself provided a title (resolveIncomingShare - the same resolver Quick Save OFF's review
 * flow prefills from), it is applied post-save via the same updateItemDetails call the review
 * screen's Save uses, so ON/OFF produce identically-titled Items, and no title is ever guessed - a
 * title-less share simply saves a title-less Item.
 *
 * A share that came through a Collection's Direct Share row carries that Collection as a CLAIM
 * (preselectedCollectionId). It is re-validated before anything is saved (resolveShareDestination: exists
 * for this user, may add links, not locked); only then is the link saved and put into it, through the same
 * addItemToCollection call everywhere else uses (a Submitter's link becomes a proposal, exactly as usual).
 * When the Collection is no longer usable NOTHING is saved on the user's behalf - not into another
 * Collection, not silently into none: the share stays pending for the review screen, which says so (see
 * IncomingShareRouter).
 *
 * saveInboxEntry is already idempotent (POST /inbox replays by clientRequestId), so a retried
 * attempt after a failure safely resolves to the same Item without ever creating a second one.
 *
 * Any failure (no session, network, timeout, non-2xx) leaves the pending share for a possible
 * retry (see IncomingShareRetryWorker) or manual review, and reports why via reportOutcome; this
 * task itself never retries and never touches React UI/auth state.
 */
async function incomingShareHeadlessTask(
  taskData: IncomingShareTaskData,
): Promise<void> {
  const pendingShareId = taskData.pendingShareId;
  if (!pendingShareId || !NativeIncomingShare) {
    return;
  }

  const pendingShares = await NativeIncomingShare.getPendingShares();
  const pendingShare = pendingShares.find(
    share => share.id === pendingShareId,
  );
  if (!pendingShare) {
    // Dev/Dogfood only, counts only - never the actual pendingShareId/queue id values (see this
    // round's privacy hardening).
    if (isDetailedShareDiagnosticsEnabled) {
      console.warn('[IncomingShareHeadlessTask] pendingShareId not found in native queue', {
        knownPendingShareCount: pendingShares.length,
      });
    }
    return;
  }

  const resolvedShare = resolveIncomingShare(pendingShare);
  // Dev/Dogfood only - hostname/URL-shape/booleans/enums only, never the raw shared text, the
  // resolved title text, the pendingShareId value, or the draft collection id (see this round's
  // privacy hardening); the request's Authorization header/access token never appears in this
  // file at all.
  if (isDetailedShareDiagnosticsEnabled) {
    console.log('[IncomingShareHeadlessTask] start', {
      parsedKind: resolvedShare.kind,
      hostname: resolvedShare.kind === 'exactUrl' ? getHostnameFromUrl(resolvedShare.text) : null,
      urlShape: resolvedShare.kind === 'exactUrl' ? classifyUrlShape(resolvedShare.text) : null,
      resolvedTitlePresent: resolvedShare.title !== null,
      titleSource: resolvedShare.titleSource,
    });
  }
  // A Juple Collection share link is never saved as a link: left pending, the app's IncomingShareRouter opens
  // the Collection (the same "needs the app" outcome as text that is not one exact URL).
  if (resolvedShare.kind !== 'exactUrl' || parseCollectionShareUrl(resolvedShare.text) !== null) {
    await reportOutcome(pendingShareId, 'reviewRequired');
    return;
  }

  const targetCollectionId = pendingShare.preselectedCollectionId;
  if (targetCollectionId !== null) {
    try {
      const destination = await resolveShareDestination(requestAuthenticatedApi, targetCollectionId);
      if (destination.status !== 'usable') {
        await reportOutcome(pendingShareId, 'reviewRequired');
        return;
      }
    } catch (error) {
      console.warn('[IncomingShareHeadlessTask] destination check failed', {
        outcome: classifySaveFailure(error),
        errorKind: error instanceof ApiError ? error.kind : undefined,
        errorStatus: error instanceof ApiError ? error.status : undefined,
      });
      await reportOutcome(pendingShareId, classifySaveFailure(error));
      await announceTermsRequired(error);
      return;
    }
  }

  let savedEntryId: number;
  try {
    const savedEntry = await saveInboxEntry(requestAuthenticatedApi, resolvedShare.text, pendingShare.id);
    savedEntryId = savedEntry.id;
  } catch (error) {
    const outcome = classifySaveFailure(error);
    await announceTermsRequired(error);
    // Always on, including Production - API kind/status and the resulting failure classification
    // are the privacy-reviewed allowlist for this log; deliberately no pendingShareId, no raw error
    // message (which could otherwise carry more than kind/status for an unexpected error type), and
    // no shared content of any kind.
    console.warn('[IncomingShareHeadlessTask] save failed', {
      outcome,
      errorKind: error instanceof ApiError ? error.kind : undefined,
      errorStatus: error instanceof ApiError ? error.status : undefined,
      errorConstructor: error instanceof Error ? error.constructor.name : typeof error,
    });
    await reportOutcome(pendingShareId, outcome);
    return;
  }

  // Into the chosen Collection (Direct Share). A temporary failure leaves the share pending for the retry Worker - the
  // save above and this call are both idempotent, so a replay can only finish the job. A permanent one (the Collection
  // stopped accepting links between the check and now) cannot be fixed by retrying: the link IS saved, so the share is
  // done, and the user is told it landed without the Collection instead of it being lost or put somewhere else.
  let addedToCollectionFailed = false;
  if (targetCollectionId !== null) {
    try {
      await addItemToCollection(requestAuthenticatedApi, targetCollectionId, savedEntryId);
    } catch (error) {
      // Already in it / already waiting for its Owner: that is the goal reached, not a failure.
      const alreadyThere = error instanceof ApiError && error.kind === 'conflict'
        && (error.code === 'linkAlreadyInCollection' || error.code === 'linkAlreadyPending');
      if (!alreadyThere) {
        const outcome = classifySaveFailure(error);
        console.warn('[IncomingShareHeadlessTask] add to collection failed', {
          outcome,
          errorKind: error instanceof ApiError ? error.kind : undefined,
          errorStatus: error instanceof ApiError ? error.status : undefined,
        });
        if (outcome !== 'permanentFailure') {
          await reportOutcome(pendingShareId, outcome);
          return;
        }
        addedToCollectionFailed = true;
      }
    }
  }

  // Applies the share-time resolved title (same resolveIncomingShare result Quick Save OFF's
  // review screen prefills from, and the same saveInboxEntry -> updateItemDetails sequence that
  // screen's Save uses) so an ON save is no longer title-less when the sharing app provided one
  // (e.g. YouTube's EXTRA_SUBJECT). Deliberately best-effort: the Item already exists, so a failed
  // title PUT must not leave the share pending - a retry would replay the (idempotent) save and
  // then blindly re-PUT title+memo, which could overwrite edits the user made in the meantime.
  // Worst case of this ordering is the pre-existing behavior: a saved Item with no title.
  //
  // Only a structured share title (EXTRA_SUBJECT/EXTRA_TITLE, or a draft) is saved here. Leading
  // text around a URL in EXTRA_TEXT ('sharedText' - e.g. "이 글을 확인해보세요!") is just the
  // sharing app's wrapper around the link, and unlike Quick Save OFF no one reviews it before this
  // save - so it is not written as the title, leaving the field to the page's real metadata title
  // below (automatic metadata only ever fills an empty title). Without metadata the Item stays
  // title-less and the usual hostname presentation fallback applies.
  const appliedTitle = resolvedShare.titleSource === 'sharedText' ? null : resolvedShare.title;
  let backendMetadata: ResolvedUrlMetadata | null;
  if (appliedTitle !== null) {
    try {
      await updateItemDetails(requestAuthenticatedApi, savedEntryId, {
        title: appliedTitle,
        memo: '',
      });
    } catch (error) {
      // Always-on, privacy-safe (kind/status only - never the title text or URL).
      console.warn('[IncomingShareHeadlessTask] title apply failed', {
        errorKind: error instanceof ApiError ? error.kind : undefined,
        errorStatus: error instanceof ApiError ? error.status : undefined,
        errorConstructor: error instanceof Error ? error.constructor.name : typeof error,
      });
    }
    // The sharing app's own title must never be overwritten by metadata (see
    // enrichItemTitleFromUrlMetadata's own remarks), but the preview image is a completely
    // independent signal - resolving it here too is exactly the fix for a real, previously-
    // reproduced bug where a YouTube/Instagram share that already carried a title (e.g.
    // YouTube's EXTRA_SUBJECT) silently never got a thumbnail at all, while the identical URL
    // saved with no incoming title did. Its own try/catch already never throws.
    backendMetadata = await enrichItemPreviewImageFromUrlMetadata(requestAuthenticatedApi, savedEntryId, resolvedShare.text);
  } else {
    // No structured share title - best-effort URL-metadata fallback (same policy
    // NewLinkReviewScreen/DailyInboxScreen use - see enrichItemTitleFromUrlMetadata). Its own
    // try/catch already never throws, so a failure here never leaves the share pending or unsaved.
    backendMetadata = await enrichItemTitleFromUrlMetadata(requestAuthenticatedApi, savedEntryId, resolvedShare.text);
  }

  console.log('[IncomingShareHeadlessTask] success');
  if (addedToCollectionFailed) {
    await NativeIncomingShare.setShortcutNotice(SHORTCUT_NOTICE_SAVED_WITHOUT_COLLECTION).catch(() => undefined);
  }
  await NativeIncomingShare.acknowledgePendingShare(pendingShare.id);
  notifyAutoSaveSettled();

  // Instagram device fallback (see instagramDeviceFallback.ts) - only when the Backend's own
  // metadata left the title or image missing, and only after the share is saved and acknowledged,
  // so it can never affect the save itself or cause a replayed save. Never throws.
  if (needsInstagramDeviceFallback(resolvedShare.text, {
    hasTitle: appliedTitle !== null || Boolean(backendMetadata?.title),
    hasImage: Boolean(backendMetadata?.previewImageUrl),
  })) {
    await applyInstagramDeviceFallback(requestAuthenticatedApi, savedEntryId, resolvedShare.text);
  }
}

export function registerIncomingShareHeadlessTask(): void {
  AppRegistry.registerHeadlessTask(TASK_KEY, () => incomingShareHeadlessTask);
}
