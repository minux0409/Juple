import { buildLegalLinks } from '../legalLinks';

describe('buildLegalLinks', () => {
  it('has no links without a public web host', () => {
    expect(buildLegalLinks(undefined)).toEqual({ termsUrl: null, privacyUrl: null, accountDeletionUrl: null, businessInfoUrl: null });
    expect(buildLegalLinks('')).toEqual({ termsUrl: null, privacyUrl: null, accountDeletionUrl: null, businessInfoUrl: null });
    expect(buildLegalLinks('   ')).toEqual({ termsUrl: null, privacyUrl: null, accountDeletionUrl: null, businessInfoUrl: null });
  });

  it('builds HTTPS links on the configured host', () => {
    expect(buildLegalLinks('juple.co.kr')).toEqual({
      termsUrl: 'https://juple.co.kr/terms',
      privacyUrl: 'https://juple.co.kr/privacy',
      accountDeletionUrl: 'https://juple.co.kr/account-deletion',
      businessInfoUrl: 'https://juple.co.kr/business-info',
    });
  });

  it('refuses anything that is not a bare host', () => {
    for (const bad of ['https://dev.juple.co.kr', 'dev.juple.co.kr/path', 'a b.test', '-x.test']) {
      expect(buildLegalLinks(bad)).toEqual({ termsUrl: null, privacyUrl: null, accountDeletionUrl: null, businessInfoUrl: null });
    }
  });
});
