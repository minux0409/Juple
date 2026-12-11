# 문의 답변 알림 · 운영팀 알림 즉시 전달 · 다국어 개선 - 배포 준비 기록

작성 2026-12-11. **PROD에는 아직 아무것도 적용하지 않았다**(DB 마이그레이션, API/Web/Worker/Job 배포, 인프라 설정, 앱 버전, 스토어). 설계 설명은 [architecture.md](architecture.md)의 "Support answer notification and platform languages".

## 1. 범위

- 문의사항의 **첫 답변**을 작성자에게 알림함 + Push(Android/iOS)로 알리고, 누르면 해당 문의 상세(앱·Web)를 연다. Push에는 id와 고정 문구만 담는다.
- 운영팀 알림(경고, 조치 안내, 신고 처리 결과)을 outbox를 거쳐 worker가 바로 보낸다. 기존 push-dispatch Job은 복구용으로 남는다.
- 17개 언어: Android per-app language, iOS 앱/Share extension 리소스와 RTL, Entra 로그인 화면 언어 요청.

## 2. 마이그레이션

`20261210144619_AddAdminNotificationTypes` 하나다(작업 중 만들었던 이전 마이그레이션은 남아 있지 않다).

- 변경: `IX_Notifications_Inbox` / `IX_Notifications_Unread` 필터에 22 추가, `CK_Notifications_Type_Valid`에 22 추가, `CK_NotificationEvents_Type_Valid`에 20·21·22 추가. 열 추가나 데이터 변환은 없다.
- SQL: [migrations/AddAdminNotificationTypes.sql](migrations/AddAdminNotificationTypes.sql) (idempotent, 단일 transaction). `20261121082950_AddOfficialMembershipTrials` **다음부터**의 스크립트이므로, 적용 전에 PROD `__EFMigrationsHistory`의 마지막 항목이 이것인지 확인한다(확인하지 않았다).
- 재생성(`backend/`에서):
  `dotnet ef migrations script 20261121082950_AddOfficialMembershipTrials AddAdminNotificationTypes --idempotent --project src/Juple.Infrastructure --startup-project src/Juple.Api -o <path>`
- 로컬 DB에만 적용해 확인했다. 기존 API의 타입 목록(1..21) 조회도 새 필터 인덱스를 사용할 수 있고, 변경 전 코드의 통합 테스트가 새 schema에서 새 실패 없이 돌았다(4장).

## 3. 배포 절차

순서가 중요하다. **API는 worker와 push-dispatch Job이 새 이미지가 된 뒤에 배포한다.** 이전 worker는 새 타입 이벤트를 처리하지 못한다.

1. 현재 image digest를 모두 기록한다: `ca-juple-api-prod`, `ca-juple-web-prod`, `ca-juple-notify-worker-prod`, `caj-juple-push-dispatch-prod`.
2. `notifications.Notifications` / `notifications.NotificationEvents`의 행 수를 확인한다(확인하지 않았다). 인덱스 재생성과 제약 추가가 한 transaction에서 테이블을 잠그므로 한산한 시간에 적용한다.
3. 마이그레이션 SQL을 적용하고 `__EFMigrationsHistory`에 항목이 생겼는지 확인한다.
4. `ca-juple-notify-worker-prod`를 갱신하고, 새 revision만 active이며 이전 replica가 0인지 확인한다.
5. `caj-juple-push-dispatch-prod`를 갱신하고, 이전 image로 실행 중인 execution이 없는지 확인한다.
6. `ca-juple-api-prod`를 배포한다.
7. `ca-juple-web-prod`를 배포한다. Admin은 코드 변경이 없다. 모바일 빌드는 별도로 진행한다.

## 4. 롤백 절차

