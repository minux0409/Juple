"""Korean revision DRAFT of Juple's legal texts. Nothing here is published or read by the runtime.
source/*.json = the text live in PROD on 2026-12-17 (public pages, and the app's consent strings).
The published contact address is written as {문의 이메일}; it does not change in this draft.
Run:  python docs/legal/revision-draft-2026-12-17/build.py   ->  current/*.md, revised/*.md, comparison.md
Markers: 【확인 필요】 = a fact or decision that code and settings cannot settle. {게시일} {시행일} = not decided."""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
TBD = "【확인 필요】"

# (document, anchor = unique substring of one current line, new lines, clause, reason, evidence)
C = []


def change(doc, anchor, new, clause, reason, evidence):
    C.append((doc, anchor, new, clause, reason, evidence))


# ---------------------------------------------------------------- Terms
T = "terms"
change(T, "최종 수정일 2026년 11월 27일", ["최종 수정일 {게시일}"], "머리말", "개정일", "-")
change(T, "공유 링크용 웹 페이지의 이용 조건을", ["이 약관은 Juple 앱과 웹(로그인해 이용하는 웹 서비스와 공유 링크 페이지)의 이용 조건을 설명합니다. 서비스를 이용하면 이 약관에 따르는 것으로 봅니다."],
       "머리말", "웹은 공유 페이지만이 아니라 로그인 서비스 전체를 제공", "apps/web/app/(app)")
change(T, "Juple은 링크를 빠르게 저장하고", ["Juple은 링크를 빠르게 저장하고, 오늘 저장한 링크와 전체 기록으로 다시 보고, 컬렉션으로 정리하고, 다른 사람과 공유·협업할 수 있는 서비스입니다."],
       "1. 서비스", "구매 기록·반복 구매 화면이 앱·웹에 없음(제품 결정 확인 필요)", "apps/mobile/src/screens, apps/web에 구매 기록 화면·호출 없음")
change(T, "계정은 이메일 주소와 비밀번호로 만들며", [
    "계정은 Google 또는 Apple 계정으로 로그인해 만듭니다.",
    "이전 버전의 앱에서는 Microsoft Entra External ID를 통한 기존 로그인 방식(이메일 주소와 비밀번호 등)을 아직 이용할 수 있으며, 이 방식은 종료 전에 안내합니다.",
    "로그인에 사용하는 계정(Google·Apple 계정, 기존 방식의 이메일 계정과 비밀번호)의 보안은 이용자가 관리합니다. 로그인 방식이 다르면 이메일 주소가 같아도 서로 다른 Juple 계정입니다."],
       "2. 계정", "로그인 방식 변경. 기존 방식은 아직 종료 전", "Authentication__Juple__Mode=Enabled, Authentication__EntraExternalId__*, 이메일로 계정을 합치지 않음(docs/juple-sign-in.md)")
change(T, "소유자는 참여자를 제거하거나 공유를 중지할 수 있습니다", [
    "소유자는 참여자를 제거하거나 공유를 중지할 수 있습니다. 소유자가 계정을 삭제하면 그 컬렉션은 삭제되고 참여자는 더 이상 접근할 수 없습니다.",
    "참여자가 컬렉션에 추가해 확정된 링크는 그 참여자가 나가거나 제거되어도 남습니다. 참여자가 그 링크를 직접 삭제하거나 계정을 삭제하면 컬렉션에서도 사라집니다."],
       "4. 공유와 협업", "나간 뒤에도 링크가 남는 동작이 약관에 없음", "docs/architecture.md 'Collection confirmed-content lifetime', AccountDeletionStore")
change(T, "컬렉션 소유자는 초대, 참여 승인", [
    "컬렉션 소유자는 초대, 참여 승인, 공용 컬렉션 설정, 비밀번호, 참여자 권한(읽기 전용 / 승인 후 추가 / 링크 추가)을 정합니다.",
    "컬렉션에는 만들 때부터 비공개 링크가 있습니다. 비공개 링크를 받은 사람은 참여를 요청할 수 있고 소유자가 승인해야 참여합니다. 공용 컬렉션을 켜면 링크를 아는 누구나 컬렉션 이름과 링크의 제목·주소·자동 미리보기를 볼 수 있습니다."],
       "4. 공유와 협업", "비공개 링크·참가 요청 동작 반영", "docs/architecture.md R40-D, R43 (CollectionStore.CreateAsync)")
