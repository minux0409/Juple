import { headers } from 'next/headers';
import { connection } from 'next/server';
import { isInAppBrowser, resolveAppDownload, resolveMobileOs, DEFAULT_GOOGLE_PLAY_URL } from '../../lib/appDownload';
import { getAppDictionary } from '../../lib/appDictionary';
import { localizedBusinessFacts } from '../../lib/businessFacts';
import { readLegalOperatorConfig } from '../../lib/legalConfig';
import { resolveClientPlatform } from '../../lib/platform';
import { planLandingStore } from '../../lib/publicLanding';
import { isPublicOnly } from '../../lib/publicOnly';
import { buildHomeStructuredData } from '../../lib/siteMetadata';
import { storeConfig } from '../../lib/storeConfig';
import { readWebAppConfig, WEB_APP_CONFIG_ENV } from '../../lib/webAppConfig';
import { AppRoot } from '../(app)/AppRoot';
import { JupleLanding } from './JupleLanding';

/**
 * The home page at its fixed-language address (/ko, /en): the same landing as "/" shows a signed-out visitor, in the address's
 * language, whatever the browser or the saved choice says. Nothing is saved, so the person's language setting stays as it was.
 */
export async function PublicHome({ language }: { readonly language: 'ko' | 'en' }) {
  await connection();
  const requestHeaders = await headers();
  const userAgent = requestHeaders.get('user-agent');
  const path = `/${language}` as const;
  if (isPublicOnly()) {
    const store = planLandingStore({ platform: resolveClientPlatform(userAgent), googlePlayUrl: storeConfig.googlePlayUrl });
    const json = buildHomeStructuredData({ googlePlayUrl: storeConfig.googlePlayUrl ?? DEFAULT_GOOGLE_PLAY_URL, appStoreUrl: storeConfig.appStoreUrl ?? null }, language, path);
    return (
      <>
        <script dangerouslySetInnerHTML={{ __html: json }} type="application/ld+json" />
        <div lang={language}>
          <JupleLanding locale={language} store={store} />
        </div>
      </>
    );
  }
  const env: Record<string, string | undefined> = {};
  for (const name of Object.values(WEB_APP_CONFIG_ENV)) {
    env[name] = process.env[name];
  }
  const result = readWebAppConfig(env);
  const dictionary = getAppDictionary(language);
  const appDownload = resolveAppDownload({ googlePlayUrl: process.env.GOOGLE_PLAY_URL, appStoreUrl: process.env.APP_STORE_URL });
  return (
    <>
      <script dangerouslySetInnerHTML={{ __html: buildHomeStructuredData(appDownload, language, path) }} type="application/ld+json" />
      <AppRoot
        appDownload={appDownload}
        businessFacts={localizedBusinessFacts(readLegalOperatorConfig(), dictionary)}
        config={result.ok ? result.config : null}
        dictionary={dictionary}
        inAppBrowser={isInAppBrowser(userAgent)}
        language={language}
        languagePreference={language}
        mobileOs={resolveMobileOs(userAgent)}
        publicEntry
      >
        {null}
      </AppRoot>
    </>
  );
}
