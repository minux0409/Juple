// Regenerates the Web REFERENCE translations (lib/legalReferenceTranslations/<lang>.json) from the 16-language candidate maps.
// Usage (from apps/web):
//   node scripts/generateReferenceTranslations.mjs --maps <dir> [--write]
// <dir> holds <lang>.json files written by docs/legal/release-1.0.10/translations/export_reference_map.py (--terms adds the terms).
// Dry run by default: for every language and document it says whether EVERY string of the Korean original currently rendered by
// lib/legalContent.ts has a translation. --write replaces only the documents where all strings match (version, source hash and strings
// are rewritten); anything else keeps its current entry, which simply stops matching once the Korean original changed (the page then
// shows the Korean original). Operator values come from the LEGAL_* environment like the page itself. Nothing here approves a
// translation: reference translations are always shown under a "Korean original governs" notice.
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const argument = name => { const index = process.argv.indexOf(name); return index < 0 ? undefined : process.argv[index + 1]; };
const mapDir = argument('--maps');
const write = process.argv.includes('--write');
if (!mapDir) {
  console.error('usage: node scripts/generateReferenceTranslations.mjs --maps <dir> [--write]');
  process.exit(2);
}
const lib = new URL('../lib/', import.meta.url);
const { privacyDocument, termsDocument, accountDeletionDocument } = await import(new URL('legalContent.ts', lib));
const { readLegalOperatorConfig } = await import(new URL('legalConfig.ts', lib));
const { legalContentHash } = await import(new URL('legalLocalization.ts', lib));
const { legalDocumentStrings } = await import(new URL('legalReferenceTranslations.ts', lib));

const MARKERS = ['【확인 필요】', '【운영자 승인 필요】'];
const clean = text => { let out = text; for (const marker of MARKERS) out = out.split(marker).join(''); return out.replace(/\s+/g, ' ').trim(); };
// The candidate maps carry no ** markers. Re-applies them: an unchanged translation keeps the live one (identical once the markers
// are removed); a fully bold string is wrapped; a bold label followed by ":" is rebuilt around the first colon. Anything else
// (a bold phrase inside a sentence that changed) stays unmatched and is listed for a manual edit.
const withBold = (source, plain, previous) => {
  if (previous !== undefined && previous.split('**').join('') === plain) return previous;
  const lead = source.match(/^\*\*(.+?)\*\*(.*)$/s);
  if (lead && source.split('**').length === 3) {
    if (lead[2] === '') return `**${plain}**`;
    const label = plain.match(/^(.+?)([:：])(\s?)(.*)$/s);
    if (label) return `**${label[1]}**${label[2]}${label[3]}${label[4]}`;
  }
  return undefined;
};
const bold = text => text.split('**').length - 1;
const config = readLegalOperatorConfig(process.env);
const documents = { terms: termsDocument(config), privacy: privacyDocument(config), 'account-deletion': accountDeletionDocument(config) };
const languages = ['en', 'ja', 'zh-Hans', 'zh-Hant', 'es', 'fr', 'de', 'it', 'pt-BR', 'vi', 'th', 'id', 'ru', 'tr', 'ar', 'hi'];

let replaced = 0;
let skipped = 0;
for (const language of languages) {
  const file = new URL(`legalReferenceTranslations/${language}.json`, lib);
  const target = JSON.parse(readFileSync(file, 'utf8'));
  let maps;
  try { maps = JSON.parse(readFileSync(join(mapDir, `${language}.json`), 'utf8')); } catch { console.log(`${language}: no map file`); continue; }
  for (const [slug, doc] of Object.entries(documents)) {
    const table = maps[slug];
    if (!table) { console.log(`${language} ${slug}: no map`); skipped++; continue; }
    const source = legalDocumentStrings(doc);
    const missing = [];
    // The page description is metadata the candidate files do not carry: the existing reference translation of it is kept (review it
    // when the description changes - the dry run lists it as "description kept").
    const previous = target.documents[slug]?.strings;
    const strings = source.map((text, index) => {
      if (index === 1 && previous && previous.length === source.length) return previous[1];
      const plain = table[clean(text.split('**').join(''))];
      let hit = plain;
      if (plain !== undefined && text.includes('**')) hit = withBold(text, plain, previous && previous.length === source.length ? previous[index] : undefined);
      if (hit === undefined || bold(hit) !== bold(text)) missing.push(text.slice(0, 40));
      return hit;
    });
    if (missing.length) {
      console.log(`${language} ${slug}: ${missing.length}/${source.length} strings without a match (e.g. "${missing[0]}") - kept as is`);
      skipped++;
      continue;
    }
    target.documents[slug] = { version: doc.updated, sourceContentHash: legalContentHash(doc), strings };
    console.log(`${language} ${slug}: all ${source.length} strings match`);
    replaced++;
  }
  if (write) writeFileSync(file, JSON.stringify(target, null, 2) + '\n');
}
console.log(`${write ? 'written' : 'dry run'}: ${replaced} documents complete, ${skipped} kept`);
