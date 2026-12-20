"""16-language CANDIDATES of the 1.0.10 Privacy Policy and account-deletion guide. Publishes nothing.

Unchanged Korean lines reuse the translation that is live on juple.co.kr today (matched by position on the
published page); new or changed lines come from changed-*.txt (AI translation, not reviewed).

Run:  python docs/legal/release-1.0.10/translations/build.py [--refetch]
      -> out/privacy.<lang>.md, out/account-deletion.<lang>.md, published-pages.json, status.json
"""
import glob
import hashlib
import json
import os
import re
import sys
import urllib.request
from html.parser import HTMLParser

HERE = os.path.dirname(os.path.abspath(__file__))
RELEASE = os.path.dirname(HERE)
LANGS = ["en", "ja", "zh-Hans", "zh-Hant", "es", "fr", "de", "it", "pt-BR", "vi", "th", "id", "ru", "tr", "ar", "hi"]
DOCS = {"privacy": "P", "account-deletion": "A"}
PAGES = os.path.join(HERE, "published-pages.json")
EMAIL = re.compile(r"[A-Za-z0-9._+-]+@[A-Za-z0-9-]+\.[A-Za-z.]+[A-Za-z]")
# 【확인 필요】, 【운영자 승인 필요】
MARKS = {
    "en": ("[TO BE CONFIRMED]", "[OPERATOR APPROVAL REQUIRED]"), "ja": ("【要確認】", "【運営者の承認が必要】"),
    "zh-Hans": ("【需确认】", "【需运营者批准】"), "zh-Hant": ("【需確認】", "【需營運者核准】"),
    "es": ("[POR CONFIRMAR]", "[REQUIERE APROBACIÓN DEL OPERADOR]"), "fr": ("[À CONFIRMER]", "[APPROBATION DE L’EXPLOITANT REQUISE]"),
    "de": ("[ZU PRÜFEN]", "[FREIGABE DURCH DEN BETREIBER ERFORDERLICH]"), "it": ("[DA VERIFICARE]", "[APPROVAZIONE DEL GESTORE RICHIESTA]"),
    "pt-BR": ("[A CONFIRMAR]", "[REQUER APROVAÇÃO DO OPERADOR]"), "vi": ("[CẦN XÁC NHẬN]", "[CẦN NGƯỜI VẬN HÀNH PHÊ DUYỆT]"),
    "th": ("[ต้องยืนยัน]", "[ต้องให้ผู้ดำเนินการอนุมัติ]"), "id": ("[PERLU DIKONFIRMASI]", "[PERLU PERSETUJUAN OPERATOR]"),
    "ru": ("[ТРЕБУЕТ ПРОВЕРКИ]", "[ТРЕБУЕТСЯ ОДОБРЕНИЕ ОПЕРАТОРА]"), "tr": ("[DOĞRULANMALI]", "[İŞLETMECİ ONAYI GEREKLİ]"),
    "ar": ("【يلزم التأكيد】", "【يلزم اعتماد المشغّل】"), "hi": ("[पुष्टि आवश्यक]", "[संचालक की स्वीकृति आवश्यक]"),
}


class Article(HTMLParser):
    def __init__(self):
        super().__init__()
        self.inside, self.tag, self.text, self.lines = False, None, "", []

    def handle_starttag(self, tag, attrs):
        if tag == "article":
            self.inside = True
        if self.inside and tag in ("h1", "h2", "h3", "p", "li", "dt", "dd"):
            self.tag, self.text = tag, ""

    def handle_endtag(self, tag):
        if tag == "article":
            self.inside = False
        if self.inside and tag == self.tag:
            self.lines.append([tag, EMAIL.sub("{문의 이메일}", re.sub(r"\s+", " ", self.text).strip())])
            self.tag = None

    def handle_data(self, data):
        if self.tag:
            self.text += data