- 마이그레이션 실패: 단일 transaction이라 자동으로 되돌아간다.
- 배포 후 문제: **schema는 그대로 두고 코드만** 이전 digest로 되돌린다.
- **마이그레이션 `Down`은 PROD에서 실행하지 않는다.** 타입 20·21·22 이벤트와 타입 22 알림 행을 삭제한다.
- worker를 되돌려야 하면 API를 먼저 되돌리고, 처리 대기 중인 새 타입 이벤트가 0인지 확인한 뒤 되돌린다.

  ```sql
  SELECT [Type], COUNT(*) FROM [notifications].[NotificationEvents]
  WHERE [Type] IN (20, 21, 22) AND [Status] = 0 GROUP BY [Type];
  ```

- 이전 worker가 타입 22 이벤트를 `FailedPermanent`(Status=2)로 닫았다면, 새 worker를 복구한 뒤 다시 대기 상태로 돌린다.

  ```sql
  UPDATE [notifications].[NotificationEvents]
  SET [Status] = 0, [CompletedAtUtc] = NULL, [NextAttemptAtUtc] = NULL, [LastErrorCode] = NULL
  WHERE [Type] = 22 AND [Status] = 2;
  ```

- 이전 push-dispatch Job은 아직 보내지 않은 타입 22 알림을 **보내지 않고 처리 완료로 표시**한다(알림함에는 남는다).
- 타입 20·21을 이전 worker가 받으면 즉시 전달만 잃고, 알림 행은 복구 Job이 보낸다.

## 5. 테스트 비교 (2026-12-11, 로컬)

"기준"은 변경 전 `d2bf0af5` 코드다. Backend 통합 테스트의 기준 실행은 **새 schema**의 로컬 DB를 사용했다.

| 대상 | 변경 후 | 기준 | 남은 실패 |
| --- | --- | --- | --- |
| Backend build | 오류 0 | - | - |
| EF pending model changes | 없음 | - | - |
| Backend unit | 2713 / 2713 | - | 없음 |
| Backend integration | 1129 / 1173 | 1125 / 1170 | 43건: 전용 DB(`localhost,14333` `JupleRetTests`)가 필요해 실행되지 않음. 1건: `SafetyIntegrationTests.Terms_AnOlderAcceptedVersion_IsNotEnough_AndAnInventedVersionIsNeverRecorded` (`InvalidTermsVersionException`) |
| Mobile `tsc` | 통과 | - | - |
| Mobile jest | 3718 / 3721 | 같은 3건 실패 | `KeyboardSafeView` padding, `errorMapperCoverage` shared guard, `CategoryPickerModal` responsive grid |
| Web test | 1035 / 1038 | 1033 / 1036 | `publicLaunch.test.ts` landing page 3건 (기준도 동일) |

- 변경 후에만 실패하는 테스트는 없다.
- 기준에서만 실패한 것이 1건 있다: `AdminV2IntegrationTests.TheLastPointOfEachChart_IsExactlyItsDashboardNumber`. 날짜 경계 영향으로 추정하며 확인하지 않았다.
- Web은 `tsc`, `lint`(오류 0, 경고 2), build 통과. Admin build 통과.
- Android `assembleDebug`는 통과했다. 첫 시도는 `:app:packageDebug`에서 원인 기록 없이 실패했고 재실행에서 통과했다(원인 미확인).
- 기존 실패 테스트는 이번 범위에서 고치지 않았다.

## 6. 알려진 제한: 구버전 앱

Android·iOS 1.0.7 이하는 지원 문의로 가는 알림 target이나 딥링크가 없다(딥링크는 `/c/`, `/open-app`뿐). 그래서 문의 답변 알림을 누르면 "더 이상 볼 수 없어요"가 표시된다. 알림함의 제목·본문은 보이고, 답변은 고객센터 문의내역에서 확인할 수 있다.

**현행 유지로 결정했다.** 알림 타입 위장, 임의 딥링크, 강제 업데이트 같은 우회는 하지 않는다. 이 결론은 코드 확인에 근거하며, 구버전 앱을 실제로 실행해 확인하지는 않았다.

## 7. Mac / 실기기에서 확인할 iOS 항목

Swift는 Windows에서 **한 번도 컴파일하지 않았다**. 리소스 구성(17개 언어, key·format 일치, build phase 포함)만 정적으로 확인했다.

