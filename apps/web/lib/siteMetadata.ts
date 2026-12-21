import type { Metadata } from 'next';

/**
 * The site's own link-preview metadata (the landing page, the legal pages, the 404 page): the Juple name, a real description and the
 * Juple app icon as the preview image. The canonical address is the Production domain - the only one meant to be passed around.
 *
 * A shared Collection keeps its own, stricter policy (lib/shareView.ts buildShareMetadata): its page replaces openGraph and twitter
 * entirely, so a share preview never gets this image or any content.
 */
export const SITE_URL = 'https://juple.co.kr';
export const SITE_SHARE_IMAGE = { url: '/brand/juple-share-512.png', width: 512, height: 512, alt: 'Juple' } as const;

export function buildSiteMetadata(description: string, path: string): Metadata {
  const url = new URL(path, SITE_URL).toString();
  return {
    title: 'Juple',
    description,
    alternates: { canonical: url },
    openGraph: {
      title: 'Juple',
      description,
      url,
      siteName: 'Juple',
      type: 'website',
      images: [SITE_SHARE_IMAGE],
    },
    twitter: { card: 'summary', title: 'Juple', description, images: [SITE_SHARE_IMAGE.url] },
  };
}

/**
 * The public home page ("/", and /welcome which canonicalises to it) is the one page of the site meant for search engines besides the
 * legal pages: it is indexable and names both spellings of the brand (Juple / 주플) so they are recognised as one service. Everything
 * else keeps the root layout's noindex. The page holds no personal data: the signed-in app is drawn in the browser after sign-in.
 */
export const HOME_TITLE = {
  en: 'Juple (주플) - Save, Organize and Share Links',
  ko: 'Juple (주플) - 링크 저장·관리·공유',
} as const;

export const HOME_DESCRIPTION = {
  en: 'Save websites, videos and articles with Juple. Organize your links into collections and share them with friends across Android, iOS and web.',
  ko: '주플(Juple)은 웹사이트, 동영상, 기사 등 다양한 링크를 저장하고 컬렉션으로 정리하며 친구와 공유할 수 있는 링크 관리 서비스입니다.',
} as const;

/** The addresses of the home page: one fixed-language URL each, and "/" (language negotiated) as x-default. */
export const HOME_PATHS = { ko: '/ko', en: '/en', 'x-default': '/' } as const;
export const HOME_LANGUAGE_URLS: Record<string, string> = Object.fromEntries(
  Object.entries(HOME_PATHS).map(([language, path]) => [language, new URL(path, SITE_URL).toString()]),
);

export function buildHomeMetadata(locale: string, path: '/' | '/ko' | '/en' = '/'): Metadata {
  const language = locale === 'ko' ? 'ko' : 'en';
  const description = HOME_DESCRIPTION[language];
  const title = HOME_TITLE[language];
  const site = buildSiteMetadata(description, path);
  return {
    ...site,
    title,
    alternates: { ...site.alternates, languages: HOME_LANGUAGE_URLS },
    robots: { index: true, follow: true },
    openGraph: { ...site.openGraph, title, locale: language === 'ko' ? 'ko_KR' : 'en_US' },
    twitter: { ...site.twitter, title },
  };
}

/**
 * schema.org data for the home page: who Juple is, the site, and the app with its two official store listings. Only facts the page
 * and the stores themselves state - no rating, review, download count, user count or price (store prices are localized by each store
 * and are never served by Juple). applicationCategory is the value the official App Store listing publishes (Google Play lists Juple
 * under Productivity, which schema.org has no value for).
 */
export function buildHomeStructuredData(download: { readonly googlePlayUrl: string; readonly appStoreUrl: string | null }, locale = 'en', path: '/' | '/ko' | '/en' = '/'): string {
  const language = locale === 'ko' ? 'ko' : 'en';
  const description = HOME_DESCRIPTION[language];
  const pageUrl = new URL(path, SITE_URL).toString();
  const stores = [download.googlePlayUrl, ...(download.appStoreUrl ? [download.appStoreUrl] : [])];
  const logo = new URL('/brand/juple-app-icon-256.png', SITE_URL).toString();
  const data = {
    '@context': 'https://schema.org',
    '@graph': [
      {
        '@type': 'Organization',
        '@id': `${SITE_URL}/#organization`,
        name: 'Juple',
        alternateName: '주플',
        url: `${SITE_URL}/`,
        logo,
        sameAs: stores,
      },
      {
        '@type': 'WebSite',
        '@id': `${SITE_URL}/#website`,
        name: 'Juple',
        alternateName: ['주플', 'Juple (주플)'],
        url: `${SITE_URL}/`,
        description,
        inLanguage: ['ko', 'en'],
        publisher: { '@id': `${SITE_URL}/#organization` },
      },
      {
        '@type': 'WebPage',
        '@id': `${pageUrl}#webpage`,
        url: pageUrl,
        name: HOME_TITLE[language],
        description,
        inLanguage: language,
        isPartOf: { '@id': `${SITE_URL}/#website` },
        about: { '@id': `${SITE_URL}/#app` },
      },
      {
        '@type': 'SoftwareApplication',
        '@id': `${SITE_URL}/#app`,
        name: 'Juple',
        alternateName: '주플',
        description,
        url: `${SITE_URL}/`,
        image: logo,
        applicationCategory: 'BusinessApplication',
        operatingSystem: 'Android, iOS, Web',
        downloadUrl: stores,
        publisher: { '@id': `${SITE_URL}/#organization` },
      },
    ],
  };
  // "<" escaped so the JSON can never close the surrounding <script> element.
  return JSON.stringify(data).replace(/</g, '\\u003c');
}