change(T, "차단하면 서로 친구 요청", [
    "다른 이용자를 차단할 수 있고, 설정의 \"차단한 사용자\"에서 해제할 수 있습니다. 차단하면 서로가 추가한 링크가 함께 쓰는 컬렉션에서 보이지 않고, 친구 요청·초대·참여 요청과 승인 등 상호작용이 제한되며, 차단한 사람의 댓글과 반응은 나에게 보이지 않습니다.",
    "상대가 소유한 컬렉션에 참여 중일 때 상대를 차단하면 그 컬렉션에서 나가게 되며, 차단을 해제해도 다시 참여되지는 않습니다. 내 컬렉션의 참여자를 차단해도 참여자에서 제거되지는 않습니다.",
    "차단은 링크나 댓글을 삭제하지 않습니다. 로그인하지 않고 보는 공개 링크에는 차단이 적용되지 않습니다."],
       "5-1. 신고와 차단", "현행 문구가 실제 동작과 다름(상대 컬렉션에서는 내가 나가게 됨)", "docs/architecture.md 'Blocking inside shared Collections', SafetyStore.AddBlockAsync, BlockedLinkFilter")
change(T, "신고 결과를 개별적으로 안내하지 않을 수 있습니다", ["접수된 신고는 Juple 담당자가 검토하며, 신고하신 분의 정보는 신고 대상에게 알리지 않습니다. 처리가 끝나면 신고를 검토했다는 사실을 알려 드릴 수 있으며, 상대에게 취한 조치의 내용은 알리지 않습니다."],
       "5-1. 신고와 차단", "신고자에게 검토 결과 알림이 있음", "AdminReportStore ReportResultNotice (docs/architecture.md)")
change(T, "이를 위해 Juple은 로그인 계정 식별자와 이메일 주소로 만든", ["계정을 삭제한 뒤 다시 가입해도 무료 체험은 새로 시작되지 않으며, 처음 받은 체험 기간 중 남은 시간만 이용할 수 있습니다. 이를 위해 Juple은 로그인 계정 식별자(기존 이메일 로그인 방식은 이메일 주소 포함)로 만든, 원래 값으로 되돌릴 수 없는 값과 체험 기간을 체험 종료 후 24개월 동안 보관합니다(개인정보처리방침)."],
       "6. 유료 멤버십과 무료 체험", "Google·Apple 계정은 식별자만 사용(이메일 미사용)", "SocialSignInService HashSocial(provider, subject), DeleteAccountService HashEmail(Entra만)")
change(T, "해당 콘텐츠의 접근 제한 또는 삭제, 공유 중지", ["경고 안내, 해당 링크를 컬렉션에서 제거, 컬렉션 삭제"], "8. 이용 제한", "실제 관리자 조치 종류. '공유 중지' 조치는 폐지됨", "docs/architecture.md 'Admin report actions', docs/ugc-moderation.md")
change(T, "이용자의 일부 기능 제한", [], "8. 이용 제한", "아래 '계정 이용 제한'에 통합", "AccountRestrictionFilter")
change(T, "계정 이용 제한 또는 정지", ["계정 이용 제한: 로그인, 열람, 안내 확인, 데이터 내보내기·삭제, 계정 삭제, 문의, 신고·차단은 할 수 있고 그 밖의 변경은 제한됩니다."], "8. 이용 제한", "제한의 실제 범위", "AccountRestrictionFilter (403 accountRestricted)")
change(T, "이용자는 언제든 계정을 삭제할 수 있습니다.", ["Juple은 신고와 이용자의 확인을 바탕으로 사람이 검토합니다. 조치에 이의가 있으면 고객센터로 문의할 수 있습니다. 이용자는 언제든 계정을 삭제할 수 있습니다."],
       "8. 이용 제한", "이의 제기 경로 명시(절차·기간은 법률 검토)", "제한 계정도 문의 가능")
change(T, "이 약관은 2026년 11월 27일 오후 3시", ["이 약관은 {시행일}부터 시행합니다."], "부칙", "새 버전", "-")
change(T, "종전 약관(2026년 10월 25일 개정)", ["종전 약관(2026년 11월 27일·10월 25일 개정)과 동의 원문(2026년 10월 14일)은 이 페이지에서 계속 열람할 수 있습니다."], "부칙", "직전 버전 보관", "ArchivedPublishedTerms.json")

