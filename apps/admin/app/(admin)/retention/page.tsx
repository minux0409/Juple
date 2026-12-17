'use client';

import Link from 'next/link';
import { useState } from 'react';
import { failureMessage } from '../../../lib/adminModel';
import { formatSeoulInstant } from '../../../lib/adminV2';
import {
  PURPOSES, categoryLabel, isOverdue, jobPurgeState, purgeCategoryLabel, recordTypeLabel, retentionPaths,
  type AuditLogItem, type LegalHoldItem, type LegalRecordDetail, type LegalRecordItem, type PurchaseLookupItem, type RecordCategory,
  type RetentionStatus,
} from '../../../lib/retention';
import { useAdmin, useAdminQuery } from '../AdminRoot';
import { usePagedList } from '../usePagedList';
import { LoadState, PageTitle, Panel, Segmented } from '../v2/ui';
import { HoldControl } from './HoldControl';

type Tab = 'status' | 'records' | 'purchases' | 'holds' | 'audit';

/** 기록 보존: what is kept and until when, holds, what a purge would remove, and the access records. Nothing can be edited or deleted. */
export default function RetentionPage() {
  const { me } = useAdmin();
  const [tab, setTab] = useState<Tab>('status');
  // The API refuses everyone else (403), which would leave the admin shell - so it is not offered at all.
  if (me.role !== 'Owner') {
    return <p className="v2-state" role="alert">Owner 권한이 필요합니다.</p>;
  }

  return (
    <>
      <PageTitle description="기록은 조회만 할 수 있습니다. 수정하거나 직접 삭제할 수 없습니다." eyebrow="운영" title="기록 보존" />
      <Segmented
        label="기록 보존 구분"
        onChange={setTab}
        options={[{ value: 'status', label: '현황' }, { value: 'records', label: '보존 기록' }, { value: 'purchases', label: '주문번호 조회' }, { value: 'holds', label: '분쟁 보류' }, { value: 'audit', label: '감사 기록' }]}
        value={tab}
      />
      {tab === 'status' ? <StatusTab /> : null}
      {tab === 'records' ? <RecordsTab /> : null}
      {tab === 'purchases' ? <PurchasesTab /> : null}
      {tab === 'holds' ? <HoldsTab /> : null}
      {tab === 'audit' ? <AuditTab /> : null}
    </>
  );
}

