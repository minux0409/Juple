# 1.0.10 PROD 반영 계획 (2026-12-20 갱신, 실행 전 계획서)

이 문서는 계획입니다. 마이그레이션, 배포, 약관 게시, 동의 버전 변경, 자동 삭제 활성화, 앱 빌드, 스토어 변경은 실행하지 않았습니다.
PROD 현재 상태는 `prod-state-2026-12-20.md`(읽기 전용 조회)가 근거입니다. DB는 방화벽 때문에 조회하지 못했습니다.

## 0. 실행 직전 다시 확인할 것
1. DB 마이그레이션 현황(Azure 안에서 도는 방법으로만): 마지막 적용이 `AddAdminIdentities`이고 `AddLegalRetention`, `AddAdminAuditLogAppendOnly`가 대기인지. 이미 적용되어 있으면 순서 1·4단계는 건너뜁니다.
2. `dotnet ef migrations script --idempotent`로 만든 스크립트를 PROD 적용 전에 검토(이름·인덱스 충돌 여부). 로컬 검토는 추가 전용(nullable 컬럼 2, 테이블 2, 인덱스 3, 트리거 1)이었습니다.
3. 롤백 기준 이미지: API `sha256:8d4a3bd2…`(백포트, 현재), Admin `sha256:d44c5255…`, retention Job `sha256:21a6d397…`, 그 외 Job·worker는 `prod-state-2026-12-20.md`의 값.
4. 운영자 결정 D1~D12(`decisions.md`)와 법률 검토 결과.
5. Android 50이 Play에서 실제 내려받아지는지(최소 지원 빌드가 이미 50/18이므로 확인 필수 - 정책 값은 내려받을 수 있는 빌드에 대해서만 올린다는 운영 규칙).

## 1. 순서와 이유
| 단계 | 내용 | 이유 / 호환 |
|---|---|---|
| 1 | PITR 시점 기록 후 `AddLegalRetention` 적용 | 추가 전용이라 현재 API와 공존. HEAD 코드는 새 테이블이 있어야 하므로 이미지보다 먼저 |
| 2 | **juple-api 이미지를 쓰는 모든 컨테이너를 HEAD로 교체**: API, notify worker, billing worker, push-dispatch / billing-reconcile / blob-cleanup / retention / cost-sync Job | 같은 이미지·같은 스키마를 쓴다. 일부만 바꾸면 법적 기록 없는 삭제 경로가 남음. `Retention__OperationalPurgeEnabled`는 설정하지 않음(false) |
| 3 | Admin 이미지 교체(저장 링크 조회, 법적 기록·보존 화면, 운영자 삭제 기록) | Admin 전용 엔드포인트라 앱 계약 변경 없음 |
| 4 | `AddAdminAuditLogAppendOnly` 적용 | 감사 로그 UPDATE/DELETE 차단. **2단계 전체가 끝난 뒤**에만(구 이미지가 감사 로그를 수정·삭제하면 실패한다) |
| 5 | Web 배포(코드 변경이 있을 때만) | 약관 게시와 분리 |
| 6 | 약관 게시(별도 승인, 아래 2) | |
| 7 | Android 1.0.10 / iOS 1.0.10 빌드·제출 | 최신 master 기준 재빌드(기존 AAB 51은 최종본이 아님). 버전 변경·빌드는 별도 승인 |
| 8 | 스토어 문구·이미지 | 약관 게시 후 |
| 9 | 자동 삭제 활성화 | 아래 3 |