# ---------------------------------------------------------------- Privacy
P = "privacy"
change(P, "최종 수정일 2026년 11월 27일", ["최종 수정일 {게시일}"], "머리말", "개정일", "-")
change(P, "회원 가입과 로그인은 이메일 주소와 비밀번호로 하며", [
    "Google 또는 Apple 로 로그인: Juple은 제공자가 발급한 계정 식별값과, 제공자가 확인된 이메일 주소를 전달한 경우 그 이메일 주소, 가입 시각, 마지막 로그인 시각을 Juple 서버에 저장합니다. 이름과 프로필 사진은 제공자에게 요청하지 않으며, 비밀번호는 Google·Apple이 처리하고 Juple은 받지 않습니다. 이메일 주소는 계정 화면 표시와 운영자의 회원 지원·계정 관리에 사용합니다.",
    "Apple의 '이메일 가리기'를 선택하면 Apple이 만든 비공개 전달 주소를 저장합니다. Apple이 전달 중지를 알리면 그 상태를 기록합니다. Apple 계정 삭제 또는 Juple 연결 해제 알림을 받으면 Juple 계정과 데이터를 삭제합니다(알림 뒤에 다시 로그인한 연결 해제는 제외).",
    "기존 로그인 방식(이전 버전 앱, 종료 예정): Microsoft Entra External ID를 통해 로그인합니다. Juple 서버는 식별 값(테넌트·사용자 식별자), 로그인 이메일 주소, 로그인 제공자 종류를 저장합니다. 비밀번호는 Microsoft가 처리하며 Juple은 저장하지 않습니다.",
    "로그인 유지 정보: Juple이 발급한 로그인 세션과 토큰(접근 토큰 10분, 갱신 토큰 60일, 로그인 후 최대 365일)을 서버에서 관리합니다. 앱은 갱신 정보를 기기의 보안 저장소에, 웹은 스크립트가 읽을 수 없는 쿠키에 보관합니다. Apple 로그인의 경우 계정 삭제 때 연결을 해제하기 위해 Apple 갱신 토큰을 암호화해 저장합니다. Google의 토큰은 저장하지 않습니다."],
       "1. 계정과 로그인", "현행 문구가 사실과 다름(이메일 저장, 로그인 방식, 토큰)", "SocialIdentity.Email, ExternalIdentity.Email, ExternalProviderClient scope 'openid email'/'email', JupleAuthOptions(10분/60일/365일), ProviderToken(Apple만), AppleNotificationStore; PROD 조회 이메일 보유 7/7, 19/30")
change(P, "최근 연 링크 기록.", ["최근 연 링크 기록.", "기기와 브라우저에 저장하는 정보: 앱은 로그인 정보와 화면 설정을 기기에 저장합니다. 웹은 로그인 유지 쿠키, 언어 설정 쿠키(최대 1년), 공유 링크 잠금 확인 쿠키, 테마·화면 설정(브라우저 저장소)을 사용합니다. 광고·분석용 외부 도구는 사용하지 않습니다."],
       "1. 저장 콘텐츠", "쿠키·기기 저장 고지 없음", "JupleWebSession(HttpOnly), AppRoot writeLanguageCookie, app/c/[publicId]/actions.ts, react-native-keychain, package.json(분석 SDK 없음)")
change(P, "링크를 저장하면 제목과 대표 이미지를 확인하기 위해", ["링크 정보 확인: 링크를 저장하면 제목과 대표 이미지를 확인하기 위해 서버가 해당 주소의 공개 페이지에 접속할 수 있습니다. YouTube 링크는 YouTube의 공개 정보 서비스에 링크 주소를 보내 확인하고, Instagram 링크는 서버 또는 이용자의 기기에서 Instagram에 접속합니다. 미리보기 이미지는 원래 사이트에서 이용자의 기기로 직접 불러오므로 그 사이트가 접속 정보(IP 주소 등)를 받을 수 있습니다. 확인할 수 없는 정보는 추측하지 않습니다."],
       "1. 링크 정보 확인", "외부 접속·정보 전달 누락", "UrlMetadata(YouTubeOEmbedTitleResolver, Instagram*), instagramDeviceFallback.ts, previewImageUrl 직접 로드")