Mac(Xcode 27.1, 시뮬레이터)에서 확인한 결과는 9장에 있다.

- [x] `pod install` 후 앱과 Share extension 빌드 성공(Debug, Release 시뮬레이터, Device Release).
- [x] 앱 설정·iOS 설정에 17개 언어가 표시된다(iOS 설정 > Juple > 언어 목록 포함).
- [x] 앱 언어를 바꾸고 앱을 한 번 연 뒤 Share extension이 같은 언어를 쓴다.
- [x] RTL: 앱 언어 Arabic + 비 Arabic 기기, 그 반대. Share extension의 List/Grid 포함(시스템 alert는 기기 방향을 따를 수 있다).
- [ ] 권한 안내 문구가 기기(또는 앱별) 언어로 표시된다. 빌드된 번들의 17개 `InfoPlist.strings`만 확인했고 실제 권한 창은 띄우지 않았다.
- [ ] 실제 Push 수신과 탭 이동: foreground / background / 종료 / 로그아웃 상태.
- [ ] 업로드 후 ITMS-90683(위치 권한 문구) 경고 여부. 빈 `NSLocationWhenInUseUsageDescription`을 제거했고, `react-native-device-info`가 CoreLocation 상태 API를 참조한다.
- [ ] 다음 심사 제출 후 App Store 언어 목록 갱신.

## 8. 아직 검증하지 않은 것

- **실제 Push 전달**(Android, iOS 실기기). 자동 테스트만 통과했다.
- **Entra 로그인 화면의 언어가 실제로 바뀌는지.** `ui_locales` / `mkt`를 보내는 것만 테스트했다. tenant의 user flow에 언어 설정이 필요할 수 있으며 tenant는 건드리지 않았다. `vi` / `id` / `hi`는 보내지 않는다.
- 번역의 원어민 검수.

## 9. RTL/LTR 방향 수정과 앱 언어 우선순위 (2026-12-11, Mac)

### 확정한 앱 언어 우선순위

1. Juple에서 직접 고른 언어가 우선한다. iOS 설정 > Juple > 언어에서 다른 언어를 골라도 다음 실행에서 Juple의 선택으로 되돌아간다.
2. Juple에서 "시스템 설정 사용"을 고르면 iOS가 이 앱에 주는 언어를 따른다. iOS 설정 > Juple > 언어에서 고른 언어가 있으면 그것, 없으면 기기 언어 목록이다.
3. 지원하지 않는 언어만 있으면 영어다(기존 fallback 유지).

### Issue A / B 원인

- **A. 아랍어 -> 영어 실시간 전환 후 뒤로가기 화살표가 RTL로 남음.** `BackArrowIcon`(그리고 `SwipeableItemRow`)이 `I18nManager.isRTL`을 읽었다. 이 값은 실행 단위로 고정되고 기기 언어도 반영한다.
- **B. 아랍어 기기 + 영어 앱에서 화살표 반전, 일부 텍스트 오른쪽 정렬.** 17개 언어 번들에 `ar`이 들어가면서 iOS가 앱의 네이티브 언어를 아랍어로 정했다. 그 결과 세 가지가 앱 언어와 어긋났다.
  - `allowRTL(true)`가 항상 켜져 있어 네이티브 RTL 플래그가 켜졌다. React Native는 이때 화면 전체의 물리 `left`/`right` 스타일을 start/end로 바꾼다.
  - `textAlign`이 없는 텍스트("natural")는 Yoga 방향이 아니라 앱의 iOS 언어를 따른다(`RCTAttributedTextUtils`, `[NSParagraphStyle defaultWritingDirectionForLanguage:nil]`).
  - 같은 이유로 한국어 기기 + 아랍어 앱은 재시작 후에도 텍스트가 왼쪽에 남아 있었다.

### 수정

