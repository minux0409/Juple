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

- [ ] `pod install` 후 앱과 Share extension 빌드 성공.
- [ ] 앱 설정·iOS 설정에 17개 언어가 표시된다.
- [ ] 앱 언어를 바꾸고 앱을 한 번 연 뒤 Share extension이 같은 언어를 쓴다.
- [ ] RTL: 앱 언어 Arabic + 비 Arabic 기기, 그 반대. Share extension의 List/Grid 포함(시스템 alert는 기기 방향을 따를 수 있다).
- [ ] 권한 안내 문구가 기기(또는 앱별) 언어로 표시된다.
- [ ] 실제 Push 수신과 탭 이동: foreground / background / 종료 / 로그아웃 상태.
- [ ] 업로드 후 ITMS-90683(위치 권한 문구) 경고 여부. 빈 `NSLocationWhenInUseUsageDescription`을 제거했고, `react-native-device-info`가 CoreLocation 상태 API를 참조한다.
- [ ] 다음 심사 제출 후 App Store 언어 목록 갱신.

## 8. 아직 검증하지 않은 것

- **실제 Push 전달**(Android, iOS 실기기). 자동 테스트만 통과했다.
- **Entra 로그인 화면의 언어가 실제로 바뀌는지.** `ui_locales` / `mkt`를 보내는 것만 테스트했다. tenant의 user flow에 언어 설정이 필요할 수 있으며 tenant는 건드리지 않았다. `vi` / `id` / `hi`는 보내지 않는다.
- 번역의 원어민 검수.
