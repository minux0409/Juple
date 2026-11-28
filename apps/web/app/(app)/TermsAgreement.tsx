'use client';

import { useEffect, useId, useRef, useState } from 'react';
import type { AppApi } from '../../lib/appApi';
import type { AppDictionary } from '../../lib/appI18n';
import { isSessionLost } from '../../lib/authSession';
import { parseTermsStatus, TERMS_ACCEPTANCE_PATH, type TermsStatus } from '../../lib/safety';
import { BrandIcon } from './BrandIcon';
import styles from './app.module.css';
import { parsePublishedTerms, type PublishedTermsDocument } from '../../lib/termsDocument.generated';
import { SubscriptionRights } from './SubscriptionRights';
import { legalFallbackNotices, legalLanguage } from '../../lib/legalDocumentPolicy.generated';

type Document = 'terms' | 'privacy';

/**
 * 약관 동의: the first thing a signed-in person sees until the CURRENT Terms are accepted - before the app shell (and so before the
 * tutorial and everything else). Two required agreements (the Terms of Service, the collection and use of personal information), each
 * with its detail and a link to the full page; "all" checks both. Required mode has no close action; voluntary mode may return without
 * changing consent. 다음 stays disabled until the approved document and required checks are ready. The server records one acceptance per account and Terms version, so another device or a later
 * sign-in never asks again. Same flow and same texts as the mobile app (apps/mobile/src/safety/TermsAgreementScreen).
 */
