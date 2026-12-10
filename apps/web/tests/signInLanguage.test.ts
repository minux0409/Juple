import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { describe, it } from 'node:test';
import { APP_LANGUAGES } from '../lib/appI18n.ts';
import { signInLanguageParameters } from '../lib/signInLanguage.ts';

describe('the language of the Entra sign-in page', () => {
  it('is asked for every app language Entra lists, and for no other', () => {
    for (const language of APP_LANGUAGES) {
      const parameters = signInLanguageParameters(language);
      if (['vi', 'id', 'hi'].includes(language)) {
        assert.deepEqual(parameters, {}, language);
      } else {
        assert.match(parameters.ui_locales ?? '', /^[a-z]{2}-[A-Z]{2}$/, language);
        assert.equal(parameters.mkt, parameters.ui_locales, language);
      }
    }
    assert.deepEqual(signInLanguageParameters('el'), {});
  });

  it('is the same table as the mobile app\'s', () => {
    const read = (relative: string) => readFileSync(new URL(relative, import.meta.url), 'utf8').replaceAll('\r\n', '\n');
    assert.equal(read('../lib/signInLanguage.ts'), read('../../mobile/src/auth/signInLanguage.ts'));
  });
});
