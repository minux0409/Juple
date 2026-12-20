# 1.0.10 PROD 반영 직전 준비 (2026-12-20)

실행하지 않은 것: PROD DB 마이그레이션, PROD 배포, 약관 게시·동의 버전 변경, 고객 Entra 종료, 자동 삭제 활성화, 앱 빌드, 스토어 변경. 아래는 읽기 전용 확인과 절차서입니다. 근거 수치는 `prod-state-2026-12-20.md`.

## 1. 배포 순서 (실행 시 이 순서)
1. PITR 시점·`retention.*` 없음 상태 기록, 마이그레이션 스크립트(`dotnet ef migrations script --idempotent`) 검토.
2. `AddLegalRetention` 적용(추가 전용: nullable 컬럼 2, 테이블 2, 인덱스 3).
3. **juple-api 이미지를 쓰는 모든 컨테이너를 HEAD로**: API, notify worker, billing worker, push-dispatch / billing-reconcile / blob-cleanup / retention / azure-cost-sync Job. `Retention__OperationalPurgeEnabled`는 설정하지 않음.
4. Admin 이미지 교체.
5. 위 3·4가 **모두 끝난 것을 확인한 뒤** `AddAdminAuditLogAppendOnly` 적용(UPDATE/DELETE 차단 트리거; 구 이미지가 감사 로그를 수정하면 실패하므로 마지막).
5-1. `ScopeCollectionNameUniquenessToActive` 적용(2026-12-20 추가): 컬렉션 이름 유일 인덱스 `UX_Collections_UserId_NameNormalized`를 삭제되지 않은 컬렉션만 대상으로(`WHERE [DeletedAtUtc] IS NULL`) 다시 만듭니다. 체인상 `AddAdminAuditLogAppendOnly` 바로 다음이라 5단계 직후에 적용합니다. 제약을 완화하는 변경이라 기존 데이터는 변하지 않고, 이전 API 이미지와도 공존합니다(이전 이미지는 이름 충돌 시 복원만 500으로 실패할 수 있음). 이 마이그레이션이 적용되기 전에는 삭제한 컬렉션 이름을 다시 쓸 수 없는 증상이 PROD에 그대로 남습니다.
6. Web(컬렉션 더보기 메뉴 수정이 포함되므로 이번엔 배포 필요).
7. 약관 게시: 별도 승인, 공지일 + 30일 이후 시행.
8. 앱 1.0.10 제출(약관 시행과 분리).
9. 자동 삭제 활성화(삭제 대상 검증 후 별도 승인).

호환: 스키마가 추가 전용이고 새 엔드포인트는 Admin 전용이라 구 앱 계약은 변하지 않습니다. 현재 최소 지원 빌드 Android 50 / iOS 18은 모두 버전별 약관 동의를 지원합니다.

## 2. 복구 계획 (법적 보존 기록을 잃지 않는 원칙)
- 2단계 이후에는 법적 기록 로직 없는 API/Job 이미지로 되돌리지 않습니다(fix-forward). 이전 이미지: API `8d4a3bd2…`, Admin `d44c5255…`, retention Job `21a6d397…`.
- PROD에서 `Down` 금지. DB 복구가 필요하면 먼저 `retention.*`와 `admin.AdminAuditLogs`를 내보냅니다.
- PITR 보존은 **7일**(LTR 없음)이라 적용 직전 시점을 기록해 두고, 복원은 새 DB로 하며(약 60분) 법적 기록 테이블을 복원본에서 되가져옵니다. 보존 기간을 늘리는 것은 비용·설정 변경이므로 이번에 하지 않았습니다(결정 필요: LTR 활성화).
- `AddAdminAuditLogAppendOnly` 이후 감사 로그를 지워야 하는 운영(보존 정리)은 트리거 때문에 막힙니다. 이 정리는 별도 절차(트리거 일시 해제)로만 하며 이번 범위에 포함하지 않았습니다.
- 이전 삭제에서 분리된 결제 2건은 법적 기록 테이블에 없습니다. 마이그레이션 후에도 그대로 두고, 백필 여부는 별도 결정입니다.

## 3. 고객 Entra 종료 준비 (읽기 전용, 실행하지 않음)
현황(2026-12-20, DB 집계): 사용자 16명, **Entra만 연결된 계정 5명**(최근 30일 1명, 7일 0명), 나머지는 Google/Apple도 연결. API에는 `Authentication__EntraExternalId__*`가 남아 있고 로그인 모드는 Google/Apple Enabled. 관리자는 DB(`AdminIdentities`)의 별도 경로.
- 영향: Entra만 있는 5명은 종료 후 로그인할 수 없습니다(계정 이전·병합 기능 없음, 데이터는 삭제되지 않음). 이 중 활동 중 1명은 종료 전에 개별 안내가 필요합니다.
- 전제 확인: iOS 1.0.9(18)는 공개 확인. **Android 1.0.9(50)의 Play 배포는 미확인**(Play 콘솔 접근 없음). 정책값은 이미 50/50이므로 Play에서 받아지는지 먼저 확인해야 합니다.
- 절차(별도 승인 후): ① 영향 계정 안내(앱 공지·개별) → ② 안내 후 유예 기간 → ③ API의 `Authentication__EntraExternalId__*` 고객 설정 제거(관리자 Entra 설정은 유지, 영향 확인: Admin 로그인·권한·Admin API) → ④ 배포 후 Google/Apple 로그인과 Admin 로그인 확인 → ⑤ 문제 시 설정 복원이 롤백. 계정·데이터 일괄 삭제 없음. 약관 2조는 "종료 전 안내"이므로 공지가 선행.
- 이 작업은 실행하지 않았습니다.