change(P, "공개 링크를 켜면 링크를 아는 누구나", ["공유와 협업: 컬렉션을 공유하면 참여자는 그 컬렉션과 안의 링크, 제목, 링크를 추가한 사람의 닉네임 또는 Juple ID, 프로필 사진을 볼 수 있습니다. 비공개 링크를 받은 사람은 참여를 요청할 수 있고 소유자는 요청한 사람의 닉네임 또는 Juple ID를 확인합니다. 공용 컬렉션을 켜면 링크를 아는 누구나 컬렉션 이름과 링크의 제목·주소·자동 미리보기를 볼 수 있으며, 메모·업로드한 사진·추가한 사람은 공개되지 않습니다. 공유 비밀번호를 설정할 수 있습니다."],
       "1. 공유와 협업", "비공개 링크·참가 요청 반영", "architecture.md R40-D/R43")
change(P, "로그인 식별 값과 로그인 이메일 주소를 정해진 방식으로", ["구독 결제(Google Play 및 Apple App Store): 결제는 구매한 스토어가 처리하며 Juple은 카드 정보를 받지 않습니다. 구독 확인과 복원을 위해 구매 토큰 또는 서명된 거래 정보(암호화하여 저장), 상품, 상태, 만료일 등을 처리합니다. 무료 이용 기간의 중복 적용을 막기 위해 로그인 계정 식별값(기존 로그인 방식은 로그인 이메일 주소 포함)을 Juple만 보관하는 비밀 키로 원래 값으로 되돌릴 수 없게 바꾼 값(HMAC)과 이용 기간의 시작·종료 시각, 기록 생성 시각을 저장합니다. 이 기록에는 이메일 주소 자체를 저장하지 않습니다. 운영자가 무료 멤버십을 지급하면 지급 내역을 저장합니다."],
       "1. 구독 결제", "Google·Apple 계정은 이메일을 쓰지 않음, 무료 멤버십 누락", "TrialIdentityHasher, MembershipGrant")
change(P, "이용한 날짜(UTC 기준)", ["서비스 이용 기록: 서비스 이용 통계와 개선을 위해 계정별로 이용한 날짜(UTC 및 한국 시간 기준), 이용 플랫폼(Android·iOS·웹), 앱 빌드 번호, 그날의 최초·마지막 이용 시각을 기록합니다. 이 이용 기록에는 IP 주소, 전체 User-Agent, 위치정보, 기기 고유 식별값을 저장하지 않습니다."],
       "1. 서비스 이용 기록", "KST 기준 기록도 있음", "UserDailyActivity, UserDailyActivityKst")
change(P, "로그에는 비밀번호나 결제 토큰을 남기지 않습니다.", [
    "운영 로그와 진단 정보: 서비스의 안정성, 보안, 장애 대응을 위해 요청 처리 결과, 오류, 내부 식별자 등이 담긴 로그를 처리합니다. 과도한 요청을 막기 위해 접속 IP 주소를 일시적으로 처리합니다. 로그에는 비밀번호나 결제 토큰을 남기지 않습니다. " + TBD + "(호스팅 플랫폼 접속 기록의 IP 보관 여부)",
    "운영·고객 지원 기록: 운영자의 조치 기록(내부 식별 번호와 조치 종류), 경고·조치 안내(대상 링크의 제목·미리보기 주소, 컬렉션 이름 포함), 계정 콘텐츠 이관과 계정 삭제 요청의 처리 기록을 저장합니다."],
       "1. 로그·운영 기록", "IP 처리와 운영 기록 누락", "RateLimitPolicies, JupleSignInThrottle, AdminAuditLog, ModerationNotices, AccountContentTransfers, MemberDeletionRequests")
