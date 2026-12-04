import { useIncomingShare } from '../share/useIncomingShare';
import { TermsAgreementScreen } from './TermsAgreementScreen';
import type { TermsOnboarding } from './useTermsOnboarding';

/** The Agreement screen wired to the account's Terms state - one wiring for sign-in, a shared link and the mid-session overlay. */
export function TermsAgreement({ terms, inlineDetail }: { readonly terms: TermsOnboarding; readonly inlineDetail?: boolean }) {
  const { pendingShare } = useIncomingShare();
  const document = terms.document;
  return (
    <TermsAgreementScreen
      key={document ? document.version + document.contentHash + document.requestedLanguage : 'unavailable'}
      document={document}
      hasPendingShare={pendingShare !== null}
      inlineDetail={inlineDetail}
      isSaving={terms.isSaving}
      onAccept={() => { terms.accept().catch(() => undefined); }}
      onReadKoreanOriginal={terms.readKoreanOriginal}
      saveFailed={terms.saveFailed}
    />
  );
}
