'use client';

import { WEB_HELP_SECTIONS, webHelpBody } from '../../../../lib/webHelp';
import { TOUR_GUIDES } from '../../../../lib/tour';
import { useSignedInApp } from '../../AppRoot';
import { useTour } from '../../TourProvider';
import { SettingsPage } from '../SettingsPage';
import styles from '../../app.module.css';

/**
 * 도움말 > 기능 가이드: every guide can be started here at any time. Short title, one line, and 가이드 보기 - the text of a step is shown
 * on the page itself by the tour. Guides for features the browser does not have (the share menu, the 1x1 Home screen shortcut) are
 * not listed; one line says some guides exist only in the mobile app.
 */
export default function HelpPage() {
  const { dictionary } = useSignedInApp();
  const { start } = useTour();
  return (
    <SettingsPage subtitle={dictionary.tourHelpIntro} title={dictionary.tourHelpTitle}>
      <div data-web-help>
        {WEB_HELP_SECTIONS.map(section => <section key={section.id} className={styles.settingsSection}>
          <h2 className={styles.sectionHeading}>{dictionary[`helpSection_${section.id}`]}</h2>
          <div className={styles.settingsCard}>{section.topics.map(topic => <details className={styles.helpTopic} key={topic}>
            <summary>{dictionary[`helpTopic_${topic}_Title`]}</summary>
            <p style={{whiteSpace:'pre-line',overflowWrap:'anywhere'}}>{webHelpBody(topic,dictionary)}</p>
          </details>)}</div>
        </section>)}
      </div>
      <div className={`${styles.settingsCard} ${styles.guideList}`} data-guide-list>
        {TOUR_GUIDES.map(guide => (
          <div className={styles.guideRow} key={guide.id}>
            <div className={styles.guideRowText}>
              <h2 className={styles.guideRowTitle}>{dictionary[`tourGuide_${guide.id}_Title`]}</h2>
              <p className={styles.guideRowSummary}>{dictionary[`tourGuide_${guide.id}_Summary`]}</p>
            </div>
            <button
              aria-label={`${dictionary.tourStart}: ${dictionary[`tourGuide_${guide.id}_Title`]}`}
              className={styles.settingsAction}
              data-guide-start={guide.id}
              onClick={() => start(guide.id)}
              type="button"
            >
              {dictionary.tourStart}
            </button>
          </div>
        ))}
      </div>
      <p className={styles.settingsNote}>{dictionary.tourMobileOnlyNote}</p>
    </SettingsPage>
  );
}
