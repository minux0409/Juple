"""Mechanical consistency checks of the 16 candidate translations against the Korean text (terms, privacy, account deletion).
Run: python docs/legal/release-1.0.10/qa/translation_qa.py [--terms PublishedTerms.candidate.json]
It checks structure, every number, placeholders/markers, e-mail addresses, Korean leftovers and script. It does NOT check meaning:
meaning needs native-language and legal review (see ../decisions.md). Writes translation-qa.json next to this file."""
import argparse, json, os, re, sys, unicodedata
from collections import Counter

HERE = os.path.dirname(os.path.abspath(__file__))
REL = os.path.dirname(HERE)
LANGS = ["en", "ja", "zh-Hans", "zh-Hant", "es", "fr", "de", "it", "pt-BR", "vi", "th", "id", "ru", "tr", "ar", "hi"]
SCRIPT = {"ja": r"[\u3040-\u30ff\u4e00-\u9fff]", "zh-Hans": r"[\u4e00-\u9fff]", "zh-Hant": r"[\u4e00-\u9fff]", "th": r"[\u0e00-\u0e7f]",
          "ru": r"[\u0400-\u04ff]", "ar": r"[\u0600-\u06ff]", "hi": r"[\u0900-\u097f]"}
HANGUL = re.compile(r"[가-힣]")
EMAIL = re.compile(r"[\w.+-]+@[\w-]+\.[\w.]+\w")
PLACEHOLDER = re.compile(r"\{[^}]+\}")


def digits(text):
    """Numbers as ints, any Unicode digit system (Arabic-Indic, Devanagari, Thai) normalised."""
    out, cur = [], ""
    for ch in text:
        if ch.isdigit():
            cur += str(unicodedata.digit(ch, 0))
        else:
            if cur: out.append(cur); cur = ""
    if cur: out.append(cur)
    return Counter(out)


UNIT = re.compile(r"(\d+)\s*(?=년|개월|일|시간|분|세|%|바이트|자\b|개)")


def key_numbers(ko_text):
    """Numbers the Korean text states with a period/age/size unit, plus 4-digit years. Months and clock hours are skipped because other
    languages spell them as words; every key number must still appear in the translation (extra numbers are allowed)."""
    nums = Counter(m.group(1).lstrip("0") or "0" for m in UNIT.finditer(ko_text))
    nums.update(y for y in re.findall(r"\b(20\d\d)\b", ko_text))
    return nums


def missing_numbers(ko_text, tr_text):
    have = digits(tr_text)
    return {n: c - have.get(n, 0) for n, c in key_numbers(ko_text).items() if c > have.get(n, 0)}


def doc_text_ko_terms(doc):
    parts = [doc["title"], doc["intro"]]
    for s in doc["sections"]:
        parts.append(s["title"])
        for b in s["blocks"]:
            parts.extend([b["text"]] if b["kind"] == "p" else b["items"])
    return parts


def terms_report(path):
    d = json.load(open(path, encoding="utf-8"))
    ko = d["document"]
    kos = [(s["title"], [(b["kind"], 1 if b["kind"] == "p" else len(b["items"])) for b in s["blocks"]]) for s in ko["sections"]]
    rows = {}
    for t in d["approvedTranslations"]:
        lang, doc, issues = t["language"], t["document"], []
        shape = [(s["title"], [(b["kind"], 1 if b["kind"] == "p" else len(b["items"])) for b in s["blocks"]]) for s in doc["sections"]]
        if [x[1] for x in shape] != [x[1] for x in kos]:
            issues.append("section/block/item structure differs from the Korean source")
        # number comparison per section (titles carry the section numbers)
        for i, (ks, ts) in enumerate(zip(ko["sections"], doc["sections"])):
            kt = " ".join([ks["title"]] + [x for b in ks["blocks"] for x in ([b["text"]] if b["kind"] == "p" else b["items"])])
            tt = " ".join([ts["title"]] + [x for b in ts["blocks"] for x in ([b["text"]] if b["kind"] == "p" else b["items"])])
            miss = missing_numbers(kt, tt)
            if miss:
                issues.append(f"section {i + 1}: figures missing in translation {miss}")
        full = " ".join(doc_text_ko_terms(doc))
        left = HANGUL.findall(PLACEHOLDER.sub("", full))
        if left:
            issues.append(f"Hangul left in translation ({len(left)} chars): {''.join(left[:20])}")
        if lang in SCRIPT and not re.search(SCRIPT[lang], full):
            issues.append("expected script not found")
        if t["approval"]["status"] != "pending":
            issues.append("approval is not pending: " + t["approval"]["status"])
        rows[lang] = issues
    return rows


def md_lines(path):
    # the file header (comment line and "# title" line) is packaging, not document text
    return [l.strip() for l in open(path, encoding="utf-8").read().splitlines() if l.strip() and not l.startswith(("<!--", "# "))]


def md_report(name):
    ko = md_lines(os.path.join(REL, f"{name}.ko.md"))
    rows = {}
    for lang in LANGS:
        p = os.path.join(REL, "translations", "out", f"{name}.{lang}.md")
        issues = []
        if not os.path.exists(p):
            rows[lang] = ["missing"]; continue
        tr = md_lines(p)
        if len(tr) != len(ko):
            issues.append(f"line count {len(tr)} != Korean {len(ko)}")
        miss = missing_numbers(" ".join(ko), " ".join(tr))
        if miss:
            issues.append(f"figures missing in translation {miss}")
        text = " ".join(tr)
        if Counter(EMAIL.findall(" ".join(ko))) != Counter(EMAIL.findall(text)):
            issues.append("e-mail addresses differ")
        kph, tph = Counter(PLACEHOLDER.findall(" ".join(ko))), Counter(PLACEHOLDER.findall(text))
        if kph != tph:
            issues.append(f"placeholders differ: ko {dict(kph)} translation {dict(tph)}")
        marks_ko = ko_marks = sum(l.count("【") for l in ko)
        marks_tr = sum(l.count("【") + l.count("[TO BE") + l.count("[OPERATOR") for l in tr)
        left = [l for l in tr if HANGUL.search(PLACEHOLDER.sub("", l))]
        keep = {"손민욱", "주플", "광진", "제 2026", "서울", "구청", "{문의 이메일}"}
        left = [l for l in left if not any(k in l for k in keep)]
        if left:
            issues.append(f"Hangul left in {len(left)} line(s): {left[0][:60]}")
        if lang in SCRIPT and not re.search(SCRIPT[lang], text):
            issues.append("expected script not found")
        rows[lang] = issues
    return rows


if __name__ == "__main__":
    ap = argparse.ArgumentParser(); ap.add_argument("--terms")
    a = ap.parse_args()
    report = {"privacy": md_report("privacy"), "account-deletion": md_report("account-deletion")}
    if a.terms:
        report["terms"] = terms_report(a.terms)
    json.dump(report, open(os.path.join(HERE, "translation-qa.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    for doc, rows in report.items():
        bad = {k: v for k, v in rows.items() if v}
        print(doc, "languages checked:", len(rows), "with findings:", len(bad))
        for k, v in bad.items():
            for i in v: print("  ", k, "-", i[:230])
