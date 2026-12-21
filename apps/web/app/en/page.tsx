import type { Metadata } from 'next';
import { buildHomeMetadata } from '../../lib/siteMetadata';
import { PublicHome } from '../_components/PublicHome';

export const metadata: Metadata = buildHomeMetadata('en', '/en');

export default function Page() {
  return <PublicHome language="en" />;
}
