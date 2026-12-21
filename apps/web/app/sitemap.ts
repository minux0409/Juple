import type { MetadataRoute } from 'next';
import { HOME_LANGUAGE_URLS, HOME_PATHS, SITE_URL } from '../lib/siteMetadata';

/**
 * The pages meant for search: the home page and the public legal pages (their canonical addresses). Nothing signed-in, no shared
 * Collection, no sign-in page. No lastModified: the real change date of these pages is not tracked, and a guessed one would mislead.
 */
export default function sitemap(): MetadataRoute.Sitemap {
  const url = (path: string) => new URL(path, SITE_URL).toString();
  // Each home address lists all of them (hreflang), itself included.
  const home = Object.values(HOME_PATHS).map(path => ({ url: url(path), alternates: { languages: HOME_LANGUAGE_URLS } }));
  return [...home, ...['/privacy', '/terms', '/account-deletion'].map(path => ({ url: url(path) }))];
}
