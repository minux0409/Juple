"""Regenerates docs/legal/release-1.0.10/final-candidates/ko/*.md from their sources. Writes nothing else; publishes nothing.

  python docs/legal/release-1.0.10/qa/generate_final_candidates.py

Sources: the revised terms (revision-draft-2026-12-17/revised/terms.ko.md), privacy.ko.md and account-deletion.ko.md of this
folder, and the app's Korean consent summary (apps/mobile/src/i18n/locales/ko.json agreement.privacy.*)."""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
REL = os.path.abspath(os.path.join(HERE, ".."))
ROOT = os.path.abspath(os.path.join(REL, "..", "..", ".."))
OUT = os.path.join(REL, "final-candidates", "ko")
NOTE = "<!-- 최종 승인 후보(한국어). 생성 사본이므로 직접 수정하지 마세요. 원본: {src}. 미게시·미승인. 중괄호 값과 【…】 표시는 확정 전 값입니다. -->\n"


def read(path):
    with open(path, encoding="utf-8") as handle:
        return handle.read().replace("\r\n", "\n")


def write(name, text):
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, name), "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def main():
    copies = {
        "terms.ko.md": ("docs/legal/revision-draft-2026-12-17/revised/terms.ko.md", os.path.join(ROOT, "docs/legal/revision-draft-2026-12-17/revised/terms.ko.md")),
        "privacy.ko.md": ("privacy.ko.md", os.path.join(REL, "privacy.ko.md")),
        "account-deletion.ko.md": ("account-deletion.ko.md", os.path.join(REL, "account-deletion.ko.md")),
    }
    for name, (label, path) in copies.items():
        write(name, NOTE.format(src=label) + read(path))
    locale = json.loads(read(os.path.join(ROOT, "apps/mobile/src/i18n/locales/ko.json")))["agreement"]["privacy"]
    body = "# 개인정보 수집·이용 동의 (앱 동의 화면 요약)\n\n"
    for title, text in (("itemsTitle", "itemsBody"), ("purposeTitle", "purposeBody"), ("retentionTitle", "retentionBody"), ("refusalTitle", "refusalBody")):
        body += locale[title] + "\n\n" + locale[text] + "\n\n"
    head = "<!-- 최종 승인 후보(한국어) 동의 요약. 앱 현행 문구(apps/mobile/src/i18n/locales/ko.json agreement.privacy.*)에서 생성한 사본이므로 직접 수정하지 마세요. 미게시·미승인. -->\n"
    write("consent.ko.md", head + body.rstrip() + "\n")
    print("regenerated", ", ".join(list(copies) + ["consent.ko.md"]))


if __name__ == "__main__":
    main()