function StatusTab() {
  const query = useAdminQuery<RetentionStatus>(retentionPaths.status);
  const status = query.data;
  if (!status) {
    return <Panel><LoadState error={query.error} loading={!query.error} onRetry={query.reload} /></Panel>;
  }

  const job = jobPurgeState(status);
  return (
    <>
      <Panel title="자동 파기">
        <dl className="v2-facts">
          <div><dt>정리 작업의 설정</dt><dd>{job === 'on' ? '활성화' : job === 'off' ? '비활성화' : '실행 기록 없음'}</dd></div>
          <div><dt>마지막 실행</dt><dd>{status.lastRun ? `${formatSeoulInstant(status.lastRun.atUtc)} · ${status.lastRun.detail}` : '-'}</dd></div>
          <div><dt>API 서버의 설정</dt><dd>{status.apiOperationalPurgeEnabled ? '활성화' : '비활성화'}</dd></div>
        </dl>
        <p className="v2-muted">운영 기록의 자동 파기 여부입니다. 휴지통·알림·세션 정리 등 기존 정리는 이 설정과 관계없이 실행됩니다.</p>
      </Panel>
      <Panel title="파기 예정 (지금 기간이 지난 건수)">
        <table className="v2-table">
          <thead><tr><th>구분</th><th>건수</th></tr></thead>
          <tbody>{status.eligible.map(row => <tr key={row.category}><td>{purgeCategoryLabel(row.category)}</td><td>{row.eligible}</td></tr>)}</tbody>
        </table>
        <p className="v2-muted">보류 중인 기록은 제외한 수입니다. 비활성화 상태에서는 삭제되지 않습니다.</p>
      </Panel>
      <Panel title="탈퇴 회원의 미분류 문의 (분류 대기)">
        <LoadState emptyText="분류를 기다리는 문의가 없습니다." empty={status.pendingReviews.length === 0} error={null} loading={false} />
        {status.pendingReviews.map(record => (
          <p key={record.id}>
            보존 기록 #{record.id} · {record.subjectPublicCode} · 검토 기한 {record.reviewDueAtUtc ? formatSeoulInstant(record.reviewDueAtUtc) : '-'}
            {record.priorityReview ? <strong> · 우선 검토</strong> : isOverdue(record.reviewDueAtUtc, new Date()) ? <strong> · 기한 지남</strong> : null}
          </p>
        ))}
        <p className="v2-muted">
          보존 기록 탭의 「미분류」에서 내용을 확인하고 분류합니다. 검토 기한은 탈퇴 후 {status.periods.unclassifiedReviewDays}일이며,
          {status.periods.unclassifiedPriorityDays}일이 지나면 우선 검토 대상으로 표시됩니다. 분류하기 전에는 자동으로 파기되지 않습니다.
        </p>
      </Panel>
      <Panel title="분류가 필요한 구독 문의">
        <LoadState emptyText="미분류 구독 문의가 없습니다." empty={status.unclassifiedSubscriptionInquiries.length === 0} error={null} loading={false} />
        {status.unclassifiedSubscriptionInquiries.map(inquiry => (
          <p key={inquiry.inquiryId}>
            <Link href={`/inquiries/${inquiry.inquiryId}`}>문의 #{inquiry.inquiryId}</Link> · {formatSeoulInstant(inquiry.createdAtUtc)} · {inquiry.answeredAtUtc ? '답변 완료' : '답변 전'}
          </p>
        ))}
      </Panel>
    </>
  );
}

