"""Korean Privacy Policy and account-deletion guide for 1.0.10 (draft): the revision draft matched to the implementation.
Run:  python docs/legal/release-1.0.10/docs_ko_build.py  ->  privacy.ko.md, account-deletion.ko.md. Publishes nothing."""
import os

HERE = os.path.dirname(os.path.abspath(__file__))
DRAFT = os.path.join(HERE, "..", "revision-draft-2026-12-17", "revised")
OK = "【운영자 승인 필요】"


def load(name):
    with open(os.path.join(DRAFT, name), encoding="utf-8") as handle:
        return [line for line in handle.read().split("\n")[1:] if line]


def replace(lines, start, new):
    hits = [i for i, line in enumerate(lines) if isinstance(line, str) and line.startswith(start)]
    assert len(hits) == 1, (start, len(hits))
    lines[hits[0]] = new


def change(lines, start, old, new):
    hits = [i for i, line in enumerate(lines) if isinstance(line, str) and line.startswith(start)]
    assert len(hits) == 1 and old in lines[hits[0]], (start, old)
    lines[hits[0]] = lines[hits[0]].replace(old, new)


def save(name, title, lines):
    flat = []
    for line in lines:
        flat += line if isinstance(line, list) else [line]
    with open(os.path.join(HERE, name), "w", encoding="utf-8", newline="\n") as out:
        out.write(f"# {title} (1.0.10 초안, 미게시)\n\n" + "\n\n".join(flat) + "\n")


p = load("privacy.ko.md")
change(p, "구독 결제(Google Play 및 Apple App Store):", "상품, 상태, 만료일 등을 처리합니다.", "상품, 상태, 만료일, 스토어 주문·거래 번호 등을 처리합니다.")
change(p, "구독 구매 기록: 암호화된 구매 값은", "상태·날짜 등 최소 정보는", "주문·거래 번호, 상태·날짜 등 최소 정보는")
change(p, "앱에서 직접 계정을 삭제할 수 있습니다", "등이 삭제됩니다.", "등이 삭제됩니다. 법령에 따라 보존해야 하는 기록은 아래와 같이 따로 남습니다.")
replace(p, "신고 기록: 신고 처리가 끝난 뒤에도", [
    "법령에 따라 보존하는 기록: 회원이 탈퇴해도 다음 기록은 다른 회원 정보와 분리하여 아래 기간 동안 보존하고, 보존 목적 외에는 사용하지 않습니다. 전자상거래 등에서의 소비자보호에 관한 법률에 따라 계약 또는 청약철회 등에 관한 기록 5년, 대금결제 및 재화 등의 공급에 관한 기록 5년, 소비자의 불만 또는 분쟁처리에 관한 기록 3년, 표시·광고에 관한 기록 6개월입니다. 【확인 필요】(적용 범위)",
    "분리 보존하는 항목: Juple ID, 동의한 약관 버전과 시각, 구매 기록 식별 번호와 스토어 주문·거래 번호, 불만·분쟁 문의의 내용·답변·일시, 분쟁 보류 중인 신고의 내용. 기기 정보와 이메일 주소는 옮기지 않습니다.",
    "일반 고객 문의: 답변 후 1년 " + OK,
    "분류 전 문의: 탈퇴할 때 불만·분쟁 여부를 아직 확인하지 않은 문의는 내용·답변·일시만 분리해 보관합니다. 확인하기 전에는 자동으로 삭제하지 않으며, 확인 후 일반 문의는 바로 삭제하고 불만·분쟁은 3년 보존합니다. " + OK,
    "신고 및 이용 제한 기록: 처리 후 3년 " + OK,
    "콘텐츠 이관 기록과 계정 삭제 요청 처리 기록: 처리 후 3년 " + OK,
    "운영자의 작업 및 개인정보 조회 기록: 2년 " + OK,
    "분쟁이 진행 중이거나 법령상 보존 의무가 있는 기록은 그 사유가 끝날 때까지 삭제하지 않습니다."])
replace(p, "운영자 조치 기록, 콘텐츠 이관 기록", [])
replace(p, "이메일로 받은 문의: 보관 기간", "이메일로 받은 문의: 처리 후 1년, 불만·분쟁은 3년 " + OK)
replace(p, "신고 기록: 신고한 사람과 신고 대상자의 식별 값은", [
    "신고 기록: 신고한 사람과 신고 대상자의 식별 값은 계정 삭제 시 제거되어 계정과 연결되지 않은 상태로 남을 수 있음",
    "법령에 따라 분리 보존하는 계약·결제 및 불만·분쟁 기록",
    "운영자의 작업 및 개인정보 조회 기록(내부 식별 번호)"])
replace(p, "운영·고객 지원 기록:", "운영·고객 지원 기록: 운영자의 조치 기록과 개인정보 조회 기록(운영자, 작업 종류, 대상의 내부 식별 번호, 일시), 경고·조치 안내(대상 링크의 제목·미리보기 주소, 컬렉션 이름 포함), 계정 콘텐츠 이관과 계정 삭제 요청의 처리 기록을 저장합니다. 검색어, 비밀번호, 인증 정보는 기록하지 않습니다.")
# 2026-12-20: the Owner's read-only view of a member's saved links (Admin, commit 7824f63b) needs to be disclosed.
change(p, "운영·고객 지원 기록:", "기록하지 않습니다.", "기록하지 않습니다. 회원 지원, 신고 처리 등에 필요한 경우 Owner 권한의 운영자는 해당 회원이 저장한 링크의 제목, 주소, 메모, 저장 시각, 포함된 컬렉션을 읽기 전용으로 조회할 수 있습니다. 주소는 가려서 표시하고 원본 주소는 별도로 확인하며, 조회한 사실은 접근 기록에 남습니다. 컬렉션 잠금은 다른 이용자에 대한 보호이며 이 운영자 조회에는 적용되지 않습니다. 운영자는 링크를 열거나 수정·삭제하지 않습니다.")
change(p, "운영자의 회원 지원과 계정 관리", "콘텐츠 이관·삭제", "콘텐츠 이관·삭제, 회원 지원과 신고 처리를 위한 저장 링크 조회(접근 기록을 남김)")
save("privacy.ko.md", "개인정보처리방침", p)

d = load("account-deletion.ko.md")
replace(d, "고객센터 문의 내역과 답변", "고객센터 문의 내역과 답변(소비자 불만·분쟁으로 확인한 문의는 아래 \"삭제 후 남는 정보\"와 같이 따로 보존)")
change(d, "구독 구매 기록(프로필과 분리):", "(구매 식별 해시, 상태, 날짜, 암호화된 구매 값)", "(구매 식별 해시, 스토어 주문·거래 번호, 상태, 날짜, 암호화된 구매 값)")
replace(d, "운영자 조치·처리 기록(내부 식별 번호): 보관 기간", [
    "운영자 조치·개인정보 조회 기록(내부 식별 번호): 2년 " + OK,
    "법령에 따라 보존하는 기록: 구매한 회원의 계약·결제 기록은 5년, 소비자 불만·분쟁 기록은 3년 동안 다른 정보와 분리하여 보존합니다. Juple ID로 식별하며 이메일 주소와 기기 정보는 남기지 않습니다. 【확인 필요】(적용 범위)",
    "분류 전 문의: 불만·분쟁 여부를 아직 확인하지 않은 문의는 확인할 때까지 따로 보관합니다. 확인하기 전에는 자동으로 삭제하지 않으며, 일반 문의로 확인하면 바로 삭제합니다. " + OK])
save("account-deletion.ko.md", "계정 삭제 안내", d)
print("ok")
