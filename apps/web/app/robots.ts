import type { MetadataRoute } from 'next';
import { SITE_URL } from '../lib/siteMetadata';

/**
 * Crawling: the public home ("/"), the legal pages and the static assets they need (Next's /_next/ scripts and styles, /brand/ images)
 * are crawlable; the signed-in app's routes, the sign-in bridge and the shared-Collection viewer are not. A shared Collection is
 * link-only (docs/product-overview.md's trust principles) and must never be discovered through search - it ALSO keeps its own noindex
 * (meta and X-Robots-Tag). robots.txt is only a crawler hint: access is enforced by sign-in and the server, never by this file.
 * Only paths that exist in app/ are listed.
 */
export default function robots(): MetadataRoute.Robots {
  return {
    rules: {
      userAgent: '*',
      allow: '/',
      disallow: [
        '/c/',
        '/auth/',
        '/archive',
        '/collections',
        '/items',
        '/me',
        '/notifications',
        '/save',
        '/shared',
        '/welcome',
        '/public-only-not-found',
      ],
    },
    sitemap: `${SITE_URL}/sitemap.xml`,
  };
}
