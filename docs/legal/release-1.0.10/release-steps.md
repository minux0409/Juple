# 1.0.10 출시 절차 (PROD)

## 커밋 대상
- `apps/admin/app/(admin)/`, `apps/admin/lib/`, `apps/admin/tests/`
- `apps/mobile/`, `apps/web/`
- `backend/src/`, `backend/tests/`
- `docs/data-retention.md`, `docs/legal/`

커밋에 넣지 않는 것: `apps/admin/AGENTS.md`, `apps/admin/CLAUDE.md`, `docs/membership-prod-readonly-audit.md`, `logcat-r35a-final-polish-samsung.txt`.

## 배포 순서 (아직 실행하지 않음)
1. `AddLegalRetention` 적용
2. API와 retention Job 이미지 배포
3. `AddAdminAuditLogAppendOnly` 적용
4. 웹, Admin 웹 배포
5. Android·iOS 1.0.10 출시
6. 약관·처리방침은 승인 후 별도 게시

계정 삭제가 한 번이라도 일어난 뒤에는 PROD에서 `AddLegalRetention`의 `Down`을 실행하지 않습니다.

## 자동 파기 켜기 (승인 후에만)
API Container App과 retention Job에 `Retention__OperationalPurgeEnabled=true`. 먼저 Admin의 파기 예정 건수와 분류 대기 목록을 확인합니다. IaC에는 넣지 않았으므로 켠 뒤 `infra/azure/retention-cleanup-job`을 다시 배포하면 설정이 유지되는지 확인합니다.

## Android 1.0.10 (51)
최종 커밋에서 다시 빌드합니다. `apps/mobile/android`에서 아래 값을 환경변수로 두고 `./gradlew bundleRelease`.

## iOS 1.0.10 (19) - MacBook
심사 중인 1.0.9 (18)은 건드리지 않습니다.

1. 최종 커밋을 받고 `apps/mobile`에서 `npm ci`, `cd ios && bundle exec pod install`. 새 네이티브 의존성은 없습니다. `Podfile.lock`이 바뀌면 확인합니다.
2. `ios/.xcode.env.local`(커밋되지 않는 파일)에 아래 값을 `export`합니다.
3. Xcode에서 버전 1.0.10, 빌드 19를 확인하고 Release Archive 후 TestFlight에 올립니다.
4. 번들이 PROD API를 가리키는지, 로그인, 약관 동의, 사업자 정보 메뉴, 공유 확장을 확인합니다.

```sh
export JUPLE_API_ENV=production
export JUPLE_API_BASE_URL=https://api.juple.co.kr
export JUPLE_PUBLIC_WEB_HOST=juple.co.kr
export JUPLE_SIGN_IN=juple
export JUPLE_ENTRA_PROD_INSTANCE=https://juple.ciamlogin.com/
export JUPLE_ENTRA_PROD_TENANT_ID=9cc10dba-a023-436b-a90b-181829718f38
export JUPLE_ENTRA_PROD_API_CLIENT_ID=a61bc80e-2d14-4ff0-9fd7-bc6a63c8e2a0
export JUPLE_ENTRA_PROD_NATIVE_CLIENT_ID=8fef152a-09ca-4a52-b02a-976b16ccd285
```

Android 빌드에도 같은 값을 씁니다(`JUPLE_API_ENV`는 Android에서는 자동 설정).
