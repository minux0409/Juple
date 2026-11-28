import assert from 'node:assert/strict';
import {describe,it} from 'node:test';
import {readFileSync} from 'node:fs';
import {shareableLinkText,shareLinkText} from '../lib/linkSharing.ts';
import {planCollectionBulk} from '../lib/selectionRules.ts';
import {runBatch} from '../lib/multiSelect.ts';
import {collectionDeletePath,collectionLeavePath} from '../lib/collectionManagement.ts';
import {getAppDictionary} from '../lib/appDictionary.ts';
import {APP_LANGUAGES} from '../lib/appI18n.ts';
import {WEB_HELP_SECTIONS,webHelpBody} from '../lib/webHelp.ts';
import type {CollectionSummary} from '../lib/collectionsView.ts';
const source=(path:string)=>readFileSync(new URL('../'+path,import.meta.url),'utf8');
const collection=(id:number,accessRole:CollectionSummary['accessRole'],isLocked=false):CollectionSummary=>({id,name:`Collection ${id}`,accessRole,isLocked,itemCount:0,icon:'Folder',color:'#000000'} as CollectionSummary);
describe('Web/Mobile UX parity',()=>{
 it('shares actual addresses once, rejecting unsafe and absent URLs',()=>{
  assert.equal(shareableLinkText(['https://example.com/a','https://example.com/a','javascript:alert(1)',null,undefined,'https://example.com/b']),'https://example.com/a\nhttps://example.com/b');
 });
 it('uses the native share payload and treats user cancellation separately from failure',async()=>{
  const calls:ShareData[]=[];
  assert.equal(await shareLinkText('https://example.com',async data=>{calls.push(data);}), 'shared');
  assert.deepEqual(calls,[{text:'https://example.com'}]);
  assert.equal(await shareLinkText('url',async()=>{const error=new Error();error.name='AbortError';throw error;}),'canceled');
  assert.equal(await shareLinkText('url',async()=>{throw new Error('unavailable');}),'fallback');
  assert.equal(await shareLinkText('url',undefined),'fallback');
  assert.match(source('app/(app)/LinkShareDialog.tsx'),/mailto:\?body=/);
  assert.match(source('app/(app)/LinkShareDialog.tsx'),/https:\/\/wa\.me\/\?text=/);
  assert.doesNotMatch(source('app/(app)/LinkShareDialog.tsx'),/copyText|clipboard/);
 });
 it('mixed removal deletes only owned collections and leaves others; partial failures are retained',async()=>{
  const rows=[collection(1,'owner'),collection(2,'viewer'),collection(3,'contributor'),collection(4,'owner',true)];
  const plan=planCollectionBulk(rows);
  assert.deepEqual(plan.deletable.map(row=>row.id),[1]);
  assert.deepEqual(plan.leavable.map(row=>row.id),[2,3]);
  assert.equal(plan.lockedSkipped,1);
  const ownerIds=new Set(plan.deletable.map(row=>row.id));const sent:string[]=[];
  const result=await runBatch([...plan.deletable,...plan.leavable].map(row=>row.id),async id=>{sent.push(ownerIds.has(id)?collectionDeletePath(id):collectionLeavePath(id));if(id===3)throw new Error('failed');});
  assert.deepEqual([...sent].sort(),['/api/v1/collections/1','/api/v1/collections/2/collaborators/me','/api/v1/collections/3/collaborators/me'].sort());
  assert.deepEqual([...result.succeeded].sort(),[1,2]);assert.deepEqual(result.failed,[3]);
 });
 it('keeps individual reporting but removes only the bulk report action and favorite action',()=>{
  assert.doesNotMatch(source('app/(app)/LinkSelection.tsx'),/key: 'report'|reportMany/);
  assert.match(source('app/(app)/collections/[collectionId]/items/[itemId]/SharedItemContent.tsx'),/safety\.report/);
  assert.doesNotMatch(source('app/(app)/collections/useCollectionSelection.tsx'),/key: 'favorite'/);
  assert.match(source('app/(app)/collections/CollectionsView.tsx'),/data-card-action="favorite"/);
 });
 it('collection content uses one continuous grant-protected newest-first feed, preserving paging and view mode',()=>{
  const parent=source('app/(app)/collections/[collectionId]/CollectionDetailsView.tsx');
  const content=source('app/(app)/collections/[collectionId]/CollectionLinks.tsx');
  assert.doesNotMatch(parent,/<DateSections/);assert.match(content,/sort:'dateDesc'/);
  assert.match(content,/headers:unlockHeaders\(collectionId\)/);assert.match(content,/appendPage/);
  assert.match(content,/run!==epoch.current/);assert.match(content,/paging.current/);
  assert.match(content,/mode=\{viewMode\}/);
 });
 it('requires explicit Korean-original choice, uses the fetched language/hash and preserves age confirmation',()=>{
  const agreement=source('app/(app)/TermsAgreement.tsx');
  assert.match(agreement,/originalFor === `\$\{version\}:\$\{language\}` \? 'ko' : language/);
  assert.match(agreement,/data-read-korean-original onClick=\{\(\) => \{ toggleAll\(false\); setLoaded\(null\); setOriginalFor/);
  assert.match(agreement,/language: document!\.language, isAtLeast14: ageChecked/);
  assert.match(agreement,/contentHash: document!\.contentHash/);
  assert.match(agreement,/termsChecked && privacyChecked && ageChecked && document\?\.canAccept/);
  assert.doesNotMatch(source('app/(app)/me/support/CustomerCenter.tsx'),/openTermsAgreement|data-manual-terms/);
 });
 it('covers 12 help sections in all 17 languages; native-only topics are excluded and new consent strings are translated',()=>{
  assert.equal(WEB_HELP_SECTIONS.length,12);
  const topics=WEB_HELP_SECTIONS.flatMap(section=>section.topics);
  for(const native of ['androidShortcuts','homeShortcut','swipe','quickSave'])assert.ok(!topics.includes(native as never));
  for(const language of APP_LANGUAGES){const d=getAppDictionary(language);for(const section of WEB_HELP_SECTIONS){assert.ok(d[`helpSection_${section.id}`]);for(const topic of section.topics){const body=webHelpBody(topic,d);assert.ok(body.length>10,`${language}/${topic}`);assert.doesNotMatch(body,/\{\w+\}/);}}assert.ok(d.agreementReadKoreanOriginal);assert.ok(d.selectionShareLinks);}
 });
});
