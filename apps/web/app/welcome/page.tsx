import type { Metadata } from 'next';
import { cookies, headers } from 'next/headers';
import { LANGUAGE_COOKIE } from '../../lib/appI18n';
import { DEFAULT_GOOGLE_PLAY_URL } from '../../lib/appDownload';
import { resolvePublicLocale } from '../../lib/i18n';
import { resolveClientPlatform } from '../../lib/platform';
import { planLandingStore } from '../../lib/publicLanding';
import { buildHomeMetadata, buildHomeStructuredData, homeAcceptLanguage } from '../../lib/siteMetadata';
import { storeConfig } from '../../lib/storeConfig';
import { JupleLanding } from '../_components/JupleLanding';

/**
 * The public landing page in public-only launch mode (lib/publicOnly.ts rewrites "/" here): the shared Juple landing without any
 * sign-in. Rendered per request: the store link, the operator details and the language are read at runtime.
 */
export const dynamic = 'force-dynamic';

// The same indexable home metadata as "/" (it is "/" in public-only mode; canonical "/", and robots.txt keeps /welcome itself uncrawled).
export async function generateMetadata(): Promise<Metadata> {
  return buildHomeMetadata(resolvePublicLocale((await cookies()).get(LANGUAGE_COOKIE)?.value, homeAcceptLanguage((await headers()).get('accept-language'))));
}

export default async function WelcomePage() {
  const requestHeaders = await headers();
  const locale = resolvePublicLocale((await cookies()).get(LANGUAGE_COOKIE)?.value, homeAcceptLanguage(requestHeaders.get('accept-language')));
  const store = planLandingStore({ platform: resolveClientPlatform(requestHeaders.get('user-agent')), googlePlayUrl: storeConfig.googlePlayUrl });
  const structuredData = buildHomeStructuredData({ googlePlayUrl: storeConfig.googlePlayUrl ?? DEFAULT_GOOGLE_PLAY_URL, appStoreUrl: storeConfig.appStoreUrl ?? null }, locale);
  return (
    <>
      <script dangerouslySetInnerHTML={{ __html: structuredData }} type="application/ld+json" />
      <JupleLanding locale={locale} store={store} />
    </>
  );
}
