'use client';

import Link from 'next/link';
import { useState, type FormEvent } from 'react';
import { ApiHttpError } from '../../../../lib/adminApi';
import { failureMessage } from '../../../../lib/adminModel';
import {
  formatSeoulInstant,
  memberDeletionFailureMessage,
  memberDeletionMail,
  v2Paths,
  type MemberDeletionStarted,
} from '../../../../lib/adminV2';
import { useAdmin } from '../../AdminRoot';
import { PageTitle, Panel } from '../../v2/ui';

/**
 * 기존 회원 삭제 요청: for a member of the earlier email sign-in who can no longer sign in to delete the account. Two steps, Owner
 * only, both audited by the API. The one-time code is shown once; the request number stays valid for 14 days, so step 2 can be done
 * when the reply arrives.
 */
export default function MemberDeletionPage() {
  const { api, me, reportFailure } = useAdmin();
  const [jupleId, setJupleId] = useState('');
  const [reference, setReference] = useState('');
  const [started, setStarted] = useState<MemberDeletionStarted | null>(null);
  const [requestId, setRequestId] = useState('');
  const [code, setCode] = useState('');
  const [confirmId, setConfirmId] = useState('');
  const [confirmed, setConfirmed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  // The API refuses everyone else (403), which would leave the admin shell - so it is not offered at all.
  if (me.role !== 'Owner') {
    return <p className="v2-state" role="alert">Owner 권한이 필요합니다.</p>;
  }

  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setMessage(null);
    try {
      await action();
    } catch (caught) {
      reportFailure(caught);
      setMessage((caught instanceof ApiHttpError ? memberDeletionFailureMessage(caught.code) : null) ?? failureMessage(caught));
    } finally {
      setBusy(false);
    }
  };

  const start = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      const result = await api<MemberDeletionStarted>({ method: 'POST', path: v2Paths.memberDeletions, body: { jupleId, reference } });
      setStarted(result);
      setRequestId(String(result.requestId));
    });
  };

  const confirm = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      await api<void>({
        method: 'POST',
        path: v2Paths.memberDeletionConfirm(Number(requestId)),
        body: { verificationCode: code, confirmJupleId: confirmId, confirm: confirmed },
      });
      setStarted(null);
      setRequestId('');
      setCode('');
      setConfirmId('');
      setConfirmed(false);
      setMessage('계정을 삭제했습니다. 감사 로그에 기록됐어요.');
    });
  };

  const mail = started ? memberDeletionMail(started) : null;

  return (
    <>
      <PageTitle eyebrow="사용자" title="기존 회원 삭제 요청" />
      <Panel>
        <p><Link href="/users">사용자 목록으로</Link></p>
        <p className="v2-muted">
          이메일 로그인을 쓰던 회원 중 더 이상 로그인할 수 없는 사람만 처리합니다. 이메일 주소나 Juple ID를 안다는 것만으로는 삭제하지 않습니다. 확인 코드는
          아래에 표시되는 가입 이메일로만 보내고, 그 주소에서 코드가 담긴 답장이 온 것을 직접 확인한 뒤 2단계를 진행하세요. Google · Apple 계정과 관리자 계정은
          여기서 삭제할 수 없습니다. 새 코드를 발급하면 이전 코드는 무효가 되고, 틀린 코드 입력은 감사 로그에 남으며 5번이면 요청이 닫힙니다. 코드는 이 화면에도 보이므로 서버는 답장이 실제로 왔는지 알 수 없습니다. 답장을 받지 않았다면 절대 입력하지 마세요.
        </p>
      </Panel>
      <Panel>
        <h2>1단계 · 확인 코드 발급</h2>
        <form onSubmit={start}>
          <label>
            요청자의 Juple ID
            <input autoComplete="off" maxLength={20} onChange={event => setJupleId(event.target.value)} required value={jupleId} />
          </label>
          <label>
            문의 번호 등 근거 (개인정보 제외)
            <input autoComplete="off" maxLength={100} onChange={event => setReference(event.target.value)} required value={reference} />
          </label>
          <div className="v2-actions">
            <button disabled={busy} type="submit">확인 코드 발급</button>
          </div>
        </form>
        {started && mail ? (
          <div className="v2-confirm" role="group" aria-label="발송할 메일">
            <h3>요청 번호 {started.requestId} · 코드는 지금 한 번만 표시됩니다</h3>
            <dl className="v2-facts">
              <div><dt>보낼 주소</dt><dd className="ltr">{started.signInEmail}</dd></div>
              <div><dt>확인 코드</dt><dd className="ltr">{started.verificationCode}</dd></div>
              <div><dt>만료</dt><dd>{formatSeoulInstant(started.expiresAtUtc)}</dd></div>
              <div><dt>가입일</dt><dd>{formatSeoulInstant(started.accountCreatedAtUtc)}</dd></div>
              <div><dt>저장 링크 / 소유 컬렉션</dt><dd>{started.linkCount} / {started.ownedCollectionCount}</dd></div>
            </dl>
            {started.hasStoreSubscription ? (
              <p className="v2-state" role="alert">이 계정에는 스토어 구독 기록이 있습니다. 계정 삭제는 구독을 해지하지 않으니 스토어에서 해지해야 한다고 안내하세요.</p>
            ) : null}
            <h3>메일 문안</h3>
            <p className="v2-user-text">{mail}</p>
          </div>
        ) : null}
      </Panel>
      <Panel>
        <h2>2단계 · 답장 확인 후 삭제</h2>
        <form onSubmit={confirm}>
          <label>
            요청 번호
            <input inputMode="numeric" onChange={event => setRequestId(event.target.value)} pattern="[1-9][0-9]{0,17}" required value={requestId} />
          </label>
          <label>
            답장에 적힌 확인 코드
            <input autoComplete="off" maxLength={20} onChange={event => setCode(event.target.value)} required value={code} />
          </label>
          <label>
            삭제할 Juple ID 다시 입력
            <input autoComplete="off" maxLength={20} onChange={event => setConfirmId(event.target.value)} required value={confirmId} />
          </label>
          <label>
            <input checked={confirmed} onChange={event => setConfirmed(event.target.checked)} type="checkbox" />
            가입 이메일 주소에서 온 답장을 직접 확인했고, 삭제는 되돌릴 수 없음을 알고 있습니다.
          </label>
          <div className="v2-actions">
            <button disabled={busy || !confirmed} type="submit">계정 영구 삭제</button>
          </div>
        </form>
        {message ? <p className="v2-state" role="status">{message}</p> : null}
      </Panel>
    </>
  );
}
