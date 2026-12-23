'use client';

import { useRouter } from 'next/navigation';
import { useEffect, useState } from 'react';
import { type AppDictionary } from '../../../../../../lib/appI18n';
import { isSessionLost } from '../../../../../../lib/authSession';
import { collectionPath, contentGateOf, isNotFound } from '../../../../../../lib/collectionDetails';
import { isSharedWithMe } from '../../../../../../lib/collectionSharing';
import type { CollectionSummary } from '../../../../../../lib/collectionsView';
import { notifyItemsChanged } from '../../../../../../lib/itemChanges';
import { membershipErrorMessage } from '../../../../../../lib/itemEdit';
import { ConfirmDialog } from '../../../../ConfirmDialog';
import { useToast } from '../../../../Toaster';
import { adderLabel, sharedItemPath, type SharedCollectionItem } from '../../../../../../lib/itemDetails';
import { unlockHeaders } from '../../../../../../lib/collectionUnlock';
import { openReview } from '../../../../../../lib/newLink';
import { adderViewOf, displayTitleOf, isSafeHttpUrl, parseRouteId, siteIdOf, siteOf } from '../../../../../../lib/savedLinks';
import { useSignedInApp } from '../../../../AppRoot';
import { useLinkOpenRecorder } from '../../../../useLinkOpenRecorder';
import { openedLinkHandlers } from '../../../../../../lib/recentLinks';
import { useSafety } from '../../../../SafetyProvider';
import { Avatar } from '../../../../Avatar';
import { SavedAtValue } from '../../../../SavedAtValue';
import { Glyph } from '../../../../Glyph';
import { CopyLinkButton } from '../../../../CopyLinkButton';
import { LoadFailed, Notice } from '../../../../PageStates';
import { linkTitleText } from '../../../../SavedLinkList';
import { SiteIcon } from '../../../../SiteIcon';
import { QuickThumb } from '../../../../items/[itemId]/ItemDetailContent';
import { ItemCollaboration } from '../../../../ItemCollaboration';
import { ActionMenu, type MenuAction } from '../../../../Popover';
import styles from '../../../../app.module.css';

export type SharedItemState =
  | { readonly kind: 'loading' }
  | { readonly kind: 'failed' }
  | { readonly kind: 'notFound' }
  | { readonly kind: 'gated'; readonly gate: 'lock' | 'sharePassword' }
  | { readonly kind: 'loaded'; readonly item: SharedCollectionItem };

/**
 * Another member's link in a shared Collection, read IN that Collection (GET /api/v1/collections/{id}/items/{itemId} - the
 * Collection's own lock / share password first, with the visit's unlock grant): the one reading of both its standalone page and its
 * Quick Detail sheet.
 */
export function useSharedItem(collectionIdParam: string, itemIdParam: string) {
  const { api, onSessionLost } = useSignedInApp();
  const collectionId = parseRouteId(collectionIdParam);
  const itemId = parseRouteId(itemIdParam);
  const [state, setState] = useState<SharedItemState>(collectionId === null || itemId === null ? { kind: 'notFound' } : { kind: 'loading' });
  const [reloadToken, setReloadToken] = useState(0);

  useEffect(() => {
    if (collectionId === null || itemId === null) {
      return undefined;
    }
    let ignore = false;
    api<SharedCollectionItem>({ path: sharedItemPath(collectionId, itemId), headers: unlockHeaders(collectionId) }).then(
      item => {
        if (!ignore) {
          setState({ kind: 'loaded', item });
        }
      },
      error => {
        if (ignore) {
          return;
        }
        if (isSessionLost(error)) {
          onSessionLost();
          return;
        }
        const gate = contentGateOf(error);
        setState(gate ? { kind: 'gated', gate } : isNotFound(error) ? { kind: 'notFound' } : { kind: 'failed' });
      },
    );
    return () => {
      ignore = true;
    };
  }, [api, collectionId, itemId, onSessionLost, reloadToken]);

  const reload = () => {
    setState({ kind: 'loading' });
    setReloadToken(token => token + 1);
  };
  return { collectionId, state, reload };
}

/**
 * 링크 저장 of another member's link: the SAME 링크 저장 screen as a link typed on Home, opened with this link's URL and - only what the
 * Collection shows its members - its title and automatic preview picture as starting values. Nothing is saved or copied here: the person
 * picks the Collection(s) (or none, a new one, a locked one, an approval-first one), may edit title and memo, and confirms Save, which
 * creates a new link of their own through the ordinary save request. The other member's memo, photos, comments and reactions never travel,
 * and the original link and its owner are untouched. Back returns to this link's details.
 */
export function useSaveSharedLink(item: SharedCollectionItem | null) {
  const { dictionary } = useSignedInApp();
  const router = useRouter();
  const url = item && isSafeHttpUrl(item.url) ? item.url : null;
  const actions: readonly MenuAction[] =
    item && url
      ? [{ key: 'saveLink', label: dictionary.copyToMine, icon: 'Archive', onSelect: () => openReview(url, href => router.push(href), { title: item.title, image: isSafeHttpUrl(item.previewImageUrl) ? item.previewImageUrl : null }) }]
      : [];
  return { actions } as const;
}

