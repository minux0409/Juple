import type { NextConfig } from 'next';
import { authCallbackPath, authCallbackSecurityHeaders, homeLanguagePages, legalPages, legalPathGroup, legalSecurityHeaders, publicAssetPathGroup, publicAssets, securityHeaders } from './lib/securityHeaders.ts';

const nextConfig: NextConfig = {
  // Server Components render server-side (no client bundle secret exposure), but the "load more"
  // pagination below is a Client Component that must call the Public API directly from the
  // browser - see PUBLIC_API_BASE_URL in lib/publicApi.ts for why NEXT_PUBLIC_ is required there.

  // Traces only the files `next start`'s server actually needs into `.next/standalone` (see
  // node_modules/next/dist/docs/01-app/03-api-reference/05-config/01-next-config-js/output.md) -
  // the production Docker image (see Dockerfile) copies just that output, not the full
  // node_modules/Next.js compiler.
  output: 'standalone',
  productionBrowserSourceMaps: false,

  // The Next.js development indicator (the round 'N' badge, development only) is not Juple UI - hidden. Compile / runtime errors are still
  // shown in development (node_modules/next/dist/docs/01-app/03-api-reference/05-config/01-next-config-js/devIndicators.md); no effect on production.
  devIndicators: false,

  // www is only an old-habit spelling of the one public address: moved there for good, path and query kept.
  async redirects() {
    return [{ source: '/:path*', has: [{ type: 'host' as const, value: 'www.juple.co.kr' }], destination: 'https://juple.co.kr/:path*', permanent: true }];
  },

  async headers() {
    return [
      // Everything is link-only and noindex, except the public home "/" and the public legal pages (search engines and Google Play
      // need to open and index them) and the MSAL redirect bridge (same headers, but frameable by this origin for silent token
      // renewal - see securityHeaders.ts). `.+` keeps "/" itself out of the first rule; it gets the indexable headers below.
      { source: `/:path((?!(?:${legalPathGroup}|${authCallbackPath}|${publicAssetPathGroup}|${homeLanguagePages.join('|')})(?:/|$)).+)`, headers: [...securityHeaders] },
      { source: '/', headers: [...legalSecurityHeaders] },
      ...homeLanguagePages.map(page => ({ source: `/${page}`, headers: [...legalSecurityHeaders] })),
      ...legalPages.map(page => ({ source: `/${page}`, headers: [...legalSecurityHeaders] })),
      { source: `/${authCallbackPath}`, headers: [...authCallbackSecurityHeaders] },
      ...publicAssets.map(asset => ({ source: asset === 'brand' ? '/brand/:file*' : `/${asset}`, headers: [...legalSecurityHeaders] })),
    ];
  },
};

export default nextConfig;
