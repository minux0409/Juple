'use client';

import Link from 'next/link';
import { useCallback, useEffect, useState } from 'react';
import { failureMessage } from '../../../../lib/adminModel';
import { appleReviewGuidance, formatSeoulInstant, v2Paths, type AppleReview } from '../../../../lib/adminV2';
import { useAdmin } from '../../AdminRoot';
import { LoadState, PageTitle, Panel } from '../../v2/ui';

/**
 * Apple 알림 확인: verified Apple notifications that changed nothing by themselves. Owner only. "확인 완료" records who looked
 * (audit log) and closes the item; it never deletes or changes an account.
 */
export default function AppleReviewsPage() {
  const { api, me, reportFailure } = useAdmin();
  const [reviews, setReviews] = useState<readonly AppleReview[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<number | null>(null);
  const isOwner = me.role === 'Owner';

  const load = useCallback(() => {
    api<AppleReview[]>({ method: 'GET', path: v2Paths.appleReviews }).then(
      result => {
        setReviews(result);
        setError(null);
      },
      caught => {
        reportFailure(caught);
        setError(failureMessage(caught));
      },
    );
  }, [api, reportFailure]);

  useEffect(() => {
    if (isOwner) {
      load();
    }
  }, [isOwner, load]);

  // The API refuses everyone else (403), which would leave the admin shell - so it is not offered at all.
  if (!isOwner) {
    return <p className="v2-state" role="alert">Owner 권한이 필요합니다.</p>;
  }

  const resolve = (id: number) => {
    setBusy(id);
    api<void>({ method: 'POST', path: v2Paths.appleReviewResolve(id) }).then(
      () => {
        setBusy(null);
        load();
      },
      caught => {
        setBusy(null);
        reportFailure(caught);
        setError(failureMessage(caught));
      },
    );
  };

  return (
    <>
      <PageTitle eyebrow="사용자" title="Apple 알림 확인" />
      <Panel>
        <p><Link href="/users">사용자 목록으로</Link></p>
        <p className="v2-muted">
          Apple이 보낸 검증된 알림 중 자동으로 처리하지 않은 항목입니다. 확인 완료는 누가 확인했는지 감사 로그에 남기고 항목을 닫을 뿐, 계정을 삭제하거나
          바꾸지 않습니다.
        </p>
      </Panel>
      <Panel>
        <LoadState emptyText="확인할 알림이 없습니다." empty={reviews?.length === 0} error={error} loading={reviews === null} onRetry={load} />
        {reviews?.map(review => (
          <div className="v2-confirm" key={review.id} role="group" aria-label={`알림 ${review.id}`}>
            <dl className="v2-facts">
              <div><dt>Juple ID</dt><dd className="ltr">{review.jupleId}</dd></div>
              <div><dt>알림 종류</dt><dd className="ltr">{review.type}</dd></div>
              <div><dt>Apple 발생 시각</dt><dd>{formatSeoulInstant(review.eventAtUtc)}</dd></div>
              <div><dt>수신 시각</dt><dd>{formatSeoulInstant(review.receivedAtUtc)}</dd></div>
            </dl>
            <p>{appleReviewGuidance(review.outcome)}</p>
            <div className="v2-actions">
              <button disabled={busy !== null} onClick={() => resolve(review.id)} type="button">확인 완료</button>
            </div>
          </div>
        ))}
      </Panel>
    </>
  );
}