/** 링크 신고하기 for someone else's link in a shared Collection: never on my own (the server refuses that too). */
export function useReportSharedLink(item: SharedCollectionItem | null, collectionId: number | null, itemId: number | null) {
  const { dictionary } = useSignedInApp();
  const safety = useSafety();
  const actions: readonly MenuAction[] =
    item && !item.isMine && collectionId !== null && itemId !== null
      ? [{ key: 'reportLink', label: dictionary.safetyReportLink, icon: 'Flag', onSelect: () => safety.report({ type: 'Item', itemId, collectionId }) }]
      : [];
  return { actions } as const;
}

/**
 * 컬렉션에서 제거 for the Collection's OWNER on another member's link (mobile: the sheet's one action there). It removes only this link's
 * membership in this Collection - DELETE /collections/{id}/items/{itemId}, never the Item: the link stays in its adder's library and in
 * their other Collections. Only the Owner is offered it (the role is read from the Collection once; a plain member sees nothing), and the
 * server decides again - a refusal removes nothing from the screen. It asks first; on success the Collection's list and count follow
 * through the same signal every removal uses.
 */
export function useRemoveFromCollection(collectionId: number | null, itemId: number | null, onLeave: () => void) {
  const { api, dictionary, onSessionLost } = useSignedInApp();
  const toast = useToast();
  const [isOwner, setIsOwner] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (collectionId === null) {
      return undefined;
    }
    let ignore = false;
    api<CollectionSummary>({ path: collectionPath(collectionId), headers: unlockHeaders(collectionId) }).then(
      collection => {
        if (!ignore) setIsOwner(!isSharedWithMe(collection));
      },
      () => {
        if (!ignore) setIsOwner(false);
      },
    );
    return () => {
      ignore = true;
    };
  }, [api, collectionId]);

  const remove = async () => {
    if (collectionId === null || itemId === null || busy) {
      return;
    }
    setBusy(true);
    try {
      await api<void>({ method: 'DELETE', path: sharedItemPath(collectionId, itemId), headers: unlockHeaders(collectionId) });
      setConfirming(false);
      notifyItemsChanged({ kind: 'removedFromCollection', itemId, collectionId });
      toast.showNotice(dictionary.unlinkSuccess);
      onLeave();
    } catch (caught) {
      setConfirming(false);
      if (isSessionLost(caught)) {
        onSessionLost();
      } else {
        toast.showNotice(membershipErrorMessage(caught, dictionary), 'error');
      }
    } finally {
      setBusy(false);
    }
  };

  const actions: readonly MenuAction[] = isOwner && collectionId !== null && itemId !== null
    ? [{ key: 'removeFromCollection', label: dictionary.removeFromCollection, icon: 'Trash', destructive: true, onSelect: () => setConfirming(true) }]
    : [];
  const dialog = (
    <ConfirmDialog
      busy={busy}
      cancelLabel={dictionary.cancel}
      confirmLabel={dictionary.removeFromCollection}
      destructive
      message={dictionary.unlinkConfirmMessage}
      onCancel={() => setConfirming(false)}
      onConfirm={() => void remove()}
      open={confirming}
      title={dictionary.unlinkConfirmTitle}
    />
  );
  return { actions, dialog, isOwner } as const;
}

/**
 * Who added the link, as their circle (the same Avatar the link rows draw: the server's own photo for the real adder, else the initial /
 * person glyph; the Owner's crown only for the Owner) - never the Collection owner's face for someone else. The name stays available to
 * assistive technology and as a tooltip. A public-link add (no person) and an adder the server did not identify keep the words.
 */
export function AdderValue({ adder, item, dictionary }: { readonly adder: NonNullable<ReturnType<typeof adderLabel>>; readonly item: SharedCollectionItem; readonly dictionary: AppDictionary }) {
  const view = adderViewOf(item.addedBy);
  if (!view || view.kind !== 'person') {
    return <>{adderText(adder, dictionary)}</>;
  }
  const name = adderText(adder, dictionary);
  return (
    <span aria-label={name} className={styles.adderMeta} data-shared-item-adder role="img" title={name}>
      <Avatar person={{ displayName: view.name, profileImageUrl: view.profileImageUrl, role: view.isCollectionOwner ? 'owner' : null }} size={28} />
    </span>
  );
}

export function adderText(adder: NonNullable<ReturnType<typeof adderLabel>>, dictionary: AppDictionary): string {
  return adder.kind === 'me' ? dictionary.addedByMe : adder.kind === 'publicLink' ? dictionary.addedViaPublicLink : adder.name;
}

/**
 * Another member's link as Quick Detail content (the sheet over the Collection the person is in): the same look as their own link's
 * details - picture, name, site, the action column - but only what the Collection shares and read-only: 링크 열기 is its one action
 * (no 수정 / 삭제 - it is not theirs), then who added it and when, then the Collection's reactions and comments on it. Never that
 * person's memo or photos.
 */
