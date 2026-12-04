'use client';

import { usePathname } from 'next/navigation';

/**
 * The home page's JSON-LD (lib/siteMetadata.ts buildHomeStructuredData), rendered by the signed-in app's layout because "/"'s own page
 * content is only drawn after sign-in. Server-rendered into the first HTML of "/" only; no other route of the app carries it.
 */
export function HomeStructuredData({ json }: { readonly json: string }) {
  if (usePathname() !== '/') {
    return null;
  }
  return <script dangerouslySetInnerHTML={{ __html: json }} type="application/ld+json" />;
}
