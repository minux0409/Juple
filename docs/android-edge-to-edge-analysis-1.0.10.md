# Android edge-to-edge: Play Console recommendations on 1.0.10 (51) - cause analysis

Date: 2026-12-20. Scope: analysis only. No code, library, version, deployment or PROD change was made.
Evidence: the final release APK (`C:\app\JupleBackups\android-builds\1.0.10-51-final-20261220\`, commit `d4605920`) disassembled with
`dexdump -d`, every call site of the flagged APIs resolved to an original class through that build's `mapping.txt`; Juple sources;
RN 0.87.0 / react-native-screens 4.27.0 sources in `node_modules`; Gradle `dependencyInsight`. The Play Console page itself was not
readable from here, so the two recommendation texts are inferred from the five APIs named in the request.

## 1. Where each flagged API comes from (build 51)

| API (Play list) | Caller in the shipped DEX (original name) | Owner | Runs on a real user's device? |
|---|---|---|---|
| `Window.setStatusBarColor` | `com.facebook.react.views.view.WindowUtilKt` (`enableEdgeToEdge`: sets TRANSPARENT; reached from `ReactActivityDelegate` and `ReactModalHostView`) | **React Native core 0.87.0** | Yes, on every launch and every Modal, but it only sets "transparent", which Android 15+ ignores anyway |
| | `com.swmansion.rnscreens.gamma.modals.formsheet.FormSheetDialog.onCreate` | react-native-screens 4.27.0 ("gamma" modal API) | No: Juple JS never uses it (only the classic native-stack `presentation` values) - dead code kept in the APK |
| | `com.google.android.material.datepicker.MaterialDatePicker` | Material 1.13.0, pulled in by `@react-native-community/datetimepicker` (and by react-native-screens) | No: `datetimepicker` is in `package.json` but not imported anywhere in `src/` |
| `Window.setNavigationBarColor` | **`com.juple.app.JupleSystemBarsModule.applyNavigationBar`** | **Juple** (the only Juple-owned hit) | Only on Android < 15: the call is guarded by `SDK_INT < VANILLA_ICE_CREAM`, but Play's static scan flags the reference regardless of the guard |
| | `WindowUtilKt` (RN), `MaterialDatePicker` (Material) | RN core / Material | as above |
| `LAYOUT_IN_DISPLAY_CUTOUT_MODE_DEFAULT` and `_SHORT_EDGES` | `WindowUtilKt.statusBarShow()` (DEFAULT) and `statusBarHide()` (SHORT_EDGES), in the **non-edge-to-edge branch**, written through R8 outlines (`...PrecomputedTextCompat$Params$$ExternalSyntheticApiModelOutline2`, only a carrier name) | **React Native core** | No: with `edgeToEdgeEnabled=true` (`android/gradle.properties:44`) and targetSdk 36 the branch is never taken; Juple never calls `StatusBar hidden` |
| (related, not on Play's list) `setDecorFitsSystemWindows`, `setNavigationBarContrastEnforced` | androidx.core / RN | libraries | - |

Juple's own code never sets a status bar colour, a cutout mode, or a layout flag. Nothing in `MainActivity`, styles or the manifest does
(no `windowLayoutInDisplayCutoutMode`, no opt-out attribute).

Conclusion: of 5 flagged APIs, 1 call site is Juple's (`setNavigationBarColor`, guarded), the other 8 call sites are React Native (3 APIs),
react-native-screens (1, unused path) and Material (2, unused path). Three of the five APIs (status bar colour, both cutout modes) cannot be removed from Juple's own code because Juple does not use them.

## 2. Edge-to-edge / WindowInsets state

- targetSdk 36, compileSdk 37, minSdk 24. Android 15+ force edge-to-edge for the activity; the opt-out attribute is not used (and is ignored on 16).
- RN edge-to-edge is on (`edgeToEdgeEnabled=true`): `ReactActivityDelegate` -> `Window.enableEdgeToEdge()` makes both bars transparent and the
  content draws behind them on all API levels (< 15 as well).
- Insets are handled in JS with `react-native-safe-area-context` (95 files use `useSafeAreaInsets`/`SafeAreaView`; one `SafeAreaProvider`;
  `TabScreenSafeArea`). Modals use `statusBarTranslucent` + `navigationBarTranslucent` (AppModal, BottomSheetModal, BlockingProgressOverlay, MembershipPromptDialog; InfoCallout and PhotoCropper set only `statusBarTranslucent`).
- `JupleSystemBarsModule` keeps the navigation-bar icon appearance and window background in step with the app theme (and copies it to every RN dialog window).
- `MainActivity`: `windowSoftInputMode=adjustResize`, `screenOrientation=portrait`, `configChanges` includes orientation/screenSize/smallestScreenSize/density/uiMode.
- Other activities in the merged manifest are libraries': AppAuth (`AuthorizationManagementActivity`, `RedirectUriReceiverActivity`), Google Sign-In (`SignInHubActivity`),
  Play Billing (`ProxyBillingActivity`, `ProxyBillingActivityV2`), `GoogleApiActivity`; plus Juple's `ShareReceiverActivity` (NoDisplay, never draws). They use platform themes
  (`@ref/0x1030010`) and are not edge-to-edge-aware; that is a probable source of the other "edge-to-edge may not display for all users" recommendation, and
  they cannot be changed by Juple.

So the app is already edge-to-edge; the recommendations are about **deprecated API references in the binary**, not about a layout that is broken today.

## 3. Impact on screens (by design analysis; no device run was part of this task)

No behaviour changes today: these calls are existing behaviour of build 51 and 1.0.9. The table says what a future fix could touch, and what to test.

| Area | Relevant mechanism | Risk when the APIs are changed / on Android 15-16 |
|---|---|---|
| Home, 보관함, 컬렉션, 마이페이지 | safe-area insets from the provider | none from the flagged calls; re-check header / tab bar padding after any change |
| 로그인, 약관 동의 | normal screens + library activities for Google (AppAuth/Sign-In) | library activities are outside Juple's layout control |
| 공유를 통한 링크 저장 | `ShareReceiverActivity` is NoDisplay; the review screen is in MainActivity | none |
| 키보드 | `adjustResize` + edge-to-edge insets | highest-regression area if window flags are touched: test every text field screen |
| 팝업 / 시트 | RN Modal dialog windows themed by `JupleSystemBarsModule` | any change to nav-bar colour handling must keep the dialog-window path (dark app must not show a white bar) |
| 다크모드 | nav-bar icon appearance + window background | same as above |
| RTL | insets are start/end aware in RN; no flagged API involved | none expected |
| 폴더블 / 태블릿 | **Android 16, targetSdk 36: `screenOrientation=portrait` and resizability limits are ignored on displays >= 600 dp** (opt-out only until targetSdk 37) | The app will rotate and resize on such devices today; layout (`layout/responsiveGrid.ts`, no landscape-specific screens) needs a real foldable/tablet pass - a separate, more valuable item than the deprecated calls |
| Android 15 / 16 vs 7-14 | colours ignored on 15+; honoured and set by RN/Juple before | any change must keep Android 7-14 correct (minSdk 24) |

## 4. Improvement plan that keeps today's design

1. **Juple (cheap, low risk):** replace the direct `window.navigationBarColor = color` in `JupleSystemBarsModule` with the AndroidX path
   (`androidx.activity` `enableEdgeToEdge(SystemBarStyle)` is already on the classpath, 1.9.0) or drop the call for API >= 29, where RN already makes the bar
   transparent and the window background (already set by the module) shows through; keep a tiny `< 29` fallback behind AndroidX/reflection-free API. Removes Juple's own flag; the design is unchanged
   because from API 29 the colour is overridden by the transparent window anyway. Needs a regression pass on Android 9/10/12/14 + a dark-popup check.
2. **Material DatePicker:** remove the unused `@react-native-community/datetimepicker` dependency (not imported in `src/`). R8 then drops `MaterialDatePicker` (two flagged calls).
   Requires a package change = explicit approval; verify with the same DEX call-site script after the build.
3. **react-native-screens FormSheetDialog:** unused "gamma" path; goes away only with a newer react-native-screens that no longer references the deprecated calls, or an R8 rule
   (`-assumenosideeffects` is not appropriate; the class is reached through its own manager) - treat as library-update item, revisit when upgrading RN/screens.
4. **React Native `WindowUtilKt` (status bar colour, nav bar colour, both cutout modes):** not fixable in app code. Options: upgrade RN when upstream replaces them (track the RN release notes /
   issue), or ignore: Play states these as recommendations for API 35+, they are no-ops on 15+, and RN is the same for every RN app. Do not patch `node_modules` (generated/vendor).
5. **Library activities:** cannot be made edge-to-edge by Juple; expected to remain until AppAuth / Play services / Billing ship updates. Keep the dependencies current at routine upgrade time.
6. **Large screens (Android 16):** add a foldable/tablet QA pass and decide the portrait policy before targetSdk 37; this is the real compatibility exposure.

Expected result after 1 + 2: Juple's own and Material references disappear; remaining hits = RN core + react-native-screens + library activities. The console recommendation may stay open until those libraries move; that is not a policy violation or a user-visible defect.

## 5. How to re-check (for 1.0.11)

`dexdump -d` the release APK, grep invokes of `setStatusBarColor`, `setNavigationBarColor`, `layoutInDisplayCutoutMode`, and resolve the caller class with `mapping.txt`
(script used here: scratchpad `callers.py`, not kept in the repo). Compare the list with section 1.

## 6. Not verified

- The exact wording/affected-class list in the Play Console (not accessible from here).
- Behaviour on a real Android 15/16 phone, foldable or tablet (no such device run in this task).
- Which of the two console recommendations lists the library activities.