- `BackArrowIcon`, `SwipeableItemRow`: 기존 `useLayoutDirection()`(앱 언어)을 쓴다. iOS와 Android 모두 즉시 반영된다.
- `syncRtlLayoutDirection`: `allowRTL`과 `forceRTL`을 모두 언어 방향으로 맞춘다. 기기 언어가 네이티브 RTL 플래그를 켜지 못한다(다음 실행부터).
- iOS 네이티브(`JupleIncomingShareModule.setAppLanguage`, 기존 App Group 미러와 같은 호출): Juple에서 고른 언어를 앱의 iOS 언어(`AppleLanguages`, iOS 설정 > Juple > 언어와 같은 값)로 쓴다. 번들에 있는 localization만 받는다. "시스템 설정 사용"이면 Juple이 쓴 값(마커 `juple.appLanguagesOverride`)일 때만 지운다. iOS 설정에서 고른 값은 지우지 않는다.
- 언어 저장과 실행 시 적용은 네이티브 호출이 끝난 뒤에 "시스템" 언어를 다시 계산한다. 그 전에는 아랍어 기기에서 영어 -> 시스템 전환이 영어로 계산됐다.
- 화면별 방향 코드, 전체 `Text` 수정, 강제 재시작은 추가하지 않았다.

### 실시간 전환의 범위 (허용한 제한)

- 즉시 바뀐다: 레이아웃 방향, 뒤로가기 화살표, 스와이프 방향, 내비게이션, 명시적 정렬이 있는 텍스트.
- 다음 실행부터 바뀐다(iOS에서 RTL <-> LTR를 넘나들 때만): 명시적 정렬이 없는 텍스트, 네이티브 RTL 플래그와 그에 따른 left/right 변환, 시스템 권한 창 언어.
- 업데이트 후 첫 실행은 이전 상태로 한 번 시작하고 두 번째 실행부터 맞는다.

### 시뮬레이터 검증 (iPhone 18 Pro Max, iOS 27.0, PROD Release 빌드)

시뮬레이터의 시스템 언어를 실제로 바꾸고 재부팅해서 확인했다(실행 인자로 흉내 내지 않았다). 끝난 뒤 원래 값(`ko-KR`, `en-KR` / `ko_KR`)으로 되돌렸다.

| 기기 언어 | 앱 언어 | 결과 |
| --- | --- | --- |
| 아랍어 | 영어 | LTR, 왼쪽 정렬, 화살표 왼쪽(B 해결). Collections List/큰 그리드, Share extension List/Grid도 LTR |
| 아랍어 | 아랍어 | RTL, 오른쪽 정렬 |
| 아랍어 | 시스템 | 아랍어. 영어 -> 시스템 실시간 전환도 즉시 아랍어 |
| 영어 | 아랍어 | RTL, 오른쪽 정렬. Share extension 아랍어 RTL |
| 영어 | 영어 | 정상 |
| 한국어 | 아랍어 | 재시작 후 RTL·오른쪽 정렬(이전에는 왼쪽) |

- 실시간 전환: 영어 -> 아랍어, 아랍어 -> 영어·한국어·태국어에서 레이아웃과 화살표가 즉시 바뀌었다(A 해결). 정렬이 없는 텍스트는 다음 실행에 맞춰졌다.
- 아랍어·영어 대표 화면: 알림 목록, 고객센터, 문의 작성(입력 필드, 문의 유형 팝업), 내 문의, 문의 상세, 공유 컬렉션 상세, 참여자 Bottom Sheet.
- iOS 설정 > Juple > 언어: Juple의 선택이 그대로 표시된다. Juple이 영어일 때 설정에서 독일어를 고르면 다음 실행에서 영어로 돌아간다. Juple이 "시스템"일 때 설정에서 독일어를 고르면 Juple이 독일어로 열린다.
- iPhone Duo(iOS 27.1): 앱이 로그아웃 상태여서 로그인 화면의 접힘/펼침(LTR)만 확인했다. iPhone 앱은 세로 고정이라 Pro Max에는 좌우 safe area가 없다.

### 빌드와 테스트

