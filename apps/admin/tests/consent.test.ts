import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { it } from 'node:test';
import { AdminForbiddenError, AdminTermsRequiredError, createAdminApi } from '../lib/adminApi.ts';
import { parseConsentDocument, parseConsentStatus, verifyConsentHash } from '../lib/adminConsent.ts';
import { statusAfterAccessCheck, statusAfterPageFailure } from '../lib/adminSession.ts';

it('distinguishes required consent from missing admin authorization without retrying the request', async () => {
  for (const code of ['termsAcceptanceRequired', 'forbidden', undefined]) {
    let calls = 0;
    const api = createAdminApi({apiBaseUrl:'https://api.example.test',getAccessToken:async ()=>'synthetic',fetchImpl:async()=>{
      calls++;
      return new Response(JSON.stringify({code}),{status:403});
    }});
    const expected = code === 'termsAcceptanceRequired' ? AdminTermsRequiredError : AdminForbiddenError;
    await assert.rejects(api({path:'/api/v1/admin/me'}), expected);
    assert.equal(calls,1);
    const error = new expected();
    const status = code === 'termsAcceptanceRequired' ? 'termsRequired' : 'forbidden';
    assert.equal(statusAfterAccessCheck({error}),status);
    assert.equal(statusAfterPageFailure(error),status);
  }
});

const version='synthetic-version';
const document={updated:version,title:'Synthetic terms',intro:'Test only',sections:[{id:'one',title:'Section',blocks:[{kind:'p',text:'Paragraph'},{kind:'ul',items:['First','Second']}]}]};
const contentHash=createHash('sha256').update('Synthetic terms\nTest only\nSection\nParagraph\nFirst\nSecond').digest('hex');
const approved={version,language:'ko',requestedLanguage:'ko',canAccept:true,contentHash,document};

it('checks the actual approved Korean document hash and rejects tampering', async()=>{
  const parsed=parseConsentDocument(approved,version);
  assert.ok(parsed);
  assert.equal(await verifyConsentHash(parsed),true);
  assert.equal(await verifyConsentHash({...parsed,document:{...parsed.document,intro:'Tampered'}}),false);
});

it('rejects wrong versions, languages, unapproved documents and malformed bodies',()=>{
  for(const patch of [{version:'other'},{language:'en'},{requestedLanguage:'ar'},{canAccept:false},{contentHash:'invalid'},{document:{...document,updated:'other'}},{document:{...document,sections:[{id:'one',title:'Section',blocks:[{kind:'script',items:[]}]}]}}]) {
    assert.equal(parseConsentDocument({...approved,...patch},version),null);
  }
});

it('never treats acceptance for an older version as acceptance for the current one',()=>{
  assert.equal(parseConsentStatus({currentVersion:version,acceptedVersion:'older',isAccepted:true}),null);
  assert.equal(parseConsentStatus({currentVersion:version,acceptedVersion:version,isAccepted:true})?.isAccepted,true);
  assert.equal(parseConsentStatus({currentVersion:version,acceptedVersion:'older',isAccepted:false})?.isAccepted,false);
});