change(P, "계정 확인과 부정 이용 방지 등 보안", ["계정 확인과 부정 이용 방지 등 보안", "운영자의 회원 지원과 계정 관리(로그인 이메일 확인 포함), 이용자 요청에 따른 콘텐츠 이관·삭제"], "2. 이용 목적", "관리 화면의 이메일 이용 목적 누락", "Admin 회원 목록, docs/account-content-transfer.md")
change(P, "Microsoft(Microsoft Entra External ID): 회원 가입", [
    "Google(Google 로그인): 본인 확인. Juple은 Google에서 계정 식별값과 확인된 이메일 주소를 받습니다.",
    "Apple(Apple로 로그인): 본인 확인과 계정 삭제 시 연결 해제. Juple은 Apple에서 계정 식별값, 이메일 주소(비공개 전달 주소 포함), 갱신 토큰을 받습니다.",
    "Microsoft(Microsoft Entra External ID, 기존 로그인 방식·종료 예정): 회원 가입·로그인과 본인 확인. 이메일 주소와 비밀번호, 로그인 식별자를 처리합니다. 계정 삭제를 요청하면 그 로그인 계정의 삭제도 함께 처리합니다.",
    "Google(YouTube): YouTube 링크의 제목·이미지 확인(링크 주소 전달)",
    "Google(Gmail): 이메일 문의 처리(문의자의 이메일 주소와 문의 내용)"],
       "3. 처리 위탁", "Google·Apple 로그인, YouTube, 이메일 문의 누락. 위탁/제3자 제공 구분은 법률 검토", "ExternalProviderClient, YouTubeOEmbedTitleResolver, 공개된 문의 메일이 Gmail")
change(P, "Microsoft(Azure): 서버, 데이터베이스", ["Microsoft(Azure): 서버, 데이터베이스, 파일 저장소, 운영 로그의 호스팅(대한민국 중부 리전). 데이터베이스 백업은 대한민국 내 다른 리전에 복제됩니다."],
       "3. 처리 위탁", "백업 복제 위치", "az: 모든 리소스 koreacentral, SQL backup redundancy Geo")
change(P, "개인정보를 판매하거나 광고 목적으로 제공하지 않습니다.", [
    "개인정보를 판매하거나 광고 목적으로 제공하지 않습니다.",
    "3-1. 개인정보의 국외 이전",
    "아래 사업자는 국외에서 정보를 처리할 수 있습니다. 이전 국가, 이전 근거, 각 사업자의 보유 기간과 거부 방법은 " + TBD + "입니다.",
    "Google LLC: Google 로그인(계정 식별값·이메일), Android 푸시(푸시 토큰·알림 내용), Google Play 결제(구매 정보), YouTube 링크 확인(링크 주소), 이메일 문의(이메일·내용). 서비스 이용 시 통신망으로 전송. " + TBD,
    "Apple Inc.: Apple 로그인(계정 식별값·이메일), iOS 푸시(기기 토큰·알림 내용), App Store 결제(거래 정보). 서비스 이용 시 통신망으로 전송. " + TBD,
    "Microsoft: 기존 로그인 방식(이메일·비밀번호·식별자). 테넌트 국가 설정은 대한민국이나 로그인 데이터의 실제 저장 위치는 " + TBD],
       "3-1. 국외 이전 (신설)", "현행 방침에 국외 이전 항목이 없음", "legalContent.ts REVIEWED_LEGAL_TEXT.overseasTransfers = null; Entra openid-configuration tenant_region_scope=AS")
change(P, "이용자가 계정을 유지하는 동안 위 정보를 보관하며", [
    "이용자가 계정을 유지하는 동안 위 정보를 보관하며, 링크·컬렉션·사진·댓글을 직접 삭제하면 해당 정보가 삭제됩니다. 일부 정보는 아래 기간 동안 보관한 뒤 자동으로 삭제됩니다. 정리 작업은 주기적으로 실행되므로 실제 삭제는 기간이 지난 뒤의 다음 실행에서 이루어집니다.",
    "데이터베이스 백업: 최대 7일(삭제한 정보도 이 기간에는 백업에 남을 수 있음)",
    "로그인 세션·토큰과 로그인 진행 정보: 만료 후 1일이 지나면 정리",
    "Apple 계정 알림 처리 기록: 90일",
    "Apple 연결 해제에 실패한 갱신 토큰: 30일 동안 재시도 후 토큰 삭제, 기록은 90일",
    "알림 발송 처리 기록: 처리 후 7일"],
       "4. 보관 기간", "코드에 있는 기간 누락, 백업 미고지", "RetentionCleanupService, NotificationPipelineOptions(7일), SQL PITR 7일, caj-juple-retention-prod 매일 03:17 UTC")
change(P, "신고 기록: 신고 처리가 끝난 뒤에도", [
    "신고 기록: 신고 처리가 끝난 뒤에도 서비스 안전과 정책 위반 대응에 필요한 범위에서 보관합니다. 보관 기간 " + TBD,
    "운영자 조치 기록, 콘텐츠 이관 기록, 수동 삭제 요청 처리 기록: 보관 기간 " + TBD,
    "이메일로 받은 문의: 보관 기간 " + TBD],
       "4. 보관 기간", "현재 자동 삭제가 없는 항목. 기간을 정해야 함", "RetentionStore에 해당 항목 없음")
