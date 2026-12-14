# Google · Apple 로그인 전환 계획 (Phase 5 - 실행하지 않음)

원칙: 새 로그인을 켜는 것(5-B·5-C)과 기존 로그인을 끄는 것(5-D·5-E)은 분리한다. 5-C까지 기존 회원의 로그인은 바뀌지 않아야 한다. 각 단계는 별도 승인 후 실행한다. 운영에서 Migration Down은 실행하지 않는다. 운영 회원 데이터를 임의로 삭제하지 않고, 계정 이전·병합·데이터 복사 기능은 만들지 않는다. 별도 유료 인프라는 추가하지 않는다. **user 13의 관리자 연결과 권한, 관리자 Entra 인증은 모든 단계에서 유지한다.**

## 5-A. 콘솔과 운영 인증 설정 준비

- 실행 조건: 로컬 커밋 검토 완료.
- 작업: Google Cloud(웹 OAuth 클라이언트 redirect URI `https://api.juple.co.kr/api/v1/auth/google/callback`, 동의 화면 게시 상태), Apple Developer(App ID `com.juple.app`의 Sign in with Apple, Services ID의 domain·return URL `https://api.juple.co.kr/api/v1/auth/apple/callback`, 기존 키 재사용), Key Vault에 서명·암호화 키, provider token 키, Google secret, Apple `.p8` 저장(값은 화면·로그·Git에 남기지 않음), `app/prod.bicepparam`의 Google client id·Services ID·key id.
- 중단 조건: 등록 거절, Key Vault 권한 실패, 기존 키가 이 App ID에 쓸 수 없음.
- 롤백: 새 콘솔 등록과 새 secret 삭제. 서비스 영향 없음.

## 5-B. 운영 Backend 배포와 제한 검증

- 실행 조건: 5-A 완료, 배포 승인. 실행 중인 모든 workload의 이미지 digest 기록.
- 작업(순서 고정): ① DB 시점 복원 확인과 복사본 적용 검증 ② `AddJupleSocialSignIn` ③ `AddAppleLifecycleAndMemberDeletion`, `AddAppleNotificationReview` ④ 확인 ⑤ API → Worker·Job 배포(**로그인이 꺼져 있어도 새 코드는 새 테이블을 읽는다**) ⑥ 기존 고객 Entra 로그인·관리자 로그인·결제 화면 확인 ⑦ 새 인증을 `jupleSignInMode=Pilot`(목록 비움)으로 켜고 Job `appleRevocationEnabled` ⑧ 테스트 계정 등록(`juple-sign-in.md`의 Modes 절차) 후 실제 Google·Apple 로그인, 미등록 계정 거절 확인 ⑨ 웹 쿠키는 트래픽 0% 미리보기 리비전에서 확인 ⑩ Forwarded IP 실측(위조 `X-Forwarded-For`, 서로 다른 두 망, IPv6) ⑪ Apple 알림 URL 등록 후 **테스트 계정만**으로 이메일 끄기·동의 철회 확인(철회는 그 계정을 삭제한다).
- "제한 활성화"의 의미: Backend가 `PilotSubjects`의 계정만 허용한다. 엔드포인트 자체는 공개되어 누구나 시도할 수 있지만, 목록에 없는 계정은 회원·체험·토큰이 만들어지지 않는다.
- 중단 조건: 복사본 검증 실패, 기존 로그인 회귀, 요청 제한이 전체 사용자에게 공유됨, 알림 응답이 200이 아님, `auth.apple.notification.review`·`.undetermined` 오류.
- 롤백: `Pilot` + 빈 목록(Apple 알림·토큰 폐기는 계속 동작) 또는 이전 digest, Apple 알림 URL 해제. 추가된 테이블은 남긴다(데이터 손상 시에만 시점 복원). 알림으로 삭제된 테스트 계정은 되돌리지 않는다.

## 5-C. 모바일 실제 검증

- 실행 조건: 5-B 통과.
- 작업: `JUPLE_SIGN_IN=juple` Android Release(업로드 서명, Internal testing), Android 실기기, Mac에서 iOS 컴파일, iOS Archive, iPhone 실기기(`ios-social-sign-in-verification.md`), 공유 확장, Apple 웹·네이티브 `sub` 일치, 결제·구매 복원, 계정 삭제 후 Apple 연결 해제(실패·토큰 없음일 때의 안내 화면 포함), 실제 Apple 알림과 재전송, Admin의 Apple 알림 확인. Android HTTPS App Links 콜백 전환 가능 여부 확인.
- 중단 조건: `sub` 불일치, 구매 복원 실패, iOS 컴파일 실패, 공유 저장 실패.
- 롤백: 테스트 트랙 빌드 보류. 기존 앱·회원 영향 없음.

## 5-D. 서비스 전환

- 실행 조건: 5-C 통과, 법률 검토 항목 결정(`data-retention.md`, 방침·약관 초안), 기존 회원·유료 구독자 재조사와 처리 방침 결정.
- 작업(순서 고정): ① 회원 안내 ② 개정 방침·약관 게시(시행일), `jupleSignInMode=Enabled` ③ 모바일 버전·빌드 증가 ④ 스토어 제출(심사용 계정 설명) ⑤ 두 스토어에서 업데이트 가능 확인 ⑥ 웹 인증 전환(`signedInWebJupleSignIn=true`) ⑦ 강제 업데이트(`minimumSupportedBuild`, ⑤ 확인 후) ⑧ 최소 2주 관찰(로그인 성공률, `account.apple-revocation.run`, 401·429, 문의).
- 중단 조건: 심사 거절, 업데이트 미노출, 로그인 실패율 상승, 구독자 문의 급증.
- 롤백: 웹 변수 제거, `minimumSupportedBuild` 내리기, 새 빌드 배포 중단. 이미 게시한 안내와 새로 가입한 계정은 남는다. 새 로그인을 끄면 그 계정들은 다시 켤 때까지 접근할 수 없다.

## 5-E. 기존 고객 Entra 정리

- 실행 조건: 5-D 관찰 통과, 남은 삭제 요청 완료, 관리자 로그인이 고객 tenant·앱 등록에 의존하는지 먼저 확인.
- 작업: 기존 고객 인증 비활성화(API의 고객 Entra 수용 중단 - **코드 변경 필요**), 고객 전용 Entra 리소스만 정리, 관리자 Entra 유지, 최종 보안·비용 확인.
- 중단 조건: 관리자 로그인 영향, 지울 대상이 관리자와 공유됨.
- 롤백: 비활성화는 이전 digest로 복구. **Entra 리소스·사용자 삭제는 되돌리기 어려우므로** 삭제 전에 별도 승인을 받는다.
