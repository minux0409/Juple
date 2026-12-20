"""Exports the 16-language translation candidates as lookup maps for the Web reference translations. Publishes nothing.

  python docs/legal/release-1.0.10/translations/export_reference_map.py [--terms PublishedTerms.candidate.json]

Writes reference-map/<lang>.json = {"privacy": {korean: translated}, "account-deletion": {...}, "terms": {...}} where a
Korean string is a paragraph / list item of the Korean candidate and the value is the same paragraph of the translation
candidate (out/<doc>.<lang>.md is line-aligned with the Korean file). Review markers (【확인 필요】 and the translated
forms) are removed from both sides, and {문의 이메일} becomes the confirmed contact address, so a string matches once the
approved Korean text no longer has the markers. apps/web/scripts/generateReferenceTranslations.mjs uses these maps."""
import argparse
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
RELEASE = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import build as translation_build  # noqa: E402  (LANGS, MARKS only)

LANGS = translation_build.LANGS
MARKS = translation_build.MARKS
EMAIL = "jupleinfo@gmail.com"  # CONFIRMED_CONTACT_EMAIL in apps/web/lib/legalConfig.ts
KO_MARKS = ("【확인 필요】", "【운영자 승인 필요】")


def paragraphs(path):
    with open(path, encoding="utf-8") as handle:
        text = handle.read().replace("\r\n", "\n")
    parts = [part for part in text.split("\n\n") if part.strip()]
    return parts[1:]  # the first part is the "# title (draft)" line


def clean(text, marks):
    for mark in marks:
        text = text.replace(mark, "")
    return re.sub(r"\s+", " ", text.replace("{문의 이메일}", EMAIL)).strip()


def markdown_maps():
    result = {lang: {} for lang in LANGS}
    for slug in ("privacy", "account-deletion"):
        korean = paragraphs(os.path.join(RELEASE, f"{slug}.ko.md"))
        for lang in LANGS:
            translated = paragraphs(os.path.join(HERE, "out", f"{slug}.{lang}.md"))
            assert len(korean) == len(translated), (slug, lang, len(korean), len(translated))
            result[lang][slug] = {clean(k, KO_MARKS): clean(t, MARKS[lang]) for k, t in zip(korean, translated)}
    return result


def document_strings(document):
    out = [document["title"], document["intro"]]
    for section in document["sections"]:
        out.append(section["title"])
        for block in section["blocks"]:
            out += [block["text"]] if block["kind"] == "p" else list(block["items"])
    return out


def terms_maps(path):
    with open(path, encoding="utf-8") as handle:
        package = json.load(handle)
    korean = document_strings(package["document"])
    result = {}
    for entry in package["approvedTranslations"]:
        translated = document_strings(entry["document"])
        assert len(korean) == len(translated), entry["language"]
        result[entry["language"]] = {clean(k, ()): clean(t, ()) for k, t in zip(korean, translated)}
    return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--terms", help="PublishedTerms.candidate.json from terms_build.py (adds the terms maps)")
    args = parser.parse_args()
    maps = markdown_maps()
    if args.terms:
        for lang, table in terms_maps(args.terms).items():
            maps[lang]["terms"] = table
    out_dir = os.path.join(HERE, "reference-map")
    os.makedirs(out_dir, exist_ok=True)
    for lang, tables in maps.items():
        with open(os.path.join(out_dir, f"{lang}.json"), "w", encoding="utf-8", newline="\n") as handle:
            json.dump(tables, handle, ensure_ascii=False, indent=1)
            handle.write("\n")
    print("wrote", len(maps), "maps:", {slug: len(table) for slug, table in next(iter(maps.values())).items()})


if __name__ == "__main__":
    main()