change(P, "해당 계정에 연결된 서비스 이용 기록도 함께 삭제됩니다.", ["앱에서 직접 계정을 삭제할 수 있습니다(계정 삭제 안내 페이지 참고). 계정을 삭제하면 로그인 정보와 이메일 주소, 로그인 세션, 프로필, 링크, 컬렉션, 사진, 친구, 알림, 문의, 서비스 이용 기록 등이 삭제됩니다. 내 댓글에 다른 사람의 답글이 있으면 내용과 작성자 정보를 지운 빈 자리만 남습니다. 다음 정보는 계정과 분리된 상태로 위 보관 기간 동안 남을 수 있습니다."],
       "5. 계정 삭제", "삭제 범위를 실제와 맞춤(댓글 자리 표시, 로그인 정보)", "AccountDeletionStore")
change(P, "계정 삭제를 요청하면 Juple 서비스에 사용하던 Microsoft Entra", [
    "계정을 삭제해도 Google 계정과 Apple 계정 자체는 삭제되지 않습니다. Apple 로그인은 Apple에 Juple 연결 해제를 요청합니다.",
    "기존 로그인 방식을 사용한 계정은 Microsoft Entra External ID의 로그인 계정 삭제 절차도 함께 진행됩니다. 삭제가 끝나면 그 로그인 정보로는 다시 로그인할 수 없으며, 새로 가입할 수는 있습니다."],
       "5. 계정 삭제", "Google·Apple 계정의 처리 누락", "ProviderToken revocation, EntraAccountDeletion__Enabled=true")
change(P, "프로필 편집, 콘텐츠 삭제, 계정 삭제 등으로", ["프로필 편집, 콘텐츠 삭제, 데이터 내보내기, 계정 삭제 등으로 앱과 웹에서 직접 정보를 확인·수정·삭제할 수 있으며, 그 밖의 열람·정정·삭제·처리정지 요청은 아래 문의 방법으로 할 수 있습니다."],
       "6. 이용자의 권리", "데이터 내보내기 누락", "DataExport, AccountRestrictionFilter")
change(P, "전송 구간을 암호화하고", ["전송 구간을 암호화하고, 잠금·공유 비밀번호는 해시로, 구매 토큰과 Apple 갱신 토큰은 암호화하여 저장합니다. 서버는 모든 요청에서 데이터 소유권을 확인합니다."], "8. 보안", "Apple 토큰 암호화", "ProviderToken.SealedRefreshToken")

# ---------------------------------------------------------------- Consent (app + web screen)
K = "consent"
change(K, "• 로그인 식별 값(Microsoft Entra External ID가 부여합니다", [
    "• Google·Apple 계정 식별값과 로그인 이메일 주소(Apple 비공개 전달 주소 포함). 비밀번호는 받지 않습니다",
    "• 기존 로그인 방식 이용 시 Microsoft Entra External ID 식별 값, 로그인 이메일 주소, 제공자 종류"], "수집 항목", "현행 문구가 사실과 다름", "위 처리방침 1항과 같음")
change(K, "• 체험 중복 방지를 위한 로그인 식별 값·정규화한", ["• 체험 중복 방지를 위한 로그인 식별값(기존 로그인 방식은 이메일 주소 포함)의 키 기반 해시와 체험 기간(과거 체험과 정식 체험 구분)"], "수집 항목", "Google·Apple은 이메일 미사용", "TrialIdentityHasher")
change(K, "• 서비스 운영 로그", ["• 서비스 운영 로그와 이용 기록(이용 날짜·시각, 플랫폼, 앱 빌드 번호)"], "수집 항목", "이용 기록 누락", "UserDailyActivity")
change(K, "계정을 유지하는 동안 보관하며, 계정을 삭제하면", ["계정을 유지하는 동안 보관하며, 계정을 삭제하면 로그인 정보·프로필·링크·컬렉션 등이 삭제됩니다. 일부 기록(체험 중복 방지 해시 24개월, 구매 기록 최대 5년, 신고 기록, 운영 로그 30일, 백업 7일 등)은 개인정보처리방침의 기간 동안 남습니다."],
       "보유 기간", "삭제 뒤 남는 정보 누락(필수 고지 사항)", "data-retention.md, RetentionCleanupService")

