/**
 * 기록 보존: the API paths and Korean labels of /api/v1/admin/retention. Read-only views plus classification and holds - there is
 * no edit or delete of a record anywhere.
 */
export type RecordCategory = 'contract' | 'complaint' | 'unclassified';

export interface LegalRecordItem {
  readonly id: number;
  readonly category: RecordCategory;
  readonly sourceType: string;
  readonly subjectPublicCode: string;
  readonly createdAtUtc: string;
  readonly retainUntilUtc: string;
  readonly openHoldId: number | null;
  /** Only on an unclassified record: when the operator should have decided it. */
  readonly reviewDueAtUtc: string | null;
  /** Unclassified for longer than the priority period. */
  readonly priorityReview: boolean;
}

export interface PurchaseLookupItem {
  readonly purchaseId: number;
  readonly source: string;
  readonly orderNumber: string | null;
  readonly state: string;
  readonly createdAtUtc: string;
  readonly accessEndsAtUtc: string | null;
  readonly jupleId: string | null;
  readonly accountDeletedAtUtc: string | null;
  readonly legalRecordId: number | null;
}

export interface LegalRecordDetail {
  readonly record: LegalRecordItem;
  readonly payloadJson: string;
}

export interface LegalHoldItem {
  readonly id: number;
  readonly recordType: string;
  readonly recordId: number;
  readonly reason: string;
  readonly createdByAdminUserId: number;
  readonly createdAtUtc: string;
  readonly releasedByAdminUserId: number | null;
  readonly releasedAtUtc: string | null;
}

export interface AuditLogItem {
  readonly id: number;
  readonly adminUserId: number;
  readonly action: string;
  readonly targetType: string;
  readonly targetId: string;
  readonly detail: string | null;
  readonly createdAtUtc: string;
}

export interface InquiryRetention {
  readonly inquiryId: number;
  readonly type: string;
  readonly isConsumerDispute: boolean | null;
  readonly openHoldId: number | null;
}

export interface RetentionStatus {
  readonly apiOperationalPurgeEnabled: boolean;
  readonly lastRun: { readonly atUtc: string; readonly detail: string } | null;
  readonly periods: Readonly<Record<string, number>>;
  readonly eligible: readonly { readonly category: string; readonly eligible: number }[];
  readonly pendingReviews: readonly LegalRecordItem[];
  readonly unclassifiedSubscriptionInquiries: readonly { readonly inquiryId: number; readonly createdAtUtc: string; readonly answeredAtUtc: string | null }[];
}

export const PURPOSES = [
  { value: 'dispute', label: '분쟁 처리' },
  { value: 'legalRequest', label: '법령상 요청' },
  { value: 'audit', label: '내부 점검' },
  { value: 'classification', label: '문의 분류' },
] as const;

const base = '/api/v1/admin/retention';

const query = (values: Readonly<Record<string, string | number | null | undefined>>): string => {
  const parts = Object.entries(values)
    .filter(([, value]) => value !== null && value !== undefined && value !== '')
    .map(([key, value]) => `${key}=${encodeURIComponent(String(value))}`);
  return parts.length ? `?${parts.join('&')}` : '';
};

export const retentionPaths = {
  status: `${base}/status`,
  records: (category: RecordCategory | 'all', cursor: string | null, jupleId = '') =>
    `${base}/records${query({ category: category === 'all' ? null : category, jupleId: jupleId.trim(), cursor })}`,
  purchases: (orderNumber: string) => `${base}/purchases${query({ orderNumber: orderNumber.trim() })}`,
  classifyRecord: (id: number) => `${base}/records/${id}/classification`,
  record: (id: number, purpose: string) => `${base}/records/${id}${query({ purpose })}`,
  holds: (filter: { readonly openOnly?: boolean; readonly recordType?: string; readonly recordId?: number; readonly cursor?: string | null }) =>
    `${base}/holds${query({ openOnly: filter.openOnly ? 'true' : null, recordType: filter.recordType, recordId: filter.recordId, cursor: filter.cursor })}`,
  placeHold: `${base}/holds`,
  releaseHold: (id: number) => `${base}/holds/${id}/release`,
  inquiry: (id: number) => `${base}/inquiries/${id}`,
  classifyInquiry: (id: number) => `${base}/inquiries/${id}/classification`,
  auditLogs: (action: string, cursor: string | null) => `${base}/audit-logs${query({ action, cursor })}`,
} as const;

const CATEGORY_LABELS: Readonly<Record<RecordCategory, string>> = {
  contract: '계약·결제 (5년)',
  complaint: '불만·분쟁 (3년)',
  unclassified: '미분류 문의 (분류 대기)',
};
export const categoryLabel = (category: RecordCategory): string => CATEGORY_LABELS[category];

export const isOverdue = (reviewDueAtUtc: string | null, now: Date): boolean =>
  reviewDueAtUtc !== null && new Date(reviewDueAtUtc).getTime() < now.getTime();

const RECORD_TYPES: Readonly<Record<string, string>> = {
  supportInquiry: '고객 문의',
  contentReport: '신고',
  legalRecord: '보존 기록',
  storePurchase: '구매 기록',
  contentTransfer: '콘텐츠 이관',
  memberDeletion: '삭제 요청',
  adminAuditLog: '감사 기록',
  subscription: '구독 계약',
};
export const recordTypeLabel = (type: string): string => RECORD_TYPES[type] ?? type;

const PURGE_CATEGORIES: Readonly<Record<string, string>> = {
  processedInquiries: '처리 완료 문의',
  closedReports: '처리 완료 신고·경고',
  contentTransfers: '콘텐츠 이관 기록',
  deletionRecords: '계정 삭제 요청 기록',
  adminAuditLogs: '관리자 감사 기록',
  legalRecords: '만료된 법정 보존 기록',
};
export const purgeCategoryLabel = (category: string): string => PURGE_CATEGORIES[category] ?? category;

/** What the last Job run said about itself - the only proof of whether purging is on where it actually runs. */
export function jobPurgeState(status: Pick<RetentionStatus, 'lastRun'>): 'on' | 'off' | 'unknown' {
  const match = /operationalPurge=(on|off)/.exec(status.lastRun?.detail ?? '');
  return match ? (match[1] as 'on' | 'off') : 'unknown';
}

export const classificationValue = (value: boolean | null): string => (value === null ? '' : value ? 'dispute' : 'general');
export const classificationFrom = (value: string): boolean | null => (value === '' ? null : value === 'dispute');
