# PROD 읽기 전용 확인 (2026-12-20)

`az containerapp ... show/list`(읽기), 공개 API `GET /api/v1/app-update/{platform}`, 공개 App Store 조회만 사용했습니다. 방화벽·설정·데이터는 바꾸지 않았습니다. DB는 **이 PC의 기존 방화벽 허용 규칙(변경 없음)** 으로 읽기 전용(집계 쿼리, ApplicationIntent=ReadOnly) 접속만 했습니다(아래 "DB 조회"). 비밀 값은 출력하지 않았습니다.

## 확인된 것
| 항목 | 값 |
|---|---|
| API (`ca-juple-api-prod`) | revision `ca-juple-api-prod--userlinks-0ce209c4`, 이미지 `juple-api@sha256:8d4a3bd2…` (2026-12-18 백포트) |
| Web (`ca-juple-web-prod`) | revision `ca-juple-web-prod--webauth-9a9ee9b6`, 이미지 `juple-web@sha256:14490509…` |
| Admin (`ca-juple-admin-prod`) | revision `ca-juple-admin-prod--userlinks-0ce209c4`, 이미지 `juple-admin@sha256:d44c5255…` |
| Notify worker | `…--support-ea954d62`, `juple-api@sha256:9d9fee52…` |
| Billing worker | `…--yearly-8be367b5`, `juple-api@sha256:c70a236a…` |
| push-dispatch Job | 5분 주기, `sha256:9d9fee52…` |
| billing-reconcile Job | 15분 주기, `sha256:c70a236a…` |
| blob-cleanup Job | 30분 주기, `sha256:1df939ca…` |
| **retention Job** | **매일 03:17 UTC 예약(Schedule)**, 이미지 `sha256:21a6d397…` = **1.0.10 이전 이미지** |
| azure-cost-sync Job | 매일 02:10 UTC, `sha256:9290a1a3…` |
| 약관 | `Terms__CurrentVersion=2026-11-27`, `Terms__EnforceAcceptance=true` (게시 언어: 한국어만 승인, 번역 승인 0건 - 저장소 기준) |
| 멤버십 | `Billing__ProgramEnabled=true` |
| 앱 버전 정책(공개 API) | Android latest **50** / minimum **50**, iOS latest **18** / minimum **18**. Admin DB 값이 환경변수(33/24, 8/0)를 대체하고 있음 |
| App Store | KR 스토어에 1.0.9 공개 중(릴리스 2026-12-19) |
| 고객 로그인 | `Authentication__Juple__Mode=Enabled`(Google/Apple 활성). 기존 Entra 고객 인증 설정(`Authentication__EntraExternalId__*`)도 **아직 API에 남아 있음** → 기존 Entra 로그인은 아직 종료되지 않음 |
| Entra 계정 삭제 | `EntraAccountDeletion__Enabled=true` |
| 관리자 Entra | Admin 앱 구동 중. 관리자 권한은 DB(`AddAdminIdentities`)에 있어 이번에 조회하지 못함 |
| 사업자 정보(Web 설정) | 상호, 대표자, 사업자등록번호, 통신판매업 신고(광진구청, 번호), 주소, 문의·개인정보 책임자 이메일, 책임자 성명·직책 있음. **전화번호 없음, 호스팅 제공자 없음** |
| `Retention__OperationalPurgeEnabled` | PROD 환경변수에 **없음**(기본 false) |

## DB 조회 (읽기 전용 집계, 2026-12-20 추가)
| 항목 | 값 |
|---|---|
| 마이그레이션 | 89개 적용, 마지막 `20261216044812_AddAdminIdentities`. **`AddLegalRetention`, `AddAdminAuditLogAppendOnly` 모두 미적용**(`retention.LegalRecords/LegalHolds`·`TR_AdminAuditLogs_AppendOnly`·신규 컬럼 없음) |
| 사용자 | 16명. Entra 연결 16(이메일 6, 기타 10), Google/Apple 연결 10 / 이 중 Entra와 겹침 10 → **Entra만 있는 계정 5명**(최근 30일 활동 1명, 7일 0명) |
| 관리자 | 활성 1/1, `admin.AdminIdentities` 1행 |
| 결제 기록 | `StorePurchases` 4건, **사용자와 분리(UserId null)된 것 2건**, 봉인 토큰 삭제 0건 |
| 문의 / 삭제 요청 | `SupportInquiries` 9, `MemberDeletionRequests` 0 |
| 감사 로그 | `AdminAuditLogs` 161행(가장 오래된 2026-10-19) |
| 체험 원장 | `MembershipTrialLedger` 53 |
| 백업 | PITR 보존 7일(차등 24시간), 가장 이른 복원 시점 약 12-13, **LTR(장기 보존) 비활성**, 중복성 Geo, S0, Korea Central. 이전 PITR 복원은 약 60분 소요 |
| 호스팅 계약 | Azure 청구 계정 유형 개인, 약관 Microsoft Customer Agreement, 구독 1개(Enabled), 리전 koreacentral |

분리 결제 2건은 1.0.10 이전 삭제 경로로 남은 것이며 `retention.LegalRecords`에는 아직 없습니다. 마이그레이션 적용 후 이 2건을 법적 기록으로 옮길지(백필)는 **결정 필요**입니다(기본: 건드리지 않고 별도 승인 후 처리).

## 확인하지 못한 것 (이유)
- (해소) 분리 결제 기록은 위 "DB 조회"에서 확인(2건). 1.0.10 이전 이미지는 법적 기록 테이블을 쓰지 않으므로 `retention.LegalRecords`는 마이그레이션 적용 전에는 존재하지 않습니다(12-18 이전 삭제에 대한 법적 기록 분리 보존이 없었을 수 있음 → 법률·운영 확인 항목).
- **Google Play에서 Android 50이 실제로 내려받아지는지**(Play 콘솔은 조회하지 않음).
- **1.0.10 마이그레이션 충돌 가능성**: 로컬에서 `AddAdminIdentities` 이후 EF 스크립트(58줄)를 검토했을 때 추가 전용(nullable 컬럼 2, 테이블 2, 인덱스 3, 트리거 1)이며 DROP/DELETE/ALTER COLUMN 없음. PROD 데이터 대비 충돌(예: 이미 있는 이름)은 PROD DB를 보지 못해 직접 확인하지 못했습니다. 적용 직전 `dotnet ef migrations script --idempotent`로 만든 스크립트를 PROD 적용 전 검토하는 단계를 계획에 넣었습니다.

## 계획에 미치는 영향
1. 최소 지원 빌드가 Android 50 / iOS 18이므로 활성 앱은 모두 버전별 약관 동의를 지원합니다(≥44 / ≥12). 따라서 `Terms__CurrentVersion` 변경으로 재동의를 강제해도 구버전 앱이 막히지 않습니다.
2. 1.0.9 강제 업데이트는 정책상 이미 적용 중이므로 "기존 고객 Entra 로그인 종료"의 전제(1.0.9 출시 + 강제 업데이트)는 iOS는 충족, Android는 Play 배포 상태 확인이 필요합니다. 종료 자체는 API 설정 변경과 공지가 필요하며 이번 작업 범위 밖입니다.
3. retention Job이 이미 매일 돌고 있고 이미지가 오래되었으므로, 1.0.10 이미지로 바꾸기 전에는 `OperationalPurgeEnabled`가 의미 없고, 바꾼 뒤에도 값을 설정하기 전에는 false입니다.
