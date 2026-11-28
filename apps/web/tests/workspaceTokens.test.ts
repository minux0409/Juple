import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {it} from 'node:test';

it('does not overwrite a shared color token with a typography or layout value',()=>{
  const css=readFileSync(new URL('../app/(app)/app.module.css',import.meta.url),'utf8');
  const scope=css.slice(css.indexOf('.shell,'),css.indexOf('\n}',css.indexOf('.shell,')));
  const names=[...scope.matchAll(/(--[a-z][\w-]*)\s*:/g)].map(match=>match[1]);
  assert.equal(new Set(names).size,names.length,'shared tokens must have one unambiguous definition');
  assert.match(scope,/--text-secondary:\s*var\(--app-text-secondary\)/);
  assert.doesNotMatch(css,/font-size:\s*var\(--text-secondary\)/);
});