## 2. 약관 게시와 시행일 (D1 제안)
- 약관 10조의 자체 약속: 변경은 시행 7일 전부터 게시, **이용자에게 불리하거나 중요한 변경은 30일 전부터** 게시하고 앱에서도 따로 알림. 법정 고지 기간을 확정하는 조문은 찾지 못했습니다(`legal-sources.md`).
- 이번 개정의 성격: 운영자 주도 계정 삭제 기준 명시(이용자에게 불리하다고 볼 여지), 운영자의 저장 링크 조회 고지, 구독·로그인 문구 정리. **법률 검토에서 "불리·중요하지 않다"고 결론내지 않는 한 30일**이 자체 약속에 맞습니다. 그 결론이 나오면 7일.
- 제안 일정(최종 승인이 2026-12-28일 때): 12-28 공지 게시(앱 공지사항 + 약관 페이지 안내) → 시행일 **2027-01-27**(30일) 또는 **2027-01-04**(7일). 시행일에 `Terms__CurrentVersion`을 시행일 날짜로 바꾸고 API와 Web을 함께 배포합니다(재동의 강제).
- 앱 동의 요약(1.0.10)과 약관 시행을 맞추려면 **시행일 전에 Android·iOS 1.0.10이 스토어에서 내려받아져야** 합니다(요약 문구가 앱 안에 있으므로). 어긋나도 약관 본문은 서버에서 내려오므로 동의 화면은 열리지만, 요약에 운영자 조회 문장이 빠진 앱이 남습니다. iOS는 Mac 빌드가 필요해 일정에 영향이 큽니다.
- 게시 작업: 현행 2026-11-27 약관을 `ArchivedPublishedTerms.json`으로 보관 → `terms_build.py --version <시행일>` → `PublishedTerms.json` 교체 → `legalContent.ts`의 처리방침·삭제 안내 한국어 갱신 → `generateConsentDocuments.mjs`와 `--check` → **웹 참고 번역 재생성**(`apps/web/scripts/generateReferenceTranslations.mjs`, 아래 4) → 테스트 → API·Web 배포.
- 번역은 승인하지 않은 채 게시합니다(승인 전에는 한국어 원문 + 참고 번역). 실제 검수가 끝난 언어만 `approval`을 바꿉니다.

## 3. 자동 삭제(`Retention:OperationalPurgeEnabled`)
- 운영자가 "기간과 삭제 예정 대상을 검증한 후 활성화"하기로 했으므로 이번에는 켜지 않습니다. PROD retention Job은 이미 매일 돌고 있으나 구 이미지입니다.
- 검증 절차: HEAD 이미지 배포 후 Admin의 보존 화면에서 범주별 삭제 예정 건수를 확인 → 운영자 승인 → API와 retention Job에 같은 값을 설정하고 `prod.bicepparam`에 반영 → 첫 실행 결과(Purged, Failures)를 확인.
- 켜기 전에는 처리방침의 "n년 뒤 삭제" 문구가 사실과 어긋납니다. 켠 뒤 문구가 사실이 됩니다. 게시 시점과 활성화 시점의 선후는 D2.

## 4. 번역과 웹 참고 번역
- `translations/export_reference_map.py --terms <PublishedTerms.candidate.json>`로 조회 맵을 만들고 `node apps/web/scripts/generateReferenceTranslations.mjs --maps <dir>`(기본 dry run, `--write`)로 `legalReferenceTranslations/*.json`을 갱신합니다. 원문 전체 문자열이 맞는 문서만 교체하고 나머지는 그대로 둡니다(한국어 해시가 달라지면 자동으로 한국어로 대체됨).
- 한국어 원문이 확정되면 `legalContent.ts`를 갱신한 뒤에 실행해야 전체 일치합니다(지금 실행하면 변경된 줄이 일치하지 않는다고 보고함 - 의도된 동작).

## 5. 구버전 앱 호환
- 스키마는 추가 전용, 새 엔드포인트는 Admin 전용이라 앱 계약 변경이 없습니다.
- 현재 최소 지원 빌드가 Android 50 / iOS 18이므로 모든 지원 앱이 버전별 동의를 지원합니다. `MinimumSupportedBuild`는 구버전이 안전하지 않을 때만 올리고 `LatestBuild`만 올립니다.
- 기존 고객 Entra 로그인: API에 설정이 남아 있습니다. 종료는 별도 작업(설정 제거, 공지)이며 1.0.9 강제 업데이트 이후에 합니다. 관리자 Entra는 유지합니다. 약관 2조는 "종료 전에 안내"로 되어 있어 종료 공지가 먼저 필요합니다.

## 6. 롤백
- 코드: `AddLegalRetention` 적용 **후**에는 법적 기록 로직이 없는 API/Job 이미지로 되돌리지 않습니다(그 사이 계정 삭제가 법적 기록을 잃음). 문제가 생기면 고쳐서 앞으로 배포(fix-forward). 2단계 전에는(마이그레이션 적용 전) 현재 이미지 유지가 곧 롤백입니다.
- DB: PROD에서 `Down`을 실행하지 않습니다. 복구가 필요하면 먼저 `retention.*`을 내보냅니다.
- 약관: `Terms__CurrentVersion`을 되돌려도 이미 한 동의 기록은 남습니다. 이전 본문은 Archived에 있습니다.
- Admin: 직전 이미지로 되돌릴 수 있고(저장 링크 조회 등만 사라짐) 감사 로그 트리거는 남습니다.
- 자동 삭제: 설정을 되돌리면 중단되나 이미 삭제된 기록은 복원되지 않습니다 - 켜기 전 검증이 유일한 안전장치입니다.
