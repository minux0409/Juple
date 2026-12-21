import { cookies, headers } from 'next/headers';
import { connection } from 'next/server';
import { getAppDictionary } from '../../lib/appDictionary';
import { LANGUAGE_COOKIE, parseLanguagePreference, resolveAppLanguage } from '../../lib/appI18n';
import { readWebAppConfig, WEB_APP_CONFIG_ENV } from '../../lib/webAppConfig';
import { readLegalOperatorConfig } from '../../lib/legalConfig';
import { localizedBusinessFacts } from '../../lib/businessFacts';
import { isInAppBrowser, resolveAppDownload, resolveMobileOs } from '../../lib/appDownload';
import { buildHomeStructuredData, homeAcceptLanguage } from '../../lib/siteMetadata';
import { AppRoot } from './AppRoot';
import { HomeStructuredData } from './HomeStructuredData';

/**
 * The signed-in Juple Web app (/, /archive, /collections, /items, /me). Rendered per request so the sign-in configuration is read from
 * the RUNTIME environment (one image for every environment) - and only the public names in WEB_APP_CONFIG_ENV are read and passed
 * to the browser, never the environment itself. The language is the person's 언어 choice (a per-browser cookie; absent = the
 * browser's own languages), and only that language's strings are sent. The public viewer (/c/...), the legal pages and the
 * /auth/callback bridge live outside this group and never require sign-in.
 *
 * `modal` is the parallel slot of the Quick Detail sheet (@modal): a link opened by a click inside the app rises over the current page.
 */
export default async function SignedInAppLayout({ children, modal }: { children: React.ReactNode; modal: React.ReactNode }) {
  await connection();
  const env: Record<string, string | undefined> = {};
  for (const name of Object.values(WEB_APP_CONFIG_ENV)) {
    env[name] = process.env[name];
  }
  const result = readWebAppConfig(env);
  const preference = parseLanguagePreference((await cookies()).get(LANGUAGE_COOKIE)?.value);
  const requestHeaders = await headers();
  const language = resolveAppLanguage(preference, homeAcceptLanguage(requestHeaders.get('accept-language')));
  const dictionary = getAppDictionary(language);
  const legal = readLegalOperatorConfig();
  const businessFacts = localizedBusinessFacts(legal, dictionary);

  const appDownload = resolveAppDownload({ googlePlayUrl: process.env.GOOGLE_PLAY_URL, appStoreUrl: process.env.APP_STORE_URL });
  const mobileOs = resolveMobileOs(requestHeaders.get('user-agent'));

  return (
    <>
      <HomeStructuredData json={buildHomeStructuredData(appDownload, language)} />
      <AppRoot
        appDownload={appDownload}
        inAppBrowser={isInAppBrowser(requestHeaders.get('user-agent'))}
        mobileOs={mobileOs}
        config={result.ok ? result.config : null}
        dictionary={dictionary}
        language={language}
        languagePreference={preference}
        businessFacts={businessFacts}
      >
        {children}
        {modal}
      </AppRoot>
    </>
  );
}
