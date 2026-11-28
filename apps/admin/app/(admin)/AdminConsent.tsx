'use client';

import { useEffect, useRef, useState } from 'react';
import { AuthExpiredError, AdminForbiddenError, type AdminApi } from '../../lib/adminApi';
import { parseConsentDocument, parseConsentStatus, verifyConsentHash, TERMS_ACCEPT_PATH, TERMS_STATUS_PATH, type ConsentDocument, type ConsentStatus } from '../../lib/adminConsent';
import { strings } from '../../lib/strings';

type Loaded = {readonly api:AdminApi;readonly status:ConsentStatus;readonly document:ConsentDocument|null};
/** Consent grants no admin role: success always rechecks /admin/me before any page is rendered. */
export function AdminConsent({api,onAccepted,onFailure,onSignOut}:{readonly api:AdminApi;readonly onAccepted:()=>void;readonly onFailure:(error:unknown)=>void;readonly onSignOut:()=>void}) {
  const [loaded,setLoaded]=useState<Loaded|null>(null);
  const [attempt,setAttempt]=useState(0);
  const [loadFailed,setLoadFailed]=useState(false);
  const [saveFailed,setSaveFailed]=useState(false);
  const [checks,setChecks]=useState({terms:false,privacy:false,age:false});
  const [busy,setBusy]=useState(false);
  const sending=useRef(false);
  const lifetime=useRef({active:false});
  const current=loaded?.api===api?loaded:null;
  useEffect(()=>{
    const run={active:true};lifetime.current=run;
    const load=async()=>{
      try {
        const status=parseConsentStatus(await api<unknown>({path:TERMS_STATUS_PATH}));
        if(!status)throw new Error('Invalid consent status');
        let document:ConsentDocument|null=null;
        if(!status.isAccepted){
          document=parseConsentDocument(await api<unknown>({path:`/api/v1/terms/document?version=${encodeURIComponent(status.currentVersion)}&language=ko`}),status.currentVersion);
          if(!document || !await verifyConsentHash(document))throw new Error('Unverified consent document');
        }
        if(run.active)setLoaded({api,status,document});
      }catch(error){if(run.active){setLoadFailed(true);if(error instanceof AuthExpiredError || error instanceof AdminForbiddenError)onFailure(error);}}
    };
    void load();
    return()=>{run.active=false;};
  },[api,attempt,onFailure]);
  const reload=()=>{lifetime.current.active=false;setLoaded(null);setLoadFailed(false);setSaveFailed(false);setChecks({terms:false,privacy:false,age:false});sending.current=false;setBusy(false);setAttempt(value=>value+1);};
  const accept=async(event:React.FormEvent)=>{
    event.preventDefault();
    if(sending.current || !current?.document || !checks.terms || !checks.privacy || !checks.age)return;
    const run=lifetime.current;const document=current.document;
    sending.current=true;setBusy(true);setSaveFailed(false);
    try{
      const status=parseConsentStatus(await api<unknown>({method:'POST',path:TERMS_ACCEPT_PATH,body:{version:document.version,contentHash:document.contentHash,language:document.language,isAtLeast14:checks.age}}));
      if(!run.active || lifetime.current!==run)return;
      if(!status?.isAccepted || status.currentVersion!==document.version)throw new Error('Consent not confirmed');
      onAccepted();
    }catch(error){if(run.active && lifetime.current===run){setSaveFailed(true);sending.current=false;setBusy(false);onFailure(error);}}
  };
  const document=current?.document;
  return <main className="centered admin-consent" data-admin-consent>
    <h1>{strings.consent.title}</h1>
    <p>{strings.consent.intro}</p>
    {loadFailed ? <p role="alert">{strings.consent.loadFailed}</p> : !current ? <p role="status">{strings.consent.loading}</p> : null}
    {current?.status.isAccepted ? <><p>{strings.consent.accepted}</p><button className="primary" onClick={onAccepted} type="button">{strings.consent.checkAccess}</button></> : null}
    {document ? <form onSubmit={event=>void accept(event)}>
      <p>{document.version} · {document.language}</p>
      <article className="admin-consent-document" lang="ko" data-approved-document>
        <h2>{document.document.title}</h2><p>{document.document.intro}</p>
        {document.document.sections.map(section=><section key={section.id}><h3>{section.title}</h3>{section.blocks.map((block,index)=>block.kind==='p'?<p key={index}>{block.text}</p>:block.kind==='ul'?<ul key={index}>{block.items.map((item,i)=><li key={i}>{item}</li>)}</ul>:<ol key={index}>{block.items.map((item,i)=><li key={i}>{item}</li>)}</ol>)}</section>)}
      </article>
      <a href={`https://juple.co.kr/terms?version=${encodeURIComponent(document.version)}&language=ko`} target="_blank" rel="noopener noreferrer">{strings.consent.termsLink}</a>
      <label><input type="checkbox" checked={checks.terms} disabled={busy} onChange={event=>setChecks(value=>({...value,terms:event.target.checked}))}/>{strings.consent.termsLabel}</label>
      <a href="https://juple.co.kr/privacy?language=ko" target="_blank" rel="noopener noreferrer">{strings.consent.privacyLink}</a>
      <label><input type="checkbox" checked={checks.privacy} disabled={busy} onChange={event=>setChecks(value=>({...value,privacy:event.target.checked}))}/>{strings.consent.privacyLabel}</label>
      <label><input type="checkbox" checked={checks.age} disabled={busy} onChange={event=>setChecks(value=>({...value,age:event.target.checked}))}/>{strings.consent.ageLabel}</label>
      <p>{strings.consent.ageNotice}</p>
      {saveFailed?<p role="alert">{strings.consent.saveFailed}</p>:null}
      <button className="primary" disabled={busy || !checks.terms || !checks.privacy || !checks.age} type="submit">{strings.consent.accept}</button>
    </form>:null}
    {!busy?<div className="actions"><button type="button" onClick={reload}>{strings.retry}</button><button type="button" onClick={onSignOut}>{strings.signOut}</button></div>:null}
  </main>;
}
