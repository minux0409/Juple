"""Builds approvedTranslations.candidate.json (approval: pending) for the 2026-11-27 Terms from the web reference translations.
Run from the repository root:  python docs/legal/translations-2026-11-27/build.py"""
import copy, hashlib, json, os

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
SOURCE = json.load(open(os.path.join(ROOT, "backend/src/Juple.Application/Safety/PublishedTerms.json"), encoding="utf-8"))
LANGUAGES = [l for l in SOURCE["supportedLanguages"] if l != SOURCE["language"]]

# AI review fixes: (old, new). Each must match exactly once.
FIXES = {
    "es": [("no se garantiza ningún reembolso.", "no todos los reembolsos están garantizados.")],
    "fr": [("tout remboursement n’est donc pas garanti.", "les remboursements ne sont donc pas tous garantis.")],
    "tr": [("bu sayfada okunmaya devam edebilir.", "bu sayfada okunabilmeye devam eder.")],
}


def parts(document):
    out = [document["title"], document["intro"]]
    for section in document["sections"]:
        out.append(section["title"])
        for block in section["blocks"]:
            out += [block["text"]] if block["kind"] == "p" else list(block["items"])
    return out


def content_hash(document):
    return hashlib.sha256("\n".join(parts(document)).encode("utf-8")).hexdigest()


def translate(strings, language):
    values = iter(strings)
    document = copy.deepcopy(SOURCE["document"])
    for key in ("title", "description", "intro"):
        document[key] = next(values)
    for section in document["sections"]:
        section["title"] = next(values)
        for block in section["blocks"]:
            if block["kind"] == "p":
                block["text"] = next(values)
            else:
                block["items"] = [next(values) for _ in block["items"]]
    assert next(values, None) is None, language
    return document


assert content_hash(SOURCE["document"]) == SOURCE["contentHash"]
entries = []
for language in LANGUAGES:
    reference = json.load(open(os.path.join(ROOT, f"apps/web/lib/legalReferenceTranslations/{language}.json"), encoding="utf-8"))["documents"]["terms"]
    assert reference["sourceContentHash"] == SOURCE["contentHash"] and reference["version"] == SOURCE["version"], language
    strings = list(reference["strings"])
    for old, new in FIXES.get(language, []):
        hits = [i for i, s in enumerate(strings) if old in s]
        assert len(hits) == 1, (language, old)
        strings[hits[0]] = strings[hits[0]].replace(old, new)
    document = translate(strings, language)
    entries.append({"language": language, "version": SOURCE["version"], "sourceContentHash": SOURCE["contentHash"],
                    "contentHash": content_hash(document), "document": document,
                    "approval": {"status": "pending", "legalReview": "", "languageReview": ""}})

with open(os.path.join(HERE, "approvedTranslations.candidate.json"), "w", encoding="utf-8", newline="\n") as out:
    json.dump(entries, out, ensure_ascii=False, indent=1)
    out.write("\n")
for entry in entries:
    print(entry["language"], entry["contentHash"][:12])