## 4. 스토어·빌드 준비
- 소스 버전: Android versionCode 51 / versionName 1.0.10, iOS 1.0.10 (19) (커밋 `841225ec`).
- 기존 산출물: `C:\app\JupleBackups\android-builds\1.0.10-51\`(AAB·APK·mapping·symbols, 2026-12-17 12:22 빌드, 커밋 12:10 시점). **이후 `763c9273`에서 동의 요약 17개 언어 문구가 바뀌었으므로 이 AAB 51에는 새 요약(운영자 저장 링크 조회 문장 등)이 없습니다 → 출시용으로는 재빌드 필요**(versionCode를 올릴지는 Play 업로드 이력 확인 후 결정; Play에 51 업로드 이력은 미확인). iOS 19도 같은 이유로 새 빌드가 필요합니다.
- 1.0.10 앱은 현행 약관으로 동작합니다(약관 본문은 서버에서 내려오고, 요약 문구만 앱에 포함).
- 스토어 이미지·문구(변경 없음): `C:\app\JupleMarketing\06-store-images\<언어>\`(Android), iOS는 `07-ios-handoff`, 17개 언어 스토어 문구는 `03-promo-data` / `04-i18n`.

### MacBook 작업 목록 (iOS)
1. 최신 master pull, `pod install`.
2. Xcode에서 1.0.10 (빌드 번호는 App Store Connect 이력 확인 후 19 이상), 서명 Team `3N2K257SW3`.
3. Archive → 업로드(TestFlight), 실기기에서 동의 화면 17개 언어 + 아랍어 RTL, 한국어 원문으로 동의, Share Extension 언어, 구독/체험 안내 확인.
4. Universal Links는 도메인 설정 전이라 이번 범위 제외.
5. App Store Connect 문구·스크린샷 입력, 심사 제출(별도 승인).

## 5. 자동 검증 결과와 수동 확인 목록
자동(이번 실행): 모바일 동의 문서·재동의·멤버십 문구 언어 테스트 4개 스위트 40건 통과, 웹 전체 1061건 통과. 이전 단계에서 17개 언어 동의 요약 동등성·`generateConsentDocuments --check`·`generateMobileStrings --check` 통과.
**직접 화면으로 확인하지 못한 것(미확인)**: 17개 언어 실제 렌더링, 아랍어 RTL, 320px 긴 문자열, 선택 언어 약관 열람 후 동의, 한국어 원문 대체 동의, 기존 동의 사용자 vs 신규, 시행일 이후 재동의 — 기기/에뮬레이터 수동 확인 필요(에뮬레이터로 가능한 것은 Android, iOS는 Mac).

## 6. 실제 PROD 반영 결과 (2026-12-20, 커밋 `c48cd4ce`)
- 직전 상태: 마이그레이션 89, PITR 보존 7일(가장 이른 복원 시점 2026-12-13T04:37Z), 기록 시각 2026-12-20T04:37Z.
- 적용(04:38~04:44Z): `AddLegalRetention` → API·워커 2·Job 5 → Admin → `AddAdminAuditLogAppendOnly` → `ScopeCollectionNameUniquenessToActive` → Web. 마이그레이션 총 92. 모두 EF 생성 SQL(추가·완화 전용)을 트랜잭션으로 적용했고 Down은 쓰지 않았습니다.
- 이미지: API/워커/Job `juple-api@sha256:cd66259de81cf6ae70d70543dda29e8f871c7ff5b0bc19608eaaf72f89976a7f`, Web `juple-web@sha256:6b6db1d02ac30995b964e4394bfbdecf2004fbeb52ee6e043df5cf48e14f8cc4`, Admin `juple-admin@sha256:0e831ef01687a003d6817f3249f43dfe38e67ad95c377e0cb03575b438bb40b6` (리비전 접미사 `cn-c48cd4ce`).
- 이전(롤백 참고, 단 법적 보존 로직이 없는 API/Job 이미지로는 되돌리지 않음): API `8d4a3bd2…`, Web `14490509…`, Admin `d44c5255…`, notify `9d9fee52…`, billing `c70a236a…`, blob-cleanup `1df939ca…`, retention `21a6d397…`.
- 확인: `UX_Collections_UserId_NameNormalized` = unique, `WHERE ([DeletedAtUtc] IS NULL)`; 활성 중복 0; 결제 4건(분리 2건) 유지; 사용자 16, 감사 로그 161 유지; 약관 2026-11-27, 자동 파기 변수 없음, 앱 정책 Android 50/50·iOS 18/18 유지.
