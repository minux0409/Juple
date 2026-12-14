# iOS Google · Apple 로그인 검증 절차 (Mac 필요 - 아직 실행하지 않음)

iOS 코드는 한 번도 컴파일하거나 실행하지 않았다. 아래가 끝나기 전에는 iOS를 검증 완료로 보지 않는다.

## 준비

1. 저장소를 받고 `apps/mobile`에서 `npm ci`, `cd ios && bundle exec pod install` (AppAuth는 CocoaPods로 설치된다. `Podfile.lock` 변경을 확인하고 커밋 대상에 넣는다).
2. `ios/.xcode.env.local`에 `export JUPLE_SIGN_IN=juple`. 개발 확인은 API를 `Authentication:Juple:Enabled` 환경으로 두고 Metro를 `--reset-cache`로 시작한다.
3. Apple Developer: App ID `com.juple.app`에 Sign in with Apple capability, 프로비저닝 프로파일 갱신.

## 확인 항목

| # | 확인 | 기대 |
| --- | --- | --- |
| 1 | 앱 Debug 컴파일 | `JupleAppleSignInModule.mm` 포함 성공, TurboModule `NativeAppleSignInIOS` 코드 생성 |
| 2 | 앱·Share Extension 타깃의 Signing & Capabilities | Sign in with Apple(앱), Keychain Sharing 그룹 동일, App Groups 동일, `aps-environment` 유지 |
| 3 | Share Extension 컴파일 | 성공 |
| 4 | Apple 로그인(실기기) | 시스템 시트, 첫 로그인은 계정 생성 후 약관, 취소는 조용히 복귀 |
| 5 | Google 로그인 | `ASWebAuthenticationSession`, 복귀 후 로그인 |
| 6 | 이메일 가리기 | 계정 화면에 중계 주소 표시 |
| 7 | 앱 종료 후 재실행 | 로그인 유지 |
| 8 | 공유 시트에서 저장(앱 종료 상태) | 저장 성공. 앱 세션이 그대로이고 확장은 자기 토큰만 갱신 |
| 9 | 로그아웃 후 공유 | 저장되지 않고 로그인 안내 |
| 10 | 계정 전환 후 공유 | 이전 계정에 저장되지 않음 |
| 11 | 재인증 3종(삭제, 내보내기, 잠금 암호 재설정) | 같은 계정만 통과, 다른 계정은 거절되고 기존 로그인 유지 |
| 12 | 계정 삭제 | 로그인 화면으로 한 번만 이동, 세션 만료 알림 없음. iOS 설정 > Apple 계정 > Apple로 로그인 목록에서 Juple이 사라짐 |
| 12-1 | 로그인한 상태로 iOS 설정에서 Juple의 Apple 로그인 사용 중단(테스트 계정) 후 앱으로 복귀 | 로그인 화면으로 이동, Share Extension 저장 불가. 서버 알림이 등록된 환경이면 계정 데이터도 삭제 |
| 12-2 | 앱이 켜져 있는 동안 위 중단 | `credentialRevokedNotification`으로도 같은 결과 |
| 12-3 | 정상 상태에서 여러 번 복귀, 비행기 모드 | 로그아웃되지 않음 |
| 13 | 웹의 Apple 로그인과 비교 | 같은 Apple 계정이 앱과 웹에서 **같은 Juple 계정**(subject 일치). 다르면 중단하고 보고 |
| 14 | 공유 링크 `/c/...` | Universal Link 설정이 있는 환경에서 앱으로 열림(현재 placeholder라면 해당 없음) |
| 15 | Release Archive 및 TestFlight 설치 | 4-12 반복 |
