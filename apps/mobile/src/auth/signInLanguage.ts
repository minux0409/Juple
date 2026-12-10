/**
 * The language of Microsoft Entra External ID's hosted sign-in page, asked for with the parameters its documentation shows
 * (ui_locales and mkt, language-REGION):
 * https://learn.microsoft.com/en-us/entra/external-id/customers/how-to-customize-languages-customers
 * Only languages that page lists are asked for. Vietnamese, Indonesian and Hindi are not on it, so nothing is sent for them and
 * Entra chooses as it did before. It only affects what the page says - never the policy, the tokens or the redirect.
 */
const ENTRA_LOCALES: Readonly<Record<string, string>> = {
  ko: 'ko-KR',
  en: 'en-US',
  ja: 'ja-JP',
  'zh-Hans': 'zh-CN',
  'zh-Hant': 'zh-HK',
  es: 'es-ES',
  fr: 'fr-FR',
  de: 'de-DE',
  it: 'it-IT',
  'pt-BR': 'pt-BR',
  th: 'th-TH',
  ru: 'ru-RU',
  tr: 'tr-TR',
  ar: 'ar-SA',
};

export function signInLanguageParameters(language: string): Record<string, string> {
  const locale = ENTRA_LOCALES[language];
  return locale ? { ui_locales: locale, mkt: locale } : {};
}
