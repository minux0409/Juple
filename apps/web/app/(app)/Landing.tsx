'use client';

import Link from 'next/link';
import { useState } from 'react';
import type { AppDownload } from '../../lib/appDownload';
import type { SocialProvider } from '../../lib/jupleSession';
import { SocialSignInButtons } from './SocialSignInButtons';
import type { AppDictionary, AppLanguage } from '../../lib/appI18n';
import { legalDocumentLink } from '../../lib/legalDocumentPolicy.generated';
import { BrandIcon } from './BrandIcon';
import { Glyph } from './Glyph';
import { Modal } from './Modal';
import styles from './app.module.css';

export interface BusinessFact {
  readonly label: string;
  readonly value: string;
}

/** Signed out: one focused entry into sign-up / sign-in - Google or Apple when configured, else the Entra page. */
export function Landing({
  dictionary,
  notice,
  onSignIn,
  onSocialSignIn,
  businessFacts,
  language = 'ko',
  download,
}: {
  readonly dictionary: AppDictionary;
  readonly notice: string | null;
  readonly onSignIn: () => void;
  /** Set = Google / Apple sign-in: its two buttons replace the Entra button and note. */
  readonly onSocialSignIn?: (provider: SocialProvider) => void;
  readonly businessFacts: readonly BusinessFact[];
  readonly language?: AppLanguage;
  /** The official store listings (lib/appDownload.ts): plain links in the footer, so visitors and crawlers can reach both apps. */
  readonly download?: AppDownload;
}) {
  const [businessOpen, setBusinessOpen] = useState(false);
  const features = [
    { icon: 'Link' as const, label: dictionary.signInFeatureSave },
    { icon: 'Folder' as const, label: dictionary.signInFeatureOrganize },
    { icon: 'People' as const, label: dictionary.signInFeatureShare },
  ];
  return (
    <main className={styles.signInPage}>
      <div className={styles.signInLayout}>
        <section className={styles.signInBrandPanel} aria-labelledby="sign-in-brand-title">
          <div className={styles.brandLockup}>
            <BrandIcon size={58} />
            <span className={styles.brandWordmark}>Juple</span>
          </div>
          <h1 className={styles.signInHeadline} id="sign-in-brand-title">
            {dictionary.signInHeadlineLine1}
            <br />
            {dictionary.signInHeadlineLine2}
          </h1>
          <p className={styles.signInSupporting}>{dictionary.signInSupportingText}</p>
          <ul className={styles.signInFeatures}>
            {features.map(feature => (
              <li key={feature.icon}>
                <Glyph name={feature.icon} size={19} />
                <span>{feature.label}</span>
              </li>
            ))}
          </ul>
        </section>
        <section className={styles.signInCard} aria-labelledby="sign-in-title">
          <h2 className={styles.signInTitle} id="sign-in-title">{dictionary.signInTitle}</h2>
          <p className={styles.signInDescription}>{dictionary.signInDescription}</p>
          {notice ? <p className={styles.notice} role="alert">{notice}</p> : null}
          {onSocialSignIn ? (
            <SocialSignInButtons dictionary={dictionary} onSignIn={onSocialSignIn} />
          ) : (
            <>
              <button className={styles.signInButton} onClick={onSignIn} type="button">{dictionary.signIn}</button>
              <p className={styles.authProviderNote}>{dictionary.signInMicrosoftNote}</p>
            </>
          )}
        </section>
        <footer className={styles.signInFooter}>
          <nav aria-label={dictionary.termsLink}>
            <Link href={legalDocumentLink('/privacy', language)!}>{dictionary.privacyLink}</Link>
            <Link href={legalDocumentLink('/terms', language)!}>{dictionary.termsLink}</Link>
            <Link href={legalDocumentLink('/account-deletion', language)!}>{dictionary.accountDeletionLink}</Link>
            {download ? <a data-store="google-play" href={download.googlePlayUrl} rel="noopener noreferrer" target="_blank">{dictionary.appGooglePlay}</a> : null}
            {download?.appStoreUrl ? <a data-store="app-store" href={download.appStoreUrl} rel="noopener noreferrer" target="_blank">{dictionary.appAppStore}</a> : null}
            {businessFacts.length > 0 ? <button onClick={() => setBusinessOpen(true)} type="button">{dictionary.businessInfo}</button> : null}
          </nav>
        </footer>
      </div>
      <Modal closeLabel={dictionary.close} onClose={() => setBusinessOpen(false)} open={businessOpen} title={dictionary.businessInfoTitle}>
        {/* The labels follow the page's language; the values are the operator's registered Korean data (the email is language-neutral). */}
        <dl className={styles.businessFacts}>
          {businessFacts.map(fact => <div key={fact.label}><dt>{fact.label}</dt><dd lang={fact.value.includes('@') ? undefined : 'ko'}>{fact.value}</dd></div>)}
        </dl>
      </Modal>
    </main>
  );
}

/** A centered state: checking the login, a configuration problem, or a failure with a retry. */
export function CenteredMessage({
  title,
  message,
  busy = false,
  action,
}: {
  readonly title?: string;
  readonly message: string;
  readonly busy?: boolean;
  readonly action?: { readonly label: string; readonly onPress: () => void };
}) {
  return (
    <main aria-busy={busy} className={styles.centered}>
      <div className={styles.stateCard} data-nosnippet={busy ? '' : undefined} role={busy ? 'status' : undefined}>
        {busy ? <div aria-hidden className={styles.spinner} /> : null}
        {busy ? <div className={styles.stateBrand}><BrandIcon size={34} /><span className={styles.brandWordmarkSmall}>Juple</span></div> : null}
        {title ? <h1 className={styles.stateTitle}>{title}</h1> : null}
        <p className={styles.stateMessage}>{message}</p>
        {action ? (
          <button className={styles.secondaryButton} onClick={action.onPress} type="button">
            {action.label}
          </button>
        ) : null}
      </div>
    </main>
  );
}
