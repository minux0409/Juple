import type { Metadata } from 'next';
import { cookies, headers } from 'next/headers';
import { getAppDictionary } from '../../lib/appDictionary';
import { isRtlLanguage, LANGUAGE_COOKIE, parseLanguagePreference, resolveAppLanguage } from '../../lib/appI18n';
import { PublicStatePage } from '../_components/PublicStatePage';

/**
 * Where an account deletion lands when Apple's authorization could not be removed for the person: how to remove Juple in their
 * Apple Account. Public and static in content - no session, no query, nothing about the deleted account.
 */
export const dynamic = 'force-dynamic';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default async function AccountDeletedPage() {
  const language = resolveAppLanguage(
    parseLanguagePreference((await cookies()).get(LANGUAGE_COOKIE)?.value),
    (await headers()).get('accept-language'),
  );
  const dictionary = getAppDictionary(language);
  return (
    <PublicStatePage
      dir={isRtlLanguage(language) ? 'rtl' : undefined}
      external={{ href: 'https://support.apple.com/102571', label: dictionary.appleRemovalOpen }}
      homeLabel={dictionary.close}
      lang={language}
      message={dictionary.appleRemovalMessage}
      title={dictionary.appleRemovalTitle}
    />
  );
}