function RecordsTab() {
  const { api, reportFailure } = useAdmin();
  const [category, setCategory] = useState<RecordCategory | 'all'>('all');
  const [jupleIdInput, setJupleIdInput] = useState('');
  const [jupleId, setJupleId] = useState('');
  const list = usePagedList<LegalRecordItem>(`legal-records:${category}:${jupleId}`, cursor => retentionPaths.records(category, cursor, jupleId));
  const [version, setVersion] = useState(0);
  const [selected, setSelected] = useState<number | null>(null);
  const [purpose, setPurpose] = useState<string>('');
  const [detail, setDetail] = useState<LegalRecordDetail | null>(null);
  const [error, setError] = useState<string | null>(null);

  const open = (id: number) => {
    setSelected(id);
    setDetail(null);
    setError(null);
  };
  const classify = (id: number, isConsumerDispute: boolean) => {
    if (!isConsumerDispute && !window.confirm('일반 문의로 분류하면 이 기록은 바로 삭제되며 되돌릴 수 없습니다. 진행할까요?')) {
      return;
    }

    api<void>({ method: 'PUT', path: retentionPaths.classifyRecord(id), body: { isConsumerDispute } }).then(
      () => {
        setSelected(null);
        setVersion(value => value + 1);
        list.retry();
      },
      caught => {
        reportFailure(caught);
        setError(failureMessage(caught));
      },
    );
  };
  const read = (id: number) => {
    api<LegalRecordDetail>({ path: retentionPaths.record(id, purpose) }).then(setDetail, caught => {
      reportFailure(caught);
      setError(failureMessage(caught));
    });
  };

  return (
    <>
      <Segmented
        label="기록 유형"
        onChange={value => { setCategory(value); setSelected(null); }}
        options={[
          { value: 'all', label: '전체' }, { value: 'contract', label: '계약·결제' }, { value: 'complaint', label: '불만·분쟁' },
          { value: 'unclassified', label: '미분류' },
        ]}
        value={category}
      />
      <Panel>
        <form onSubmit={event => { event.preventDefault(); setSelected(null); setJupleId(jupleIdInput); }}>
          <label>
            Juple ID
            <input className="ltr" onChange={event => setJupleIdInput(event.target.value)} value={jupleIdInput} />
          </label>
          <div className="v2-actions"><button type="submit">조회</button></div>
        </form>
        <LoadState emptyText="보존 중인 기록이 없습니다." empty={!list.loading && list.items.length === 0} error={list.error} loading={list.loading && list.items.length === 0} onRetry={list.retry} />
        {list.items.length ? (
          <table className="v2-table">
            <thead><tr><th>유형</th><th>Juple ID</th><th>출처</th><th>생성</th><th>보존 만료</th><th>보류</th><th /></tr></thead>
            <tbody>
              {list.items.map(record => (
                <tr key={record.id}>
                  <td>{categoryLabel(record.category)}</td>
                  <td className="ltr">{record.subjectPublicCode}</td>
                  <td>{recordTypeLabel(record.sourceType)}</td>
                  <td>{formatSeoulInstant(record.createdAtUtc)}</td>
                  <td>{formatSeoulInstant(record.retainUntilUtc)}</td>
                  <td>{record.openHoldId ? '보류 중' : '-'}</td>
                  <td><button onClick={() => open(record.id)} type="button">상세</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : null}
        {list.hasMore ? <button disabled={list.loading} onClick={list.loadMore} type="button">더 보기</button> : null}
      </Panel>
      {selected !== null ? (
        <Panel title={`보존 기록 #${selected}`}>
          {error ? <p className="notice error" role="alert">{error}</p> : null}
          {detail ? (
            <pre className="ltr" style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{JSON.stringify(JSON.parse(detail.payloadJson), null, 2)}</pre>
          ) : (
            <>
              <label>
                열람 목적
                <select onChange={event => setPurpose(event.target.value)} value={purpose}>
                  <option value="">선택</option>
                  {PURPOSES.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
                </select>
              </label>
              <div className="v2-actions"><button disabled={!purpose} onClick={() => read(selected)} type="button">내용 열람</button></div>
              <p className="v2-muted">보존 목적 외 사용은 할 수 없습니다. 열람 사실과 목적이 감사 기록에 남습니다.</p>
            </>
          )}
          {detail?.record.category === 'unclassified' ? (
            <div className="v2-actions">
              <button onClick={() => classify(detail.record.id, true)} type="button">소비자 불만·분쟁 (3년 보존)</button>
              <button onClick={() => classify(detail.record.id, false)} type="button">일반 문의 (바로 삭제)</button>
            </div>
          ) : null}
          <HoldControl key={`${selected}:${version}`} recordId={selected} recordType="legalRecord" />
        </Panel>
      ) : null}
    </>
  );
}

function PurchasesTab() {
  const { api, reportFailure } = useAdmin();
  const [orderNumber, setOrderNumber] = useState('');
  const [items, setItems] = useState<readonly PurchaseLookupItem[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const search = () => {
    setError(null);
    api<{ items: readonly PurchaseLookupItem[] }>({ path: retentionPaths.purchases(orderNumber) }).then(
      result => setItems(result.items),
      caught => {
        reportFailure(caught);
        setError(failureMessage(caught));
      },
    );
  };

  return (
    <Panel title="주문번호 조회">
      <form onSubmit={event => { event.preventDefault(); search(); }}>
        <label>
          Google Play 주문번호(GPA.…) 또는 App Store 거래 ID
          <input className="ltr" onChange={event => setOrderNumber(event.target.value)} value={orderNumber} />
        </label>
        <div className="v2-actions"><button disabled={!orderNumber.trim()} type="submit">조회</button></div>
      </form>
      <p className="v2-muted">App Store 영수증의 「주문 ID」는 저장하지 않습니다. 원 거래 ID를 확인해 입력하세요. 조회 사실은 감사 기록에 남습니다.</p>
      {error ? <p className="notice error" role="alert">{error}</p> : null}
      {items && items.length === 0 ? <p className="v2-muted">일치하는 구매 기록이 없습니다.</p> : null}
      {items?.length ? (
        <table className="v2-table">
          <thead><tr><th>스토어</th><th>주문·거래 번호</th><th>상태</th><th>이용 종료</th><th>Juple ID</th><th>계정 삭제</th><th>보존 기록</th></tr></thead>
          <tbody>
            {items.map(item => (
              <tr key={item.purchaseId}>
                <td>{item.source}</td>
                <td className="ltr">{item.orderNumber ?? '-'}</td>
                <td>{item.state}</td>
                <td>{item.accessEndsAtUtc ? formatSeoulInstant(item.accessEndsAtUtc) : '-'}</td>
                <td className="ltr">{item.jupleId ?? '-'}</td>
                <td>{item.accountDeletedAtUtc ? formatSeoulInstant(item.accountDeletedAtUtc) : '-'}</td>
                <td>{item.legalRecordId ? `#${item.legalRecordId}` : '-'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : null}
    </Panel>
  );
}

function HoldsTab() {
  const list = usePagedList<LegalHoldItem>('legal-holds', cursor => retentionPaths.holds({ cursor }));
  return (
    <Panel title="보류 처리 이력">
      <LoadState emptyText="보류 이력이 없습니다." empty={!list.loading && list.items.length === 0} error={list.error} loading={list.loading && list.items.length === 0} onRetry={list.retry} />
      {list.items.length ? (
        <table className="v2-table">
          <thead><tr><th>대상</th><th>사유</th><th>설정</th><th>해제</th></tr></thead>
          <tbody>
            {list.items.map(hold => (
              <tr key={hold.id}>
                <td>{recordTypeLabel(hold.recordType)} #{hold.recordId}</td>
                <td>{hold.reason}</td>
                <td>{formatSeoulInstant(hold.createdAtUtc)} · 관리자 #{hold.createdByAdminUserId}</td>
                <td>{hold.releasedAtUtc ? `${formatSeoulInstant(hold.releasedAtUtc)} · 관리자 #${hold.releasedByAdminUserId}` : '보류 중'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : null}
      {list.hasMore ? <button disabled={list.loading} onClick={list.loadMore} type="button">더 보기</button> : null}
    </Panel>
  );
}

function AuditTab() {
  const [action, setAction] = useState('');
  const list = usePagedList<AuditLogItem>(`audit:${action}`, cursor => retentionPaths.auditLogs(action, cursor));
  return (
    <>
      <Segmented
        label="감사 기록 구분"
        onChange={setAction}
        options={[{ value: '', label: '전체' }, { value: 'pii.', label: '개인정보 접근' }, { value: 'retention.', label: '보존·보류' }, { value: 'safety.', label: '신고 조치' }, { value: 'account.', label: '계정' }]}
        value={action}
      />
      <Panel>
        <LoadState emptyText="기록이 없습니다." empty={!list.loading && list.items.length === 0} error={list.error} loading={list.loading && list.items.length === 0} onRetry={list.retry} />
        {list.items.length ? (
          <table className="v2-table">
            <thead><tr><th>시각</th><th>관리자</th><th>작업</th><th>대상</th><th>상세</th></tr></thead>
            <tbody>
              {list.items.map(log => (
                <tr key={log.id}>
                  <td>{formatSeoulInstant(log.createdAtUtc)}</td>
                  <td>{log.adminUserId === 0 ? '자동 작업' : `#${log.adminUserId}`}</td>
                  <td className="ltr">{log.action}</td>
                  <td className="ltr">{log.targetType} {log.targetId}</td>
                  <td className="ltr">{log.detail ?? '-'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : null}
        {list.hasMore ? <button disabled={list.loading} onClick={list.loadMore} type="button">더 보기</button> : null}
      </Panel>
    </>
  );
}
