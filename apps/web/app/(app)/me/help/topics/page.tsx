'use client';

import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { WEB_HELP_SECTIONS, webHelpBody } from '../../../../../lib/webHelp';
import { useSignedInApp } from '../../../AppRoot';
import { SettingsPage } from '../../SettingsPage';
import styles from '../../../app.module.css';

/** Detailed reference is separate from the short interactive tours; only one category is expanded at a time. */
export default function HelpTopicsPage() {
  const { dictionary } = useSignedInApp();
  const requested = useSearchParams().get('section');
  const section = WEB_HELP_SECTIONS.find(value => value.id === requested);
  return (
    <SettingsPage backHref="/me/help" title={section ? dictionary[`helpSection_${section.id}`] : dictionary.helpGuideTitle}>
      {section ? <>
        <Link className={styles.settingsAction} href="/me/help/topics">{dictionary.back}</Link>
        <div className={styles.settingsCard} data-web-help-section={section.id}>
          {section.topics.map(topic => <details className={styles.helpTopic} key={topic}>
            <summary>{dictionary[`helpTopic_${topic}_Title`]}</summary>
            <p style={{whiteSpace:'pre-line',overflowWrap:'anywhere'}}>{webHelpBody(topic,dictionary)}</p>
          </details>)}
        </div>
      </> : <div className={styles.settingsCard} data-web-help-index>
        {WEB_HELP_SECTIONS.map(value => <Link className={`${styles.settingsRow} ${styles.settingsRowAction}`} href={`/me/help/topics?section=${value.id}`} key={value.id}>
          {dictionary[`helpSection_${value.id}`]}
        </Link>)}
      </div>}
    </SettingsPage>
  );
}
