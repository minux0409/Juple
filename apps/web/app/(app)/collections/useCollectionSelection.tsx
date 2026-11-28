'use client';

import { useCallback, useEffect, useRef, useState, type MouseEvent } from 'react';
import { formatMessage } from '../../../lib/appI18n';
import { isSessionLost } from '../../../lib/authSession';
import { collectionPath } from '../../../lib/collectionDetails';
import { collectionDeletePath, collectionLeavePath, collectionSetLockPath, collectionSetMemberLockPath } from '../../../lib/collectionManagement';
import type { CollectionSummary } from '../../../lib/collectionsView';
import { lockableCollections, planCollectionBulk } from '../../../lib/selectionRules';
import { isSharedWithMe } from '../../../lib/collectionSharing';
import { ApiHttpError } from '../../../lib/appApi';
import { cardClickIntent, emptySelection, runBatch, selectRange, toggleSelection, withoutIds, type MultiSelectState } from '../../../lib/multiSelect';
import { useSignedInApp } from '../AppRoot';
import { ConfirmDialog } from '../ConfirmDialog';
import { SelectionToolbar, type SelectionAction } from '../SelectionToolbar';
import { useToast } from '../Toaster';
import { useRouter } from 'next/navigation';
import { isCollectionLocked } from '../../../lib/collectionsView';
import { isCollaborative } from '../../../lib/collectionSharing';
import { collectionNotificationPreferencePath, type CollectionNotificationPreference } from '../../../lib/collectionNotifications';
import { ActionMenu, type MenuAction } from '../Popover';
import { CollectionManagementDialogs } from './[collectionId]/CollectionManagementDialogs';

/**
 * Multi-selection on the Collections list: the card check starts it (Shift+click = a range), a click on a card toggles it while it runs,
 * the bar offers lock and a single delete/leave confirmation, with the single-item management menu. Every Collection is its own server call, a few
 * at a time; a partial failure keeps the failed ones chosen. The list is told what changed (`onChanged`) so it updates in place.
 */
