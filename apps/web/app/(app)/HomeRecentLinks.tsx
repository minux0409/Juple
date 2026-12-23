'use client';

import { useEffect, useState } from 'react';
import { isSessionLost } from '../../lib/authSession';
import { parseRecentLinks, recentLinksPath, recentLinkView, RECENT_LINKS_PATH } from '../../lib/recentLinks';
import type { LinkView, LinkViewMode } from '../../lib/savedLinks';
import { ConfirmDialog } from './ConfirmDialog';
import { useSignedInApp } from './AppRoot';
import { LoadFailed } from './PageStates';
import { SavedLinkList } from './SavedLinkList';
import { SavedLinkSkeleton } from './Skeletons';
import { useToast } from './Toaster';
import { useStoredChoice } from './useStoredChoice';
import { ViewModeToggle } from './ViewModeToggle';
import styles from './app.module.css';

type RecentState = { readonly kind: 'loading' } | { readonly kind: 'failed' } | { readonly kind: 'loaded'; readonly links: readonly LinkView[] };

/**
 * Home's 최근 조회한 링크: the links the person opened (their original page), newest first, from the server - the same card UI and the
 * same List / Grid / Image choice as 오늘 저장한 링크. Saved is not opened: nothing appears here until the person opens a link. Each card
 * opens the link's details. 기록 지우기 clears only this history and each card's X removes just its entry (the links themselves stay). `reloadToken` re-reads after a link was opened.
 */
export function HomeRecentLinks({ reloadToken }: { readonly mode: LinkViewMode; readonly reloadToken: number }) {
  const [recentMode, setRecentMode] = useStoredChoice<'list' | 'grid'>('juple.homeRecentView.v1', value => value === 'grid' ? 'grid' : 'list');
  const { api, dictionary, onSessionLost } = useSignedInApp();
  const toast = useToast();
  const [state, setState] = useState<RecentState>({ kind: 'loading' });
  const [localToken, setLocalToken] = useState(0);
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let ignore = false;
    api<unknown>({ path: recentLinksPath() }).then(
      raw => {
        if (ignore) {
          return;
        }
        const entries = parseRecentLinks(raw);
        setState(entries === null ? { kind: 'failed' } : { kind: 'loaded', links: entries.map(recentLinkView) });
      },
      error => {
        if (ignore) {
          return;
        }
        if (isSessionLost(error)) {
          onSessionLost();
          return;
        }
        setState(current => (current.kind === 'loaded' ? current : { kind: 'failed' }));
      },
    );
    return () => {
      ignore = true;
    };
  }, [api, onSessionLost, reloadToken, localToken]);

  const clear = async () => {
    if (busy) {
      return;
    }
    setBusy(true);
    try {
      await api<void>({ method: 'DELETE', path: RECENT_LINKS_PATH });
      setState({ kind: 'loaded', links: [] });
      setConfirming(false);
    } catch (caught) {
      setConfirming(false);
      if (isSessionLost(caught)) {
        onSessionLost();
      } else {
        toast.showNotice(dictionary.homeRecentClearFailed, 'error');
      }
    } finally {
      setBusy(false);
    }
  };

  // One entry's history row only: the saved link, its Collections and everything else stay.
  const removeEntry = async (link: LinkView) => {
    try {
      await api<void>({ method: 'DELETE', path: `${RECENT_LINKS_PATH}/${link.id}` });
      setState(current => (current.kind === 'loaded' ? { kind: 'loaded', links: current.links.filter(entry => entry.id !== link.id) } : current));
    } catch (caught) {
      if (isSessionLost(caught)) {
        onSessionLost();
      } else {
        toast.showNotice(dictionary.homeRecentRemoveFailed, 'error');
      }
    }
  };

  const retry = () => {
    setState({ kind: 'loading' });
    setLocalToken(token => token + 1);
  };

  return (
    <section aria-labelledby="home-recent" className={`${styles.surfaceSection} ${styles.recentSection}`} data-home-recent>
      <div className={styles.sectionBar}>
        <h2 className={styles.sectionTitle} id="home-recent">
          {dictionary.homeRecentTitle}
        </h2>
        <ViewModeToggle groupLabel={dictionary.viewModeLabel} labels={{ list: dictionary.viewList, grid: dictionary.viewGrid, image: dictionary.viewImage }} modes={['list', 'grid'] as const} onChange={setRecentMode} value={recentMode} />
        {state.kind === 'loaded' && state.links.length > 0 ? (
          <button className={styles.linkButton} onClick={() => setConfirming(true)} type="button">
            {dictionary.homeRecentClear}
          </button>
        ) : null}
      </div>
      {state.kind === 'loading' ? <SavedLinkSkeleton count={2} mode={recentMode} /> : null}
      {state.kind === 'failed' ? <LoadFailed dictionary={dictionary} onRetry={retry} /> : null}
      {state.kind === 'loaded' && state.links.length === 0 ? <p className={styles.emptyState}>{dictionary.homeRecentEmpty}</p> : null}
      {state.kind === 'loaded' && state.links.length > 0 ? <div className={styles.recentScroll} tabIndex={0}><SavedLinkList dictionary={dictionary} links={state.links} mode={recentMode} onRemove={link => void removeEntry(link)} removeLabel={dictionary.homeRecentRemove} /></div> : null}
      <ConfirmDialog
        busy={busy}
        cancelLabel={dictionary.cancel}
        confirmLabel={dictionary.homeRecentClear}
        message={dictionary.homeRecentClearMessage}
        onCancel={() => setConfirming(false)}
        onConfirm={() => void clear()}
        open={confirming}
        title={dictionary.homeRecentClearTitle}
      />
    </section>
  );
}