# ---------------------------------------------------------------- Account deletion page
A = "account-deletion"
change(A, "최종 수정일 2026년 10월 14일", ["최종 수정일 {게시일}"], "머리말", "개정일", "-")
change(A, "가입과 로그인에 사용한 이메일 주소", ["로그인에 사용한 Google·Apple 계정의 이메일 주소(Apple 비공개 전달 주소 포함) 또는 기존 로그인 이메일 주소"], "이메일 삭제 요청", "로그인 방식 반영", "SocialIdentity.Email")
change(A, "가입에 사용한 이메일 주소", ["로그인에 사용한 이메일 주소"], "데이터 삭제 요청", "같음", "-")
change(A, "Juple 서비스에 사용하던 로그인 계정(Microsoft Entra", [
    "로그인 정보(계정 식별값, 이메일 주소)와 로그인 세션. Apple 로그인은 Apple에 연결 해제를 요청합니다. Google·Apple 계정 자체는 삭제되지 않습니다.",
    "기존 로그인 방식의 Microsoft Entra External ID 로그인 계정: 삭제 절차가 함께 진행됩니다."], "삭제되는 데이터", "Google·Apple 누락", "AccountDeletionStore, ProviderToken")
change(A, "같은 이메일 주소로 다시 가입해 무료 이용 기간을", ["무료 이용 기간 중복 방지 기록: 로그인 계정 식별값(기존 로그인 방식은 이메일 주소 포함)을 원래 값으로 되돌릴 수 없게 바꾼 값(해시)과 이용 기간만 남습니다. 이메일 주소 자체나 이름은 남지 않습니다. 이용 기간 종료 후 24개월까지 보관합니다."],
       "삭제 후 남는 정보", "'같은 이메일' 설명은 기존 방식에만 해당", "TrialIdentityHasher")
change(A, "운영 로그: 최대 30일 보관 후 삭제됩니다.", ["운영 로그: 최대 30일. 데이터베이스 백업: 최대 7일.", "신고 기록: 계정과의 연결을 지운 상태로 남을 수 있습니다.", "운영자 조치·처리 기록(내부 식별 번호): 보관 기간 " + TBD, "운영 로그에는 내부 식별자가 포함될 수 있으며 비밀번호나 결제 토큰은 포함되지 않습니다."],
       "삭제 후 남는 정보", "신고·운영 기록, 백업 누락", "AccountDeletionStore(신고 익명화), AdminAuditLog")

NAMES = {T: "이용약관", P: "개인정보처리방침", K: "개인정보 수집·이용 동의와 14세 확인", A: "계정 삭제 안내"}


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as out:
        out.write(text)


def markdown(doc, lines, note):
    return f"# {NAMES[doc]} ({note})\n\n" + "\n\n".join(lines) + "\n"


def cell(text):
    return text.replace("|", "\\|")


table = ["# 조항별 변경 전후 (초안, 법률 검수 전)", ""]
for doc in NAMES:
    with open(os.path.join(HERE, "source", doc + ".json"), encoding="utf-8") as source:
        current = json.load(source)
    revised = [[line] for line in current]
    table += [f"## {NAMES[doc]}", "", "| 조항 | 변경 전 | 변경 후 | 사유 | 근거 |", "|---|---|---|---|---|"]
    for d, anchor, new, clause, reason, evidence in C:
        if d != doc:
            continue
        hits = [i for i, line in enumerate(current) if line == anchor] or [i for i, line in enumerate(current) if anchor in line]
        assert len(hits) == 1, (doc, anchor, hits)
        i = hits[0]
        revised[i] = new
        table.append(f"| {clause} | {cell(current[i])} | {cell('<br>'.join(new) or '(삭제)')} | {cell(reason)} | {cell(evidence)} |")
    table.append("")
    write(os.path.join(HERE, "current", doc + ".ko.md"), markdown(doc, current, "현재, 2026-12-17 PROD"))
    write(os.path.join(HERE, "revised", doc + ".ko.md"), markdown(doc, [x for group in revised for x in group], "수정 초안, 미게시"))
write(os.path.join(HERE, "comparison.md"), "\n".join(table) + "\n")
print(len(C), "changes;", {d: sum(1 for c in C if c[0] == d) for d in NAMES})