export function SharedItemQuickContent({ collectionIdParam, itemIdParam }: { readonly collectionIdParam: string; readonly itemIdParam: string }) {
  const { dictionary, locale } = useSignedInApp();
  const noteOpened = useLinkOpenRecorder();
  const { collectionId, state, reload } = useSharedItem(collectionIdParam, itemIdParam);
  const save = useSaveSharedLink(state.kind === 'loaded' ? state.item : null);
  const reportLink = useReportSharedLink(state.kind === 'loaded' ? state.item : null, collectionId, parseRouteId(itemIdParam));
  const router = useRouter();
  // Removed from the Collection: the sheet closes (back to the Collection, which already lost the link and one from its count).
  const removal = useRemoveFromCollection(collectionId, parseRouteId(itemIdParam), () => router.back());

  if (state.kind === 'loading') {
    return (
      <div aria-busy aria-hidden className={styles.quickSkeleton}>
        <span className={`${styles.quickSkeletonThumb} ${styles.skeleton}`} />
        <span className={styles.quickSkeletonLines}>
          <span className={`${styles.skeletonLine} ${styles.skeleton}`} />
          <span className={`${styles.skeletonLineShort} ${styles.skeleton}`} />
        </span>
      </div>
    );
  }
  if (state.kind === 'notFound') {
    return <Notice message={dictionary.sharedItemNotFound} />;
  }
  if (state.kind === 'gated') {
    return <Notice message={dictionary.collectionLockedWebMessage} title={state.gate === 'sharePassword' ? dictionary.collectionSharePasswordTitle : dictionary.collectionLockedTitle} />;
  }
  if (state.kind === 'failed') {
    return <LoadFailed dictionary={dictionary} message={dictionary.sharedItemLoadFailed} onRetry={reload} />;
  }

  const { item } = state;
  const title = displayTitleOf(item.title, item.url);
  const technical = title.kind === 'text' && title.technical;
  const siteId = siteIdOf(item.url);
  const site = siteOf(item.url) ?? item.url;
  const photoUrl = isSafeHttpUrl(item.previewImageUrl) ? item.previewImageUrl : null;
  const adder = adderLabel(item.addedBy);

  return (
    <article className={styles.quickContent} data-item-detail>
      <div className={styles.detailLayout}>
        <div className={styles.sharedDetailMedia}><QuickThumb dictionary={dictionary} photoUrl={photoUrl} siteId={siteId} /></div>
        <div className={styles.detailMain}>
          <h2 className={styles.detailReadOnlyTitle} dir={technical ? 'ltr' : 'auto'}>
            {linkTitleText(title, dictionary)}
          </h2>
          <div className={styles.detailSource}><p className={styles.itemEdSite} dir="ltr">
            {siteId ? <SiteIcon siteId={siteId} size={16} /> : null}
            <span>{site}</span>
          </p>
        <div className={styles.detailSourceActions}>
          {isSafeHttpUrl(item.url) ? (
            <a aria-label={dictionary.openLink} className={styles.quickActionButton} href={item.url} rel="noopener noreferrer" target="_blank" title={dictionary.openLink} {...openedLinkHandlers(() => noteOpened(item.itemId))}>
              <Glyph name="ExternalLink" size={20} />
            </a>
          ) : null}
          {isSafeHttpUrl(item.url) ? <CopyLinkButton url={item.url} /> : null}
          {/* Not mine: never moved or edited here - only 링크 저장 (a new link of my own). */}
          <ActionMenu actions={[...save.actions, ...reportLink.actions, ...removal.actions]} className={styles.quickActionButton} label={dictionary.linkActionsLabel} />
        </div></div></div>
      </div>

      <dl className={styles.quickGroups}>
        {adder ? (
          <div className={`${styles.quickGroup} ${styles.adderGroup}`}>
            <dt className={styles.quickLabel}>
              <Glyph name="People" size={16} />
              {dictionary.addedBy}
            </dt>
            <dd className={styles.quickValue} dir="auto">
              <AdderValue adder={adder} dictionary={dictionary} item={item} />
            </dd>
          </div>
        ) : null}
        <div className={`${styles.quickGroup} ${styles.savedGroup}`}>
          <dt className={styles.quickLabel}>
            <Glyph name="Clock" size={16} />
            {dictionary.savedAt}
          </dt>
          <dd className={styles.quickValue}>
            <SavedAtValue locale={locale} utc={item.addedAtUtc} />
          </dd>
        </div>
      </dl>
      <p className={styles.readOnlyNote}>{dictionary.sharedItemReadOnly}</p>
      {removal.dialog}
      {/* Read-only means not theirs to edit or delete - any member may still react and comment (mobile CollectionSharedItemScreen). */}
      {collectionId !== null ? <ItemCollaboration always collectionId={collectionId} itemId={item.itemId} row={item} /> : null}
    </article>
  );
}
