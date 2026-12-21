import type { MetadataRoute } from 'next';
import { HOME_DESCRIPTION } from '../lib/siteMetadata';

/** The site's name and icons. display 'browser': this describes the site, it does not turn it into an installable app. */
export default function manifest(): MetadataRoute.Manifest {
  return {
    name: 'Juple',
    short_name: 'Juple',
    description: HOME_DESCRIPTION.ko,
    lang: 'ko',
    start_url: '/',
    display: 'browser',
    icons: [
      { src: '/icon.png', sizes: '192x192', type: 'image/png' },
      { src: '/brand/juple-share-512.png', sizes: '512x512', type: 'image/png' },
    ],
  };
}
