'use client';

import { useCallback, useEffect, useState } from 'react';
import { failureMessage } from '../../../lib/adminModel';
import { classificationFrom, classificationValue, retentionPaths, type InquiryRetention } from '../../../lib/retention';
import { useAdmin } from '../AdminRoot';
import { Panel } from '../v2/ui';
import { HoldControl } from './HoldControl';

/** On an inquiry: whether it is a consumer complaint or dispute (kept 3 years even after the account is deleted). Owner only. */
export function InquiryRetentionPanel({ inquiryId }: { readonly inquiryId: number }) {
  const { api, me, reportFailure } = useAdmin();
  const [state, setState] = useState<InquiryRetention | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const isOwner = me.role === 'Owner';

  const load = useCallback(() => {
    api<InquiryRetention>({ path: retentionPaths.inquiry(inquiryId) }).then(
      result => {
        setState(result);
        setError(null);
      },
      caught => {
        reportFailure(caught);
        setError(failureMessage(caught));
      },
    );
  }, [api, reportFailure, inquiryId]);

  useEffect(() => {
    if (isOwner) {
      load();
    }
  }, [isOwner, load]);

  if (!isOwner) {
    return null;
  }

  const classify = (value: string) => {
    setBusy(true);
    api<void>({ method: 'PUT', path: retentionPaths.classifyInquiry(inquiryId), body: { isConsumerDispute: classificationFrom(value) } }).then(
      () => {
        setBusy(false);
        load();
      },
      caught => {
        setBusy(false);
        reportFailure(caught);
        setError(failureMessage(caught));
      },
    );
  };

  return (
    <Panel title="기록 보존">
      {error ? <p className="notice error" role="alert">{error}</p> : null}
      {state ? (
        <>
          <label>
            문의 분류
            <select disabled={busy} onChange={event => classify(event.target.value)} value={classificationValue(state.isConsumerDispute)}>
              <option value="">미분류</option>
              <option value="general">일반 문의</option>
              <option value="dispute">소비자 불만·분쟁</option>
            </select>
          </label>
          <p className="v2-muted">불만·분쟁은 탈퇴 후에도 3년 보존하고, 일반 문의는 탈퇴 때 삭제합니다. 미분류 문의는 분류하기 전에는 자동으로 삭제되지 않습니다. 유형만으로는 분류되지 않습니다.</p>
          <HoldControl recordId={inquiryId} recordType="supportInquiry" />
        </>
      ) : null}
    </Panel>
  );
}
