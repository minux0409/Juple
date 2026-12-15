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

## 결과 - iOS Simulator, PROD (2026-12-15, Mac)

기준 `0438b52a`, 별도 worktree에서 `JUPLE_SIGN_IN=juple`, PROD API(`https://api.juple.co.kr`)로 빌드. iPhone 17 Simulator(iOS 27). 계정은 테스트 계정만 사용했고 토큰·이메일은 기록하지 않는다. 시각은 KST.

### 빌드

- `npm ci`, `bundle exec pod install` 성공. `Podfile.lock`은 `ReactCodegen` checksum 1줄만 바뀐다(아직 커밋하지 않음 - `RELEASE_BACKLOG.md` IOS-21).
- 서명 없는 `iphoneos` Release와 `iphonesimulator` Release 컴파일 성공(앱, Share Extension). 신규 코드에서 나온 경고 없음.
- 번들에 PROD API, Google/Apple 엔드포인트, `com.juple.app.auth://oauthredirect`가 있고 dev/localhost 주소는 없다. 앱 entitlements에 Sign in with Apple, Associated Domains `applinks:juple.co.kr`, App Group이 있다.

### 실제 검증 완료

| # | 확인 | 결과 |
| --- | --- | --- |
| 5 | Google 로그인 | `ASWebAuthenticationSession` 시스템 확인창 → Google 계정 선택 → Home. Microsoft 화면 없음. 사용자 ID @MC75B9WP(Android와 같음). 로그인 20:42:34, 20:51:38 |
| - | 로그인 취소 후 재로그인 | 시스템 확인창 취소 시 오류 없이 로그인 화면으로 복귀, 다시 로그인 성공 |
| 7 | 앱 종료 후 재실행 | 연속 3회 cold start 모두 로그인 유지 |
| - | 앱 본체 Refresh Token Rotation | 서버 로그 `juple-ios`/`juple.api`: 92 → 96 → 98 → 100 → 106 → 110, 각 1회만 redeemed |
| - | 앱 실행 중 자동 갱신 | 21:05:27 서버 로그에 refresh(110). 마지막 cold start 20:56:26 + Access Token 10분 - 60초 여유와 일치 |
| 8 | 공유 시트에서 저장(앱 종료 상태) | Safari → Juple 확장 저장 성공(201), 앱에서 재조회. 앱 세션 영향 없음 |
| - | Share Extension 독립 세션 | 로그인마다 `urn:juple:grant:share_session`(scope `juple.share`) 발급. 확장 체인 94 → 104 → 108 |
| - | Share Extension Access Token 만료 후 갱신 | 마지막 확장 토큰 20:56:06 이후 21:09에 공유: 21:09:02 `juple.share` refresh(108) 성공, 저장 201 |
| - | Android 세션 유지 | iOS 로그인 후에도 Android refresh 정상(82 → 89 → 102, 마지막 21:03:11) |
| - | 서버 오류 | 20:40-21:10 `fail`/`crit`, `invalid_grant`, `refresh_conflict`, `session_ended` 없음. 20:54:23 API 인스턴스 시작은 autoscale(`SuccessfulRescale`) |
| - | 다크모드, 한국어/영어, 아랍어 RTL | 즉시 적용, 화면 미러링 정상. 예외: Home URL 입력창 아이콘(IOS-20) |
| - | 멤버십 화면 | 구매, 구매 복원, Apple ID 설정에서 해지 안내 유지 |

테스트 링크는 7개다. Android에서 저장한 3개, iOS에서 저장한 Hamster - Wikipedia(20:53), Safari 공유 2개(20:55 Sunflower seed, 20:56 Golden hamster), 그리고 확장 토큰 만료 확인용으로 추가 저장한 Dwarf hamster - Wikipedia(21:09).

### 미검증

- **4 Apple 로그인(Native Sign-in)**: Simulator가 Apple 계정에 로그인하지 못해(설정 앱 `com.apple.appleaccount` 401) iOS가 요청을 거절했다(`AKAuthenticationError -7022` → `ASAuthorizationError 1000`, 20:45:15/38/43). Juple은 일회성 코드 요청까지만 했고 Apple 완료 요청은 없었으며, 앱은 "Sign-in failed" 안내 후 정상 상태로 남았다. Juple 코드 문제가 아니라 Simulator 제약이다. 실기기 검증은 USB 설치 대신 TestFlight 내부 테스트로 한다(IOS-22).
- 약관 화면의 구독 관리 영역 미노출: 빌드에서 제거됨을 확인했지만(`terms-subscription-rights` 없음) 약관 미동의 상태를 만들 수 없어 실제 화면은 보지 않았다.
- 6, 9-14: 미실행.
- 서버 DB 측(회원·SocialIdentity·체험·링크 소유자·이전 세션 폐기)은 Windows에서 별도 확인한다.

### 출시 전 수정

- IOS-19 (해결, 2026-12-15): 시스템 로그인 확인창의 앱 이름이 "JupleMobile"(`CFBundleName`)이었다. 앱 `Info.plist`의 `CFBundleName`을 `Juple`로 바꿨고(`PRODUCT_NAME`·실행 파일·식별자는 그대로), Simulator에서 "'Juple'이(가) …"로 표시됨을 확인했다.
- IOS-20 (검토 완료, 수정 없음): Home URL 입력창은 URL을 위한 의도된 LTR 필드다. 아랍어에서도 입력·아이콘·터치 영역에 문제가 없다.
- IOS-21 (해결): `Podfile.lock` `ReactCodegen` checksum 1줄 커밋. `dbaa39f2` 위에서 `pod install` 후 변경 없음.

### 다음 단계 - TestFlight 내부 테스트 (2026-12-15 결정)

USB 연결 실기기 설치(기기 등록, Developer Mode, Development 프로파일)는 하지 않는다. Simulator 검증은 위 결과로 종료하고, 실기기 항목은 TestFlight 빌드로 확인한다.

- 확인 항목: Apple Native Sign-in(Face ID), identity token audience·nonce, Android·Web과 같은 @VVZUHDJZ(다른 ID면 즉시 중단, 이메일 기반 병합 금지), 비공개 릴레이 이메일 유지, 신규 회원·체험 중복 없음, Apple 취소 후 재로그인, 실기기 Share Extension, Universal Links, production APNs, 배포 서명과 entitlements.
- Archive 전에: Mac의 App Store 배포 프로파일(2026-10-24 생성)에는 `com.apple.developer.applesignin`이 없다. 앱 프로파일을 Sign in with Apple 포함으로 다시 만들어야 하며(`-allowProvisioningUpdates` export가 자동으로 함 - Apple Developer 변경이라 승인 필요), 내보낸 IPA의 entitlements에 Sign in with Apple, `aps-environment = production`, `applinks:juple.co.kr`, App Group이 있는지 확인한다.
- Archive 전에 IOS-21(`Podfile.lock` 1줄)을 커밋에 포함한다.
