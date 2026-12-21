import type { Metadata } from 'next';
import { cookies, headers } from 'next/headers';
import { LANGUAGE_COOKIE } from '../../lib/appI18n';
import { resolvePublicLocale } from '../../lib/i18n';
import { buildHomeMetadata, homeAcceptLanguage } from '../../lib/siteMetadata';
import { HomeView } from './HomeView';

/** "/": the site's indexable home (title, description, canonical juple.co.kr, the Juple icon); every other app route stays noindex. */
export async function generateMetadata(): Promise<Metadata> {
  return buildHomeMetadata(resolvePublicLocale((await cookies()).get(LANGUAGE_COOKIE)?.value, homeAcceptLanguage((await headers()).get('accept-language'))));
}

/** "/": Home (오늘 저장한 링크) once signed in; AppRoot shows the Juple landing (웹에서 시작하기) instead while signed out. */
export default function HomePage() {
  return <HomeView />;
}
