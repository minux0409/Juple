import type { MetadataRoute } from 'next';
import { SITE_URL } from '../lib/siteMetadata';

/**
 * The pages meant for search: the home page and the public legal pages (their canonical addresses). Nothing signed-in, no shared
 * Collection, no sign-in page. No lastModified: the real change date of these pages is not tracked, and a guessed one would mislead.
 */
export default function sitemap(): MetadataRoute.Sitemap {
  return ['/', '/privacy', '/terms', '/account-deletion'].map(path => ({ url: new URL(path, SITE_URL).toString() }));
}
