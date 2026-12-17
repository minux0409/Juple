import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { activeHref } from '../lib/navigation.ts';
import { categoryLabel, classificationFrom, classificationValue, isOverdue, jobPurgeState, retentionPaths } from '../lib/retention.ts';

test('기록 보존 is its own menu entry', () => {
  assert.equal(activeHref('/retention'), '/retention');
});

test('paths carry only the chosen filters, and a kept record is read with its purpose', () => {
  assert.equal(retentionPaths.records('all', null), '/api/v1/admin/retention/records');
  assert.equal(retentionPaths.records('contract', '12'), '/api/v1/admin/retention/records?category=contract&cursor=12');
  assert.equal(retentionPaths.record(9, 'dispute'), '/api/v1/admin/retention/records/9?purpose=dispute');
  assert.equal(retentionPaths.holds({ recordType: 'supportInquiry', recordId: 3 }), '/api/v1/admin/retention/holds?recordType=supportInquiry&recordId=3');
  assert.equal(retentionPaths.auditLogs('pii.', null), '/api/v1/admin/retention/audit-logs?action=pii.');
});

test('an unclassified record is searched, classified and flagged overdue', () => {
  assert.equal(retentionPaths.records('unclassified', null, ' AB12 '), '/api/v1/admin/retention/records?category=unclassified&jupleId=AB12');
  assert.equal(retentionPaths.classifyRecord(4), '/api/v1/admin/retention/records/4/classification');
  assert.equal(retentionPaths.purchases(' GPA.1-2..0 '), '/api/v1/admin/retention/purchases?orderNumber=GPA.1-2..0');
  assert.match(categoryLabel('unclassified'), /분류 대기/);
  assert.equal(isOverdue('2026-01-01T00:00:00Z', new Date('2026-01-02T00:00:00Z')), true);
  assert.equal(isOverdue(null, new Date()), false);
});

test('purging is shown as what the Job reported, never assumed', () => {
  assert.equal(jobPurgeState({ lastRun: null }), 'unknown');
  assert.equal(jobPurgeState({ lastRun: { atUtc: '', detail: 'operationalPurge=off;purged=0;failures=no' } }), 'off');
  assert.equal(jobPurgeState({ lastRun: { atUtc: '', detail: 'operationalPurge=on;purged=2;failures=no' } }), 'on');
});

test('an unclassified inquiry stays unclassified', () => {
  assert.equal(classificationValue(null), '');
  assert.equal(classificationFrom(''), null);
  assert.equal(classificationFrom('dispute'), true);
  assert.equal(classificationFrom('general'), false);
});

test('the retention screens have no way to edit or delete a record', () => {
  for (const file of ['page.tsx', 'HoldControl.tsx', 'InquiryRetentionPanel.tsx']) {
    const source = readFileSync(new URL(`../app/(admin)/retention/${file}`, import.meta.url), 'utf8');
    assert.equal(source.includes("method: 'DELETE'"), false, file);
  }
});
