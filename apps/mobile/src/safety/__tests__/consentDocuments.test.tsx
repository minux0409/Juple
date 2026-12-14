import { parsePublishedTerms } from '../termsDocument';
import i18n from '../../i18n';
import historical from '../../../../../backend/src/Juple.Application/Safety/LegacyPublishedTerms.json';
import { parseTermsStatus } from '../safetyApi';

beforeAll(async () => { await i18n.changeLanguage('ko'); });

it('preserves the real acceptance fact when an old client ignores additive enforcement metadata', () => {
  const status = parseTermsStatus({ currentVersion: '2026-10-14', acceptedVersion: null, isAccepted: false, enforceAcceptance: false });
  expect(status).toEqual({ currentVersion: '2026-10-14', acceptedVersion: null, isAccepted: false });
});

it('refuses malformed or stale canonical documents instead of using bundled agreement translations', () => {
  expect(parsePublishedTerms(null, 'new')).toBeNull();
  expect(parsePublishedTerms({ version: 'old' }, 'new')).toBeNull();
});

it('reads the actual historical version from the server without promoting it to the newer public version', () => {
  const payload = { ...historical, requestedLanguage: 'ko', canAccept: true };
  expect(parsePublishedTerms(payload, '2026-10-14')?.document.updated).toBe('2026-10-14');
  expect(parsePublishedTerms(payload, '2026-10-25')).toBeNull();
  const untranslated = parsePublishedTerms({ ...payload, requestedLanguage: 'en', canAccept: false }, '2026-10-14');
  expect(untranslated?.canAccept).toBe(false);
  expect(untranslated?.language).toBe('ko');
  expect(untranslated?.requestedLanguage).toBe('en');
});