export function TermsAgreement({
  api,
  dictionary,
  version,
  language,
  onAccepted,
  onSessionLost,
  onClose,
}: {
  readonly api: AppApi;
  readonly dictionary: AppDictionary;
  readonly version: string;
  readonly language: string;
  readonly onAccepted: (status: TermsStatus) => void;
  readonly onSessionLost: () => void;
  readonly onClose?: () => void;
}) {
  const titleId = useId();
  const lifetime = useRef({ active: false });
  const [loaded, setLoaded] = useState<{ api: AppApi; value: PublishedTermsDocument } | null>(null);
  const [attempt, setAttempt] = useState(0);
  const [originalFor, setOriginalFor] = useState<string | null>(null);
  const documentLanguage = originalFor === `${version}:${language}` ? 'ko' : language;
  const document = loaded?.api === api && loaded.value.version === version && loaded.value.requestedLanguage === documentLanguage ? loaded.value : null;
  const [termsChecked, setTermsChecked] = useState(false);
  const [privacyChecked, setPrivacyChecked] = useState(false);
  const [open, setOpen] = useState<Document | null>(null);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const sending = useRef(false);
  const [ageChecked, setAgeChecked] = useState(false);
  useEffect(() => {
    const run = { active: true };
    lifetime.current = run;
    let active = true;
    api<unknown>({ method: 'GET', path: `/api/v1/terms/document?version=${encodeURIComponent(version)}&language=${encodeURIComponent(documentLanguage)}` })
      .then(raw => {
        if (!active) return;
        const next = parsePublishedTerms(raw, version);
        setLoaded(next ? { api, value: next } : null);
        setTermsChecked(false); setPrivacyChecked(false); setAgeChecked(false);
        sending.current = false; setBusy(false);
      })
      .catch(error => { if (active && isSessionLost(error)) onSessionLost(); });
    return () => { active = false; run.active = false; };
  }, [api, version, documentLanguage, attempt, onSessionLost]);
  const allChecked = termsChecked && privacyChecked && ageChecked && document?.canAccept && document?.version === version && document?.requestedLanguage === documentLanguage;

  const toggleAll = (checked: boolean) => {
    setTermsChecked(checked);
    setPrivacyChecked(checked);
    setAgeChecked(checked);
  };

  const accept = (event: React.FormEvent) => {
    event.preventDefault();
    if (!allChecked || sending.current) {
      return;
    }
    sending.current = true;
    const run = lifetime.current;
    setBusy(true);
    setFailed(false);
    api<unknown>({ method: 'POST', path: TERMS_ACCEPTANCE_PATH, body: { version, contentHash: document!.contentHash, language: document!.language, isAtLeast14: ageChecked } }).then(
      raw => {
        if (!run.active || lifetime.current !== run) return;
        const status = parseTermsStatus(raw);
        if (!status || status.currentVersion !== version || (status.isAccepted && status.acceptedVersion !== status.currentVersion)) {
          sending.current = false;
          setBusy(false);
          setFailed(true);
          return;
        }
        onAccepted(status);
      },
      async caught => {
        if (!run.active || lifetime.current !== run) return;
        sending.current = false;
        setBusy(false);
        if (isSessionLost(caught)) {
          onSessionLost();
          return;
        }
        setFailed(true);
        try {
          const status = parseTermsStatus(await api<unknown>({ method: 'GET', path: '/api/v1/users/me/terms' }));
          if (!run.active || lifetime.current !== run) return;
          if (status && (status.currentVersion !== version || status.isAccepted)) {
            onAccepted(status);
          }
        } catch {
          // Keep the error and retry action when the status cannot be refreshed.
        }
      },
    );
  };

  const required = (name: string) => dictionary.agreementRequired.replace('{name}', name);

  return (
    <main aria-labelledby={titleId} className={styles.agreementPage} data-terms-agreement lang={language} dir={language === 'ar' ? 'rtl' : 'ltr'}>
      <form className={styles.agreementCard} noValidate onSubmit={accept}>
        <div className={styles.agreementLockup}>
          <BrandIcon size={38} />
          <span className={styles.brandWordmarkSmall}>Juple</span>
        </div>
        <h1 className={styles.agreementTitle} id={titleId}>
          {dictionary.agreementTitle}
        </h1>
        <p className={styles.agreementSubtitle}>{dictionary.agreementSubtitle}</p>
        {document && !document.canAccept ? <div role="alert"><p>{dictionary.agreementDocumentUnavailable}</p>{language !== 'ko' ? <button className={styles.settingsAction} type="button" disabled={busy} data-read-korean-original onClick={() => { toggleAll(false); setLoaded(null); setOriginalFor(`${version}:${language}`); }}>{dictionary.agreementReadKoreanOriginal}</button> : null}</div> : null}
        {documentLanguage === 'ko' && language !== 'ko' ? <p data-korean-original-selected>{dictionary.agreementKoreanOriginalSelected}</p> : null}
        {document && document.language !== language ? <p lang={language} dir={language === 'ar' ? 'rtl' : 'ltr'}>{legalFallbackNotices[legalLanguage(language)]}</p> : null}
        {!document ? <div role="alert"><p>{dictionary.agreementLoadFailed}</p><button type="button" onClick={() => { setLoaded(null); setAttempt(value => value + 1); }}>{dictionary.retry}</button></div> : null}

        <label className={`${styles.agreementRow} ${styles.agreementAll}`}>
          <input checked={allChecked} data-agreement-all disabled={busy} onChange={event => toggleAll(event.target.checked)} type="checkbox" />
          <span>{dictionary.agreementAgreeAll}</span>
        </label>

        <AgreementItem
          checked={termsChecked}
          dataKey="terms"
          detailLabel={dictionary.agreementViewDetail}
          disabled={busy}
          label={required(dictionary.agreementTermsName)}
          onToggle={setTermsChecked}
          open={open === 'terms'}
          setOpen={isOpen => setOpen(isOpen ? 'terms' : null)}
        >
          {document ? <div lang={document.language} dir={document.language === 'ar' ? 'rtl' : 'ltr'}>
            <p>{document.version} · {document.language}</p>
            <Section title={document.document.title} body={document.document.intro} />
            {document.document.sections.map(section => <Section key={section.id} title={section.title} body={section.blocks.map(block => block.kind === 'p' ? block.text : block.items.join('\n')).join('\n\n')} />)}
          </div> : null}
          <a className={styles.agreementFullLink} href={`/terms?version=${encodeURIComponent(version)}&language=${encodeURIComponent(documentLanguage)}`} rel="noopener noreferrer" target="_blank">
            {dictionary.safetyTermsViewTerms}
          </a>
        </AgreementItem>

        <AgreementItem
          checked={privacyChecked}
          dataKey="privacy"
          detailLabel={dictionary.agreementViewDetail}
          disabled={busy}
          label={required(dictionary.agreementPrivacyName)}
          onToggle={setPrivacyChecked}
          open={open === 'privacy'}
          setOpen={isOpen => setOpen(isOpen ? 'privacy' : null)}
        >
          <Section body={dictionary.agreementPrivacyItemsBody} title={dictionary.agreementPrivacyItemsTitle} />
          <Section body={dictionary.agreementPrivacyPurposeBody} title={dictionary.agreementPrivacyPurposeTitle} />
          <Section body={dictionary.agreementPrivacyRetentionBody} title={dictionary.agreementPrivacyRetentionTitle} />
          <Section body={dictionary.agreementPrivacyRefusalBody} title={dictionary.agreementPrivacyRefusalTitle} />
          <a className={styles.agreementFullLink} href={`/privacy?language=${encodeURIComponent(documentLanguage)}`} rel="noopener noreferrer" target="_blank">
            {dictionary.safetyTermsViewPrivacy}
          </a>
        </AgreementItem>

        <label className={styles.agreementRow}>
          <input checked={ageChecked} data-agreement-age disabled={busy} onChange={event => setAgeChecked(event.target.checked)} type="checkbox" />
          <span>{required(dictionary.agreementAgeConfirmation)}</span>
        </label>
        <p className={styles.agreementSubtitle}>{dictionary.agreementAgeNotice}</p>

        {failed ? (
          <p className={styles.fieldError} role="alert">
            {dictionary.safetyTermsSaveFailed}
          </p>
        ) : null}
        <button className={`${styles.primaryAction} ${styles.agreementNext}`} data-agreement-next disabled={busy || !allChecked} type="submit">
          {busy ? dictionary.saving : dictionary.agreementNext}
        </button>
        <SubscriptionRights api={api} dictionary={dictionary} onSessionLost={onSessionLost} />
        {onClose ? <button type="button" data-agreement-return onClick={onClose}>{dictionary.close}</button> : null}
      </form>
    </main>
  );
}

