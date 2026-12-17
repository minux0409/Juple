'use client';

import { useCallback, useEffect, useState } from 'react';
import { failureMessage, type Page } from '../../../lib/adminModel';
import { formatSeoulInstant } from '../../../lib/adminV2';
import { retentionPaths, type LegalHoldItem } from '../../../lib/retention';
import { useAdmin } from '../AdminRoot';

/** 분쟁 보류 of one record: its open hold with a release, or a reason to place one, and what happened before. Owner only. */
export function HoldControl({ recordType, recordId }: { readonly recordType: string; readonly recordId: number }) {
  const { api, reportFailure } = useAdmin();
  const [holds, setHolds] = useState<readonly LegalHoldItem[] | null>(null);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const fail = useCallback((caught: unknown) => {
    reportFailure(caught);
    setError(failureMessage(caught));
  }, [reportFailure]);

  const load = useCallback(() => {
    api<Page<LegalHoldItem>>({ path: retentionPaths.holds({ recordType, recordId }) }).then(page => {
      setHolds(page.items);
      setError(null);
    }, fail);
  }, [api, fail, recordType, recordId]);

  useEffect(load, [load]);

  const act = (request: Parameters<typeof api>[0]) => {
    setBusy(true);
    api<unknown>(request).then(
      () => {
        setBusy(false);
        setReason('');
        load();
      },
      caught => {
        setBusy(false);
        fail(caught);
      },
    );
  };

  const open = holds?.find(hold => hold.releasedAtUtc === null) ?? null;
  return (
    <div>
      {error ? <p className="notice error" role="alert">{error}</p> : null}
      {holds === null ? null : open ? (
        <>
          <p><strong>보류 중</strong> · {open.reason} · {formatSeoulInstant(open.createdAtUtc)} · 관리자 #{open.createdByAdminUserId}</p>
          <div className="v2-actions">
            <button disabled={busy} onClick={() => act({ method: 'POST', path: retentionPaths.releaseHold(open.id) })} type="button">보류 해제</button>
          </div>
        </>
      ) : (
        <form
          onSubmit={event => {
            event.preventDefault();
            act({ method: 'POST', path: retentionPaths.placeHold, body: { recordType, recordId, reason: reason.trim() } });
          }}
        >
          <label>
            보류 사유
            <input maxLength={256} onChange={event => setReason(event.target.value)} value={reason} />
          </label>
          <div className="v2-actions">
            <button disabled={busy || !reason.trim()} type="submit">분쟁 보류 설정</button>
          </div>
          <p className="v2-muted">보류 중인 기록은 자동 파기에서 제외됩니다.</p>
        </form>
      )}
      {holds?.filter(hold => hold.releasedAtUtc !== null).map(hold => (
        <p className="v2-muted" key={hold.id}>
          이전 보류: {hold.reason} · {formatSeoulInstant(hold.createdAtUtc)} → 해제 {formatSeoulInstant(hold.releasedAtUtc!)} (관리자 #{hold.releasedByAdminUserId})
        </p>
      ))}
    </div>
  );
}
