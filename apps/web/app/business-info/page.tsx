import type { Metadata } from 'next';
import Link from 'next/link';
import { notFound } from 'next/navigation';
import { localizedBusinessFacts } from '../../lib/businessFacts';
import { getAppDictionary } from '../../lib/appDictionary';
import { readLegalOperatorConfig } from '../../lib/legalConfig';
import { legalLanguage } from '../../lib/legalDocumentPolicy.generated';
import { requestLegalLanguage } from '../_legal/requestLegalLanguage';

// Public, no sign-in: the same operator facts as the sign-in page's dialog, with an address of their own so the apps can open them.
// Rendered per request because the values come from the deployment's configuration; nothing is written here.
export const dynamic = 'force-dynamic';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default async function Page({ searchParams }: { searchParams: Promise<{ language?: string }> }) {
  const language = legalLanguage(await requestLegalLanguage((await searchParams).language));
  const dictionary = getAppDictionary(language);
  const facts = localizedBusinessFacts(readLegalOperatorConfig(), dictionary);
  if (facts.length === 0) {
    notFound();
  }

  return (
    <main className="legalMain" lang={language} dir={language === 'ar' ? 'rtl' : 'ltr'}>
      <header className="legalHeader">
        <Link className="legalBrand" href="/">
          Juple
        </Link>
      </header>
      <article>
        <h1 className="legalTitle">{dictionary.businessInfoTitle}</h1>
        <dl>
          {facts.map(fact => (
            <div key={fact.label}>
              <dt>{fact.label}</dt>
              {/* The values are the operator's registered Korean data (an email is language-neutral). */}
              <dd lang={fact.value.includes('@') ? undefined : 'ko'}>{fact.value}</dd>
            </div>
          ))}
        </dl>
      </article>
    </main>
  );
}