export function useCollectionSelection({
  items,
  onFavoriteChanged,
  onRemoved,
  onLocked,
}: {
  readonly items: readonly CollectionSummary[];
  /** The server's answer for one Collection's favorite (the list replaces it, and in 즐겨찾기 drops a removed one). */
  readonly onFavoriteChanged: (collection: CollectionSummary) => void;
  /** Deleted / left Collections: the list takes them out. */
  readonly onRemoved: (ids: readonly number[]) => void;
  /** Locked by this selection: the list shows them locked at once (and reads itself again). */
  readonly onLocked: (ids: readonly number[]) => void;
}) {
  const { api, dictionary, onSessionLost } = useSignedInApp();
  const toast = useToast();
  const router = useRouter();
  const [unlocking, setUnlocking] = useState(false);
  const [state, setState] = useState<MultiSelectState<number>>(emptySelection);
  const [dialog, setDialog] = useState<'delete' | 'lock' | null>(null);
  const [busy, setBusy] = useState(false);
  const removing = useRef(false);
  const selected = items.filter(collection => state.selected.has(collection.id));
  const active = selected.length > 0;
  const single = selected.length === 1 ? selected[0] : undefined;
  const plan = planCollectionBulk(selected);
  const lockTargets = lockableCollections(selected);

  const exit = useCallback(() => {
    setState(emptySelection());
  }, []);

  // Only what is LISTED counts (another tab / search shows other Collections): `selected` is the chosen ids that are on screen.
  useEffect(() => {
    if (!active) {
      return;
    }
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !event.defaultPrevented && document.querySelector('dialog[open]') === null) {
        exit();
      }
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [active, exit]);

  const order = items.map(collection => collection.id);
  const check = (collection: CollectionSummary, event: MouseEvent) => {
    setState(current => (event.shiftKey ? selectRange(current, order, collection.id) : toggleSelection(current, collection.id)));
  };
  const cardClick = (collection: CollectionSummary, event: MouseEvent): void => {
    const intent = cardClickIntent(active, event);
    if (intent === 'open') {
      return;
    }
    event.preventDefault();
    setState(current => (intent === 'range' ? selectRange(current, order, collection.id) : toggleSelection(current, collection.id)));
  };

  const failedKept = (count: number) => formatMessage(dictionary.selectionResultFailedKept, { count });

  const remove = async () => {
    if (busy || removing.current) return;
    removing.current = true;
    const targets = [...plan.deletable, ...plan.leavable];
    const owned = new Set(plan.deletable.map(collection => collection.id));
    setBusy(true);
    const outcome = await runBatch(targets.map(collection => collection.id), id => api<void>({ method: 'DELETE', path: owned.has(id) ? collectionDeletePath(id) : collectionLeavePath(id) }));
    removing.current = false;
    setBusy(false); setDialog(null);
    if (outcome.succeeded.length) onRemoved(outcome.succeeded);
    setState(current => withoutIds(current, outcome.succeeded));
    if (isSessionLost(outcome.firstError)) { onSessionLost(); return; }
    const deleted = outcome.succeeded.filter(id => owned.has(id)).length;
    const left = outcome.succeeded.length - deleted;
    toast.showNotice(formatMessage(outcome.failed.length ? dictionary.selectionDeleteAndLeavePartial : dictionary.selectionDeletedAndLeft, { deleted, left, failed: outcome.failed.length }), outcome.failed.length ? 'error' : 'info');
  };

  /**
   * 잠금 (mobile runLock): only the chosen Collections that are not locked yet, after a confirmation - the Owner's lock on mine, my own
   * personal lock on one shared with me (both under my lock password). Taking a lock off needs the password: never in bulk.
   */
  const lock = async () => {
    const targets = lockableCollections(selected);
    setBusy(true);
    const outcome = await runBatch(
      targets.map(collection => collection.id),
      id => {
        const collection = targets.find(entry => entry.id === id) as CollectionSummary;
        return api<void>({ method: 'PUT', path: isSharedWithMe(collection) ? collectionSetMemberLockPath(id) : collectionSetLockPath(id), body: {} });
      },
    );
    setBusy(false);
    setDialog(null);
    if (outcome.failed.length > 0 && isSessionLost(outcome.firstError)) {
      onSessionLost();
      return;
    }
    if (outcome.succeeded.length > 0) {
      onLocked(outcome.succeeded);
    }
    const notConfigured = outcome.firstError instanceof ApiHttpError && outcome.firstError.code === 'collectionLockPasswordNotConfigured';
    if (outcome.failed.length === 0) {
      toast.showNotice(formatMessage(dictionary.selectionLocked, { count: outcome.succeeded.length }));
      exit();
      return;
    }
    setState(current => withoutIds(current, outcome.succeeded));
    toast.showNotice(
      notConfigured
        ? dictionary.lockPasswordNotConfigured
        : outcome.succeeded.length === 0
          ? dictionary.selectionActionFailed
          : `${formatMessage(dictionary.selectionLockedPartial, { total: targets.length, ok: outcome.succeeded.length })} ${failedKept(outcome.failed.length)}`,
      'error',
    );
  };

  const actions: SelectionAction[] = [
    ...(lockTargets.length > 0 ? [{ key: 'lock', label: dictionary.selectionLock, icon: 'Lock' as const, onClick: () => setDialog('lock') }] : []),
    ...(single && isCollectionLocked(single) ? [{ key: 'unlock', label: dictionary.lockRemoveAction, icon: 'Lock' as const, onClick: () => setUnlocking(true) }] : []),
    ...(plan.deletable.length + plan.leavable.length > 0 ? [{ key: 'deleteLeave', label: plan.leavable.length && plan.deletable.length ? dictionary.selectionDeleteAndLeaveConfirm : plan.leavable.length ? dictionary.collectionLeaveAction : dictionary.delete, icon: 'Trash' as const, destructive: true, onClick: () => setDialog('delete') }] : []),
  ];
  const [memberLink, setMemberLink] = useState<{ id:number; url:string } | null>(null);
  useEffect(() => {
    if(!single || !isSharedWithMe(single)) return;
    let active=true;
    api<{isShared:boolean;shareUrl:string|null}>({path:`/api/v1/collections/${single.id}/share-link`}).then(value=>{if(active)setMemberLink(value.isShared && value.shareUrl ? {id:single.id,url:value.shareUrl} : null);},error=>{if(active && isSessionLost(error))onSessionLost();});
    return()=>{active=false;};
  },[api,single,onSessionLost]);
  const [notification, setNotification] = useState<{id:number; enabled:boolean} | null>(null);
  useEffect(() => {
    if (!single || !isCollaborative(single)) return;
    let active = true;
    api<CollectionNotificationPreference>({path:collectionNotificationPreferencePath(single.id)}).then(value => { if(active)setNotification({id:single.id,enabled:value.newItemNotificationsEnabled}); }, error => { if(active && isSessionLost(error))onSessionLost(); });
    return () => { active=false; };
  }, [api, single, onSessionLost]);
  const menu: MenuAction[] = single ? [
    ...(isCollaborative(single) && notification?.id === single.id ? [{key:'notifications', label:notification.enabled ? dictionary.newLinkNotificationsTurnOff : dictionary.newLinkNotificationsTurnOn, icon:'Bell' as const, onSelect: async () => {
      if(busy)return;setBusy(true);
      try { const value=await api<CollectionNotificationPreference>({method:'PUT',path:collectionNotificationPreferencePath(single.id),body:{newItemNotificationsEnabled:!notification.enabled}});setNotification({id:single.id,enabled:value.newItemNotificationsEnabled}); }
      catch(error){if(isSessionLost(error))onSessionLost();else toast.showNotice(dictionary.newLinkNotificationsError,'error');}
      finally{setBusy(false);}
    }}] : []),
    ...(!isCollectionLocked(single) && (!isSharedWithMe(single) || memberLink?.id === single.id) ? [{key:'share',label:dictionary.shareAction,icon:'Share' as const,onSelect:()=>router.push(`/collections/${single.id}?panel=share`)}] : []),
    ...(!isSharedWithMe(single) && !isCollectionLocked(single) ? [{key:'edit',label:dictionary.collectionEdit,icon:'Edit' as const,onSelect:()=>router.push(`/collections/${single.id}/edit`)}] : []),
  ] : [];

  const removeLabel = plan.deletable.length && plan.leavable.length ? dictionary.selectionDeleteAndLeaveConfirm : plan.leavable.length ? dictionary.collectionLeaveAction : dictionary.delete;
  const deleteMessage = [
    formatMessage(dictionary.selectionDeleteAndLeaveMessage, { deleted: plan.deletable.length, left: plan.leavable.length }),
    plan.sharedAmongDeletable > 0 ? formatMessage(dictionary.selectionDeleteSharedWarning, { count: plan.sharedAmongDeletable }) : null,
    plan.lockedSkipped > 0 ? formatMessage(dictionary.selectionDeleteSkippedLocked, { count: plan.lockedSkipped }) : null,
  ]
    .filter(Boolean)
    .join(' ');

  const ui = (
    <>

      {single && unlocking ? <CollectionManagementDialogs collectionId={single.id} forMember={isSharedWithMe(single)} mode="remove" onClose={() => setUnlocking(false)} onDeleted={() => onRemoved([single.id])} onLockChanged={() => { setUnlocking(false); void api<CollectionSummary>({path:collectionPath(single.id)}).then(onFavoriteChanged, () => onLocked([single.id])); exit(); }} onOpenLockSettings={() => router.push("/me/lock")} /> : null}
      {active ? (
        <SelectionToolbar
          actions={actions}
          extra={single && menu.length && !busy ? <ActionMenu actions={menu} label={dictionary.manageAction} /> : null}
          busy={busy}
          count={selected.length}
          dictionary={dictionary}
          onExit={exit}
          onSelectAll={() => setState(current => ({ selected: new Set([...current.selected, ...order]), anchor: current.anchor }))}
        />
      ) : null}
{dialog === 'delete' ? (
      <ConfirmDialog
        busy={busy}
        cancelLabel={dictionary.cancel}
        confirmLabel={busy ? dictionary.processing : removeLabel}
        destructive
        message={deleteMessage || undefined}
        onCancel={() => setDialog(null)}
        onConfirm={() => void remove()}
        open={dialog === 'delete'}
        title={removeLabel}
      />
) : null}
{dialog === 'lock' ? (
      <ConfirmDialog
        busy={busy}
        cancelLabel={dictionary.cancel}
        confirmLabel={busy ? dictionary.processing : dictionary.selectionLock}
        message={[
          formatMessage(dictionary.selectionLockConfirmMessage, { count: lockTargets.length }),
          selected.length - lockTargets.length > 0 ? formatMessage(dictionary.selectionLockConfirmSkipped, { count: selected.length - lockTargets.length }) : '',
        ]
          .filter(Boolean)
          .join(' ')}
        onCancel={() => setDialog(null)}
        onConfirm={() => void lock()}
        open={dialog === 'lock'}
        title={formatMessage(dictionary.selectionLockConfirmTitle, { count: lockTargets.length })}
      />
) : null}
    </>
  );

  return { active, isSelected: (id: number) => state.selected.has(id), check, cardClick, exit, ui };
}