def fetch():
    pages = {}
    for doc in DOCS:
        for lang in ["ko"] + LANGS:
            with urllib.request.urlopen(f"https://juple.co.kr/{doc}?language={lang}", timeout=30) as response:
                parser = Article()
                parser.feed(response.read().decode())
            pages[f"{doc}|{lang}"] = parser.lines
    with open(PAGES, "w", encoding="utf-8", newline="\n") as out:
        json.dump(pages, out, ensure_ascii=False, indent=0)
    return pages


def changed():
    table, lang = {}, None
    for path in sorted(glob.glob(os.path.join(HERE, "changed-*.txt"))):
        with open(path, encoding="utf-8") as handle:
            for line in handle.read().split("\n"):
                if line.startswith("## "):
                    lang = line[3:]
                    table[lang] = {}
                elif line:
                    key, text = line.split(" ", 1)
                    assert key not in table[lang], (lang, key)
                    table[lang][key] = text
    return table


def main():
    if "--refetch" in sys.argv or not os.path.exists(PAGES):
        pages = fetch()
    else:
        with open(PAGES, encoding="utf-8") as handle:
            pages = json.load(handle)
    new = changed()
    assert sorted(new) == sorted(LANGS), sorted(new)
    os.makedirs(os.path.join(HERE, "out"), exist_ok=True)
    status = {"status": "pending", "translator": "AI (Claude)", "legalReview": None, "languageReview": None,
              "publishedPagesSha256": {}, "documents": {}}
    for doc, prefix in DOCS.items():
        with open(os.path.join(RELEASE, f"{doc}.ko.md"), encoding="utf-8") as handle:
            source = handle.read()
        lines = [line for line in source.split("\n")[1:] if line]
        korean = pages[f"{doc}|ko"]
        position = {}
        for index, (_, text) in enumerate(korean):
            position.setdefault(text, index)
        fresh = [line for line in lines if line not in position]
        keys = [f"{prefix}{number}" for number in range(1, len(fresh) + 1)]
        status["documents"][doc] = {
            "sourceContentHash": hashlib.sha256(source.encode("utf-8")).hexdigest(),
            "lines": len(lines), "reusedFromPublished": len(lines) - len(fresh), "newTranslations": len(fresh)}
        for lang in LANGS:
            translated = pages[f"{doc}|{lang}"]
            assert [t for t, _ in translated] == [t for t, _ in korean], (doc, lang, "published page not aligned")
            assert sorted(k for k in new[lang] if k.startswith(prefix)) == sorted(keys), (doc, lang, len(keys))
            tbc, approval = MARKS[lang]
            body = []
            for line in lines:
                if line in position:
                    body.append(translated[position[line]][1])
                    continue
                text = new[lang][f"{prefix}{fresh.index(line) + 1}"]
                for korean_mark, token, local in (("【확인 필요】", "{TBC}", tbc), ("【운영자 승인 필요】", "{APPROVAL}", approval)):
                    assert line.count(korean_mark) == text.count(token), (doc, lang, token, line[:30])
                    text = text.replace(token, local)
                body.append(text.replace("{DATE}", "{게시일}"))
            title = translated[0][1]
            out = f"<!-- pending candidate: AI translation, not legal or language review -->\n# {title}\n\n" + "\n\n".join(body) + "\n"
            assert not EMAIL.search(out), (doc, lang, "email")
            with open(os.path.join(HERE, "out", f"{doc}.{lang}.md"), "w", encoding="utf-8", newline="\n") as handle:
                handle.write(out)
    with open(PAGES, "rb") as handle:
        status["publishedPagesSha256"] = hashlib.sha256(handle.read()).hexdigest()
    with open(os.path.join(HERE, "status.json"), "w", encoding="utf-8", newline="\n") as out:
        json.dump(status, out, ensure_ascii=False, indent=2)
    print(json.dumps(status["documents"], ensure_ascii=False))


if __name__ == "__main__":
    main()