- `tsc`, 변경 파일 lint 통과.
- Jest 전체 3726 통과 / 3 실패. 실패 3건은 5장의 기존 실패와 같다(`KeyboardSafeView`, `errorMapperCoverage`, `CategoryPickerModal`). 신규 회귀 테스트: `BackArrowIcon.test.tsx`, `languagePreference.test.ts`(네이티브 플래그·저장 순서), `SwipeableItemRow.test.tsx`(앱 언어 기준 RTL).
- iOS Debug, Release(시뮬레이터), Device Release(서명 없음) 빌드 성공. 앱과 Share extension 모두 `.lproj` 17개, `CFBundleLocalizations` 17개.
- 생성 코드를 다시 만들기 위해 `pod install`만 실행했다(`Podfile.lock` 변경 없음).

### iOS 언어 저장 방식과 심사 위험

- 앱별 언어는 iOS 13부터 공식 기능이다(iOS 설정 > 앱 > 언어). 앱이 그 값을 정하는 공개 API는 없다. Apple이 권하는 방법은 `UIApplication.openSettingsURLString`으로 사용자를 설정에 보내는 것이다.
- Juple은 그 값이 저장되는 `UserDefaults`의 `AppleLanguages` 키를 직접 쓴다. 비공개 API 심볼이나 프레임워크가 아니라 문자열 키라서 자동 비공개 API 검사 대상은 아니다. 다만 문서화된 계약이 아니므로 이후 iOS에서 동작이 바뀔 수 있다.
- 심사 위험은 낮게 보지만 0은 아니다. 동작이 바뀌어도 화면은 언어 변경 전과 같은 상태가 될 뿐 데이터에는 영향이 없다. 문제가 되면 이 한 함수(`JupleApplyAppLocalization`)를 빼면 된다(Issue B의 텍스트 정렬만 다시 생긴다).

### Android

- 이 Mac에는 JDK와 Android SDK가 없어 Android debug/Release 빌드와 실행을 하지 못했다.
- 변경된 공통 JS(화살표, 스와이프, `allowRTL`/`forceRTL`)는 Jest로만 확인했다. Android의 네이티브 RTL 플래그도 "강제 또는 허용 + 기기 RTL"이라 같은 수정이 적용된다.
- 남은 확인(Windows PC / 기기): `assembleDebug`, `bundlePlayInternal` 또는 release 빌드, 영어 <-> 아랍어 전환에서 뒤로가기·스와이프 방향.

### 발견했지만 이번에 고치지 않은 것

- **물리 left/right inset의 RTL 변환.** 네이티브 RTL 플래그가 켜진 실행(아랍어 앱)에서 React Native는 `paddingLeft`/`paddingRight`를 start/end로 바꾼다. 그래서 iPhone Duo의 오른쪽 상태 영역 inset(`paddingRight: insets.right`)이 RTL에서 왼쪽에 적용될 수 있다. 코드로 확인했고 화면 검증은 못 했다(Duo 로그아웃 상태). 이번 수정 전 아랍어 앱(`forceRTL(true)`)에서도 같았다. `I18nManager.swapLeftAndRightInRTL(false)`가 후보지만 앱 전체 물리 스타일의 의미를 바꾸므로 Duo·Android 검증과 함께 별도로 진행한다.
- **아랍어에서 참여자 시트의 Juple ID 위치.** LTR로 고정된 ID가 이름 아래가 아니라 행의 반대쪽(왼쪽) 끝에 붙는다. 기존 동작이며 외관 문제다.

### 남은 검증

- 실기기 Push 수신과 탭 이동(문의 답변, 운영팀 알림): foreground / background / 종료 / 로그아웃 상태. PROD Backend 배포 후 진행한다.
- Entra 로그인 화면이 요청한 언어로 표시되는지(8장).
- 실기기 iOS RTL, iPhone Duo 로그인 상태의 RTL safe area, Android 전체(위).
- 업로드 후 ITMS-90683 경고와 App Store 언어 목록(7장).

## 10. PROD 적용 결과와 문의내역 자동 갱신 (2026-12-11, Windows)