function AgreementItem({
  checked,
  dataKey,
  detailLabel,
  disabled,
  label,
  onToggle,
  open,
  setOpen,
  children,
}: {
  readonly checked: boolean;
  readonly dataKey: Document;
  readonly detailLabel: string;
  readonly disabled: boolean;
  readonly label: string;
  readonly onToggle: (checked: boolean) => void;
  readonly open: boolean;
  readonly setOpen: (open: boolean) => void;
  readonly children: React.ReactNode;
}) {
  const panelId = useId();
  return (
    <div className={styles.agreementItem}>
      <div className={styles.agreementRow}>
        <label className={styles.agreementRowMain}>
          <input checked={checked} data-agreement-item={dataKey} disabled={disabled} onChange={event => onToggle(event.target.checked)} type="checkbox" />
          <span>{label}</span>
        </label>
        <button
          aria-controls={panelId}
          aria-expanded={open}
          aria-label={detailLabel}
          className={styles.agreementDetailButton}
          data-agreement-detail={dataKey}
          onClick={() => setOpen(!open)}
          type="button"
        >
          {open ? '⌃' : '›'}
        </button>
      </div>
      {open ? (
        <div className={styles.agreementDetail} id={panelId}>
          {children}
        </div>
      ) : null}
    </div>
  );
}

function Section({ title, body }: { readonly title: string; readonly body: string }) {
  return (
    <section className={styles.agreementSection}>
      <h2 className={styles.agreementSectionTitle}>{title}</h2>
      <p className={styles.agreementSectionBody}>{body}</p>
    </section>
  );
}