### PROD 적용

- `AddAdminNotificationTypes` 적용 완료(2026-12-11 08:57 UTC, 83번째). 다시 실행하지 않는다. 기존 행 수는 유지됐다.
- 배포 순서: notify-worker, push-dispatch Job, API, Web. Admin과 나머지 Job은 바꾸지 않았다.
- `ea954d62` 이미지 - API·notify-worker·push-dispatch `sha256:9d9fee52...af61`, Web `sha256:29a9f3e5...37a7`.
- 롤백 대상(직전) - API `sha256:3dbcb06c...f31`, Web `sha256:de820794...2109`, notify-worker·push-dispatch `sha256:235f1299...7b37`.
- 문의 답변 E2E: 알림·Outbox 이벤트 문의당 1건, 답변 재저장 시 추가 없음, 작성자에게만 생성. 휴대폰 Push 수신과 Web 알림 표시를 확인했다.
- Entra 로그인 화면이 앱 언어(일본어, 영어 기기)로 표시되는 것을 확인했다.

### 문의내역 자동 갱신 (`4fc067ac`)

- 모바일: 목록이 다시 보일 때(상세·다른 화면·다른 탭에서 복귀), 보는 중 답변 Push를 받을 때, 15초 이상 지나 앱에 복귀할 때 조용히 다시 읽는다.
- Web: 창에 돌아올 때와 읽지 않은 알림 수가 늘 때 다시 읽는다(셸이 이미 하던 60초 알림 수 확인을 그대로 쓴다. 새 폴링은 없다).
- 한 번에 한 요청만 보낸다. 추가로 불러온 항목은 유지하고, 실패하면 목록을 그대로 둔다.
- Web 배포: 리비전 `ca-juple-web-prod--inquiry-4fc067ac`, `sha256:a98a2851...7cd6`(ACR run de2h). 롤백 대상은 `ca-juple-web-prod--support-ea954d62`.

### 검증

- Android Release·Debug 빌드 성공. 에뮬레이터(PROD, Release): 상세에서 복귀 / 백그라운드 복귀 / 목록을 보는 중 Push 세 경우 갱신, 네트워크 차단 시 목록 유지, 영어<->아랍어 전환의 뒤로가기·스와이프·컬렉션 보기 정상.
- Web PROD(Chrome): 창 복귀 1회 요청, 알림 수 증가로 갱신, 알림 클릭 -> 문의 상세, 상세에서 목록 복귀 시 최신.
- 브라우저에서 API를 대신한 stub으로만 확인: 추가로 불러온 25건 유지, 갱신 실패 시 목록 유지, focus+visibilitychange 중복 호출 없음, 빈 목록 갱신.
- `XACT_ABORT`: 로컬 SQL의 임시 DB에서 중간 실패 시 전체 롤백, 정상 실행·재실행 확인. PROD에서는 실행하지 않았다. 스크립트를 `sqlcmd`로 직접 실행할 때는 `-I`(QUOTED_IDENTIFIER)가 필요하다.

### 남은 한계와 미검증

- Web: 두 번의 알림 수 확인 사이에 다른 기기에서 알림 하나를 읽고 답변이 도착하면 수가 같아 바로 갱신되지 않는다. 창 복귀나 화면 이동 때 반영된다.
- 문의가 50건(서버 페이지 상한)을 넘으면 그 뒤의 항목은 조용한 갱신 대상이 아니다(당겨서 새로고침).
- 열려 있는 문의 상세 화면 자체는 답변이 와도 모바일에서 바뀌지 않는다(알림을 눌러 들어오면 다시 읽는다).
- 문의내역 자동 갱신의 iOS 빌드·실행, Android 실기기, iOS Push는 확인하지 않았다.
- 운영팀 경고·조치·신고 결과 알림의 PROD 즉시 발송은 발생한 건이 없어 확인하지 않았다.
- 테스트 문의 #11-#15와 그 알림은 검증 기록으로 PROD에 남아 있다.
