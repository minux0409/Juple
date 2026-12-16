# Juple sign-in (Google / Apple)

Juple's own authorization server (OpenIddict 7.10.1) for customers. Everything here is behind `Authentication:Juple:Mode` (default **Disabled**: nothing is registered, the endpoints answer 404, customers sign in with Entra as before). Operators keep signing in with Entra in every mode.

## Modes: Disabled, Pilot, Enabled

| `Authentication:Juple:Mode` | Who can use Google / Apple sign-in | Existing Entra customers and operators |
| --- | --- | --- |
| `Disabled` (default) | nobody; the endpoints answer 404 | unchanged |
| `Pilot` | only the accounts in `PilotSubjects` | unchanged |
| `Enabled` | everyone | unchanged - ending Entra customer sign-in is a separate step (cutover 5-E, a code change) |

**Requirements for cutover 5-E (ending Entra customer sign-in), so the Admin Web keeps working** (verified against the code on 2026-12-16; 5-E itself is not built): (1) the Entra token scheme and the API app registration stay - the Admin Web signs in through the same Entra tenant and API scope; (2) the Admin API needs only `admin.AdminIdentities` + an active grant and does not read the customer sign-in table; (3) the Admin Web also calls `GET /api/v1/users/me/terms`, `POST /api/v1/users/me/terms-acceptance` and `GET /api/v1/terms/document`, which resolve the operator's account through its Entra row in `identity.ExternalIdentities` - after the handover that row belongs to the operator's new account, so 5-E must keep accepting a REGISTERED operator identity (`IAdminIdentityStore.ContainsAsync`) on those endpoints while refusing every other Entra token; (4) an operator's Entra identity is never deleted from Entra (deletion paths check `AdminIdentities` right before the directory call). The Admin Web client app (`c9e88b03-...`) is a different Entra app registration from the customer Web / mobile ones, so the customer clients can be disabled in Entra without touching it.

`Mode`, when set, decides; the older `Enabled=true` still means Enabled when `Mode` is absent. Bicep: `jupleSignInMode` and `jupleSignInPilotSubjects` in `infra/azure/app/main.bicep`; only `Authentication__Juple__Mode` is emitted, so an image from before this change stays off.

**An account is named by its verified provider subject, never by email** (so Apple private relay addresses work). A list entry is `google:<64 hex>` or `apple:<64 hex>`: SHA-256 of `juple-pilot-v1|<provider>|<subject>`. It is not the subject or an email; the API refuses to start in Pilot with any other shape of entry.

Registering a test account (the subject is not known in advance):

1. Deploy with `Pilot` and the list as it is (empty at first: nobody can sign in).
2. The tester starts "Google / Apple 로 계속하기" in a browser (Web preview or Android). The attempt is refused with a page that shows their key; nothing is created.
3. The tester sends the key to the operator. The operator adds it to `jupleSignInPilotSubjects` and deploys (a new revision).
4. The tester signs in again.

For iOS native Apple sign-in no page is shown; the API logs `auth.pilot.refused Key=apple:...`. Only add a key that a known tester reported (or that appears at the time they tried): anyone on the internet can try to sign in and will see their own key.

What the server enforces, independent of any app or web flag:

- the gate runs after the provider token is verified and **before anything is written**: no user, social identity, trial record, provider token or Juple token for an account not on the list (browser callback and iOS native grant alike);
- token issuance (code, refresh, re-authentication ticket, share session) checks the list again, and in Pilot every authenticated request does (database lookup per request, Pilot only);
- a short-lived sign-in flow record (no user data) is still written when anyone starts a browser sign-in, as in `Enabled`;
- a refused native Apple sign-in still exchanges Apple's code with Apple; the returned token is discarded and nothing is stored.

Changes take effect with the new revision:

- removing an account from the list: its next request is refused and its refresh ends the session (app, web and share extension). Its data stays;
- `Pilot` -> `Enabled`: sessions continue;
- ending the pilot without opening to everyone: **use `Pilot` with an empty list, not `Disabled`**. Every customer session stops the same way, while Apple notifications and token revocation keep working. `Disabled` also turns off the notification endpoint (404), so a notification sent then is lost unless Apple repeats it (not verified).

Pilot accounts are real accounts with real data in Production. Delete them in the app after testing; their trial hash stays for the ledger's normal period.

## Model

- A social account is an ordinary Juple user with one `ExternalIdentity` in Juple's own tenant (`JupleIdentity.TenantId`) and one `identity.SocialIdentities` row. Code that resolves "tenant + object id" works unchanged.
- The identity is **(provider, subject)** from a verified provider token; the subject is compared case-sensitively. An email never finds, links or merges an account, and never carries a trial or membership.
- **One sign-in provider per account** is the current policy, enforced by `UX_SocialIdentities_UserId`. Offering account linking later means dropping that index in a migration and adding an explicit, re-authenticated linking flow.
- No existing member is migrated or merged. Their data stays; they sign up anew. The operator account keeps its Entra identity and admin grant.

## Endpoints

| Endpoint | Purpose |
| --- | --- |
| `GET /connect/authorize?provider=google|apple` | authorization code + PKCE; `juple_tz`, `ui_locales`, `juple_reauth` optional |
| `GET /api/v1/auth/google/callback`, `POST /api/v1/auth/apple/callback` | the provider's return (must be registered at the provider) |
| `POST /api/v1/auth/apple/nonce` | nonce for native Sign in with Apple |
| `POST /connect/token` | code, refresh, `urn:juple:grant:apple_native` (iOS), `urn:juple:grant:share_session` |
| `POST /api/v1/auth/logout` | ends this session and its share session |
| `POST /api/v1/auth/reauthentication` | body `{"purpose": "deleteAccount" \| "dataExport" \| "collectionLockReset"}`: one-time ticket for "sign in again as the same account, for this" |
| `POST /api/v1/auth/apple/notifications` | Apple server-to-server notifications |
| `GET /api/v1/auth/session` | 204 while this sign-in still stands |

Clients: `juple-web`, `juple-android`, `juple-ios` (public, PKCE). Redirect URIs come from configuration.

## Sessions

- Access token 10 minutes (encrypted; opaque to clients). Refresh token 60 days, rotated on every use and sliding.
- **Absolute lifetime: 365 days from the interactive sign-in** (`auth_time`, `SessionAbsoluteDays`). Refreshing never moves it; every issued token is capped to what remains, and the share extension's session carries the same `auth_time`. After it: `session_ended`, sign in again. Sensitive actions still need their own recent re-authentication.
- Every request checks that its token and session are not revoked (database, no in-memory cache), so logout and account deletion apply to all replicas immediately.
- Refresh errors carry `juple_reason`:
  - `refresh_conflict`: the session is alive, another request used this token first. Re-read the current token / cookie and retry **once**.
  - `session_ended`: sign out (expired, past the absolute end, revoked).
  - Anything else (network, 5xx, 429, a 400 without `juple_reason`): keep the session; do not retry in a loop.

### Reuse of a refresh token

A refresh token (and an authorization code) is claimed by one atomic database update, so **exactly one request, on any replica, ever gets tokens from it**. A second request gets nothing:

- within `RefreshReuseLeewaySeconds` (30 s): `refresh_conflict`, the session stays. This is what keeps two honest concurrent refreshes from ending the session.
- after the leeway: the reuse revokes the whole session (both the holder of the old token and of the new one must sign in again).

The leeway therefore gives an attacker with a stolen, already-used token nothing. Its cost: if the response carrying the new token is lost, the client cannot get it again and the person signs in again.

## Web client (`apps/web`, `JUPLE_WEB_SIGN_IN=true`)

Off by default: the Web keeps the Entra sign-in until the variable is set.

| What | Where |
| --- | --- |
| Refresh token | cookie `__Secure-juple-web-rt`: HttpOnly, Secure, SameSite=Strict, host-only on the API, `Path=/connect/token`, Max-Age = the token's remaining life. Never in a response body |
| Access token | memory only; a reload asks for a new one with the cookie |
| PKCE verifier, `state`, return path | `sessionStorage` for the round trip only |
| `localStorage` | no token; only a "sign-out pending" note when the server could not be told |

- CSRF / CORS: the cookie is honoured only with an `Origin` equal to the origin of a configured `WebRedirectUris` entry; the credentialed CORS policy covers `/connect/*` and logout for those origins only; a token in the body is ignored for `juple-web`. SameSite=Strict works because `juple.co.kr` and `api.juple.co.kr` are one site (another pair of domains would not).
- The return path is restricted to a path of the Web app itself (no open redirect); the code is bound to PKCE and `state` and removed from the address bar at once. It can still appear in the Web ingress access log, where it is single-use and useless without the verifier.
- Tabs: refreshes are serialized with Web Locks, the new access token / sign-out / account change is passed with `BroadcastChannel`; a tab whose browser is now signed in as someone else reloads.
- Screens: the sign-in page has only "Google로 계속하기" and "Apple로 계속하기" (a first sign-in creates the account, then the Terms); 계정 shows the method and the sign-in e-mail (an Apple relay address as is, nothing when there is none) and no password rows.

## Mobile app (`JUPLE_SIGN_IN=juple` at build time)

Off by default: a build without the variable keeps the Entra sign-in. The value is inlined into the JS bundle (`babel.config.js`), so set it for the build that bundles (Android: the Gradle process environment; iOS: `ios/.xcode.env.local`), and start dev Metro with `--reset-cache` after changing it.

| What | How |
| --- | --- |
| Google (Android, iOS), Apple (Android) | system browser through AppAuth: Custom Tabs / `ASWebAuthenticationSession`, authorization code + PKCE. No WebView |
| Apple (iOS) | system Sign in with Apple sheet (`JupleAppleSignInModule.mm`) + `apple_native` grant |
| Return address | `com.juple.app.auth://oauthredirect`. A custom scheme can be claimed by another app; the code is useless without the PKCE verifier. Share-link App / Universal Links are unchanged |
| Storage | Android Keystore / iOS Keychain (`com.juple.app.auth.juple`, this device only): refresh token and provider name. Access token in memory only |
| Refresh | one in flight per process; on `refresh_conflict` the stored token is re-read and retried once only if it changed |
| iOS Share extension | its own session (`share_session` grant, saving only), in the shared Keychain item; it rotates its token itself. Ends with the app session, account switch or deletion |
| Android share save | same process and session as the app |
| Buttons | Google's official "G" (from its sign-in assets) and Apple's logo outline from Sign in with Apple JS |

`http://` API addresses are accepted for sign-in only in a debug build (local development).

On iOS a session that came from the Apple sheet keeps Apple's user identifier in secure storage. The app asks iOS for the credential state when it starts, returns to the foreground or receives `credentialRevokedNotification` (which native apps do not get for an Apple Account deletion). `revoked` / `notFound` signs this device out (session, Keychain, Share extension); `transferred`, `unknown` and errors change nothing. The app never deletes data on this basis - only the verified server notification does.

## Sensitive actions

Account deletion, data export and resetting (or first setting) the Collection lock password need a **one-time proof** in addition to a recent `auth_time`:

1. The app asks for a ticket naming the action, and signs in again with the provider. Another account is refused and nothing is created.
2. The resulting access token carries `juple_proof` (5 minutes). The action consumes it atomically: same account, same action, unexpired, once.

A refresh or an old session therefore never authorizes these. A failure after the proof was consumed means signing in again. Entra sessions keep the previous `auth_time` rule.

Limitation: Google and Apple cannot be forced to ask for a password. The proof shows a fresh round trip through the provider as the same account, not a re-typed credential; on an unlocked device where the provider session is still open it can be a few taps.

## Account deletion and Apple

One transaction deletes the account, its sessions (app, web, share extension), social identity and reauthentication flows, then the client clears its secure storage. The stored Apple refresh token is detached, not deleted, and revoked:

- at once (`POST https://appleid.apple.com/auth/revoke`, 8 s cap, as the client id it was issued to);
- if Apple does not answer 200: by the blob cleanup Job (`*/30` in Production), backing off 5 min x 2^n up to 6 h;
- after `AppleRevocationDeadlineDays` (30): the token is erased and the row marked **abandoned** (logged, the Job exits 1) - never recorded as revoked. The retention Job removes that row 90 days later.

Failure review:

- A token that is already invalid: Apple answers 200, the row is removed.
- No token was ever stored (a sign-in that returned none): deletion proceeds and there is nothing to revoke.
- Permanent (wrong key or client id, `revoke_400`) and temporary (`revoke_503`, `revoke_unavailable`) failures are retried the same way; a permanent one shows as `LastRevocationErrorCode` repeating, and ends as abandoned.
- Monitoring: Job log `account.apple-revocation.run` (pending / abandoned counts), `.failed` (code), `.abandoned` (error); the Job's exit code is 1 on a failure or abandonment.
- Failure records hold the client id, a short error code, attempt counts, dates and - until success or abandonment - the sealed token and the subject hash. No email, name or raw token; logs carry codes only.

**Telling the person.** When the deleted account signed in with Apple and nothing confirms the revocation at that moment (no stored token, or the immediate attempt did not succeed), `DELETE /api/v1/account` answers `200 {"appleManualRevocationAdvised": true}` instead of 204. Android and iOS show a dialog after the sign-out, the Web lands on `/account-deleted`; both give Apple's steps (iPhone: Settings > name > Sign in with Apple > Juple > Delete; account.apple.com > Sign-In & Security) and link [Apple's guide](https://support.apple.com/102571), in the app's 17 languages. The wording says the account is deleted and that Apple may still list Juple - it never says the revocation happened. Nothing about the deleted account is shown or kept for this. Apple's article gives the removal steps for iPhone; for the web it only describes viewing the list. The localized names of Apple's menu items were not checked against Apple devices. A revocation that is abandoned after 30 days cannot be announced: the account and its email are gone.

While waiting the row holds the sealed token and `SHA-256(provider|subject)`, so that a new sign-in by the same person drops the old revocation instead of revoking the new grant. Deletion never waits for Apple. The Job needs `appleRevocationEnabled` and the Apple key settings (`infra/azure/blob-cleanup-job`). Google: no token is stored (only the identity is read), so there is nothing to revoke.

## Apple server-to-server notifications

URL to register (after deployment, on the primary App ID): `https://api.juple.co.kr/api/v1/auth/apple/notifications`.

Checked before anything changes: signature against Apple's published keys (cached), `iss`, `aud` (our App ID or Services ID), `iat` (at most 7 days old, 5 minutes of skew), `exp` if present, size limit, per-address rate limit. `jti` is remembered for 90 days, so a repeat changes nothing. 503 while keys cannot be fetched, 400 for an invalid notification, 200 otherwise (also for unknown accounts and types). Payloads and subjects are not logged.

| Event | Effect |
| --- | --- |
| `consent-revoked` | **deletes the Juple account and its data** and ends every session (app, web, share extension); see the ordering rules below |
| `account-deleted` (also `account-delete`) | the same deletion |
| `email-disabled` / `email-enabled` | records the relay forwarding state only; an older event never overwrites a newer one |
| sign-out in the app or on the web | not a notification: ends the session, keeps the data |

Why deletion: Apple's [TN3194](https://developer.apple.com/documentation/technotes/tn3194-handling-account-deletions-and-revoking-tokens-for-sign-in-with-apple) says of both notifications: "ensure you've completed the following operations to meet the requirements of account deletion".

The deletion is the normal account deletion, inside the same transaction that records the event, but entered by the notification: no re-authentication of the person, no Apple token revocation (Apple has already invalidated the tokens), no Entra task (these accounts have none). A failure rolls back everything, including the event record.

What is never deleted by a notification:

- anyone but the holder of the Apple identity with that `sub` - never a Google or Entra account;
- an account created **after** the event (the person deleted theirs and signed up again);
- an account with any operator record (`AdminUsers`): its sessions end, outcome `operator_protected`, logged as an error;
- for `consent-revoked` only, when the person signed in after the event (or within 5 minutes before it) and Apple does not confirm the revocation:

| Apple's answer about the stored refresh token (`POST /auth/token`) | Result |
| --- | --- |
| stands | the message is older than a new consent: nothing changes |
| `invalid_grant` | the revocation is in force: deletion |
| no stored token to ask with | **nothing is deleted**; sessions end, outcome `review_required`, logged as an error |
| no usable answer | 503, nothing recorded, so a redelivery is handled again |

### Reviewing what was left for a person

`review_required` and `operator_protected` are stored with the account to look at (never the Apple subject or payload), once per notification id.

| Step | How |
| --- | --- |
| Notice | log lines `auth.apple.notification.review` (on receipt) and `auth.apple.review.open Count= OldestAgeDays=` (error, every run of the blob cleanup Job while anything is open), in the existing Log Analytics workspace - no new service |
| Query | `ContainerAppConsoleLogs_CL \| where Log_s has "auth.apple.review" or Log_s has "auth.apple.notification"` |
| Look | Admin > 사용자 > Apple 알림 확인 (Owner): Juple ID, kind, times, guidance |
| Act | contact the person if needed. Never delete on the notification alone. 확인 완료 records who checked (`account.apple_review.resolved`) and changes nothing else |
| Closes by itself | the person signs in again, or the account is deleted (the link to the account is then erased) |

An unchecked item is never purged by retention. `auth.apple.notification.undetermined` is different: nothing was stored (503), so only the log line shows it and Apple's redelivery is what handles it. **Not verified:** how often and for how long Apple redelivers after a 503, and how Apple answers a refresh-token check after a real revocation. Apple also limits such checks (about once a day per token); here they happen only for this case.

## Members of the earlier email sign-in

No account is migrated or merged. A member who can still sign in deletes the account in the app. One who cannot asks support; an **Owner** operator handles it in Admin > 사용자 > 기존 회원 삭제 요청:

1. Enter the Juple ID and a ticket number. The server reads the account's sign-in address from Entra and shows it with a one-time code (14 days, 5 attempts, only its hash stored).
2. Mail the code **to that address** (the page gives the text). The member replies from it.
3. Enter the code and the Juple ID again and confirm. The normal account deletion runs, including the Entra user. Issuing a new code closes the earlier ones.

Operator accounts (any `AdminUsers` row), Google / Apple accounts and accounts of another tenant are refused, as is everything while Entra deletion is off. Audit: `member_deletion.started` / `confirmed` / `completed` (ids only).

Security review:

- The server verifies the code; there is no way to confirm without it. It is bound to one request and one account, expires in 14 days, allows 5 wrong attempts (counted atomically before comparing; each is audited as `member_deletion.code_rejected`), is stored as a hash, is claimed by one confirmation only and cannot be used after completion. Eligibility and the Juple ID are checked again at confirmation.
- **Limit of the identity check: the operator sees the code** (they must mail it), and the server cannot see the mail. A forged `From` address alone is useless, but an Owner could type the code without any reply; the audit record is the only control against that. The operator checks that the reply (not a new mail) came from that address with passing SPF/DKIM, and never sends the code elsewhere.
- Improvements that need no paid mail service, **not built**: (a) keep the Entra self-service path open until 5-E so the member resets the password with Entra's email code and deletes in the app - then no operator is involved (preferred while it lasts); (b) a second Owner approves (there is one Owner today).
- Automatic verification (a confirmation link) would need outgoing mail from the server, which Juple does not have and this change does not add.
- A member who has lost that mailbox cannot be verified this way - **[REVIEW REQUIRED]** what else is acceptable.

## Android return address

Kept: `com.juple.app.auth://oauthredirect`.

- Risk: another installed app can register the same scheme. It can intercept or block a sign-in (the code is useless without the PKCE verifier), and could start its own sign-in pretending to be `juple-android`, a public client; `prompt=select_account` makes a Google person choose, so it cannot happen silently there.
- **PKCE reduces the harm of a stolen code but does not fully prevent another app from impersonating Juple's sign-in or from disrupting the return to the app.** This remains an accepted residual risk of the custom scheme.
- Phase 5 checks, on the Production domain with a store-signed build, whether an HTTPS App Link callback can replace it.
- A verified HTTPS App Link callback was **not** built: it cannot be verified without a Production web deployment; Custom Tabs does not reliably open an app on a redirect without a tap; builds not signed by the fingerprint in `assetlinks.json` (sideloaded or upload-key builds) would not verify - and a failure breaks all Android sign-in.
- To do it later: an `/auth/app-callback` page with a manual "open Juple" fallback, both redirect URIs accepted during transition, real-device tests with a Play-signed build. The `/c/` share links are not touched.
- iOS: `ASWebAuthenticationSession` delivers the scheme only to the app that started it.

## Forwarded client address

Microsoft's [ingress overview](https://learn.microsoft.com/en-us/azure/container-apps/ingress-overview): a client's `X-Forwarded-For` "is appended to", "Only the rightmost IP is provided by Azure Container Apps", other values "must be validated by the user". The code uses only the right-most entry, which matches. The page does not describe the Envoy layer or paths around the ingress, so this is **not verified in Production**: the cutover plan has a required live check. A CDN or proxy added in front later would change which entry is the client.

## Request limits

Fixed windows, **per replica, in memory** (N replicas allow up to N times as much). They stop floods and loops; they are not a quota. A refusal is `429` with `Retry-After`. A 64-request concurrency ceiling on the sign-in endpoints remains.

| Setting (`Authentication:Juple:RateLimits:`) | Default | Keyed by | Reasoning |
| --- | --- | --- | --- |
| `AuthorizePerAddressPerMinute` | 60 | address | one sign-in makes 2 calls; many people share a carrier / office address |
| `CallbackPerAddressPerMinute` | 30 | address | one per sign-in |
| `NoncePerAddressPerMinute` | 30 | address | one per native Apple sign-in |
| `TokenPerAddressPerMinute` | 300 | address | refreshes of everyone behind one address (each app about one per 10 minutes) |
| `RefreshPerSessionPerMinute` | 20 | session | normal use is one per 10 minutes; room for several restored tabs |
| `SharePerSessionPer10Minutes` | 10 | app session | issued once per sign-in, repeated only after loss |
| `ReauthenticationPerAccountPer10Minutes` | 10 | account | a person retrying a sensitive action |

`TrustForwardedClientIp` **must be `true` behind Azure Container Apps**: otherwise every caller has the ingress's address and shares one limit. Only the right-most `X-Forwarded-For` entry is used, because the ingress appends it ([ingress overview](https://learn.microsoft.com/en-us/azure/container-apps/ingress-overview)); anything left of it is the caller's own text. IPv6 is grouped by /64.

## Admin separation

The Admin API authenticates with Entra only and refuses Juple principals even with an admin grant. Customer endpoints pick the scheme by token shape; each scheme then validates signature, issuer, audience and lifetime itself.

## Keys and secrets

User-secrets locally; Key Vault / Container Apps secrets when deployed; the same values on every replica of the API. Never in the repository or logs.

| Setting | Rotation |
| --- | --- |
| `SigningKeys` (RSA PEM, 2048+) | prepend the new key; remove the old one after 60 days |
| `EncryptionKeys` (Base64 32 bytes) | same; removing an old key early signs those sessions out |
| `ProviderTokenKeys` (`Id`, `Key`) | prepend with a new id; keep old ids until nothing sealed with them remains (a re-sign-in reseals) |
| Google client secret, Apple `.p8` | replace at the provider, then in configuration |

## Not done / not verified

- Re-authentication proves a fresh round trip through the provider, not that a password was typed.
- Apple revocation, the refresh-token check and notifications were tested against stand-ins only; real accounts were never deleted.
- The iOS credential-state check and its notification are tested in JS only; the native code is not compiled.
- Not verified against the real Google / Apple services: everything. In particular whether Apple returns the same subject for the native app and the web Services ID, and the cookie on the real `juple.co.kr` / `api.juple.co.kr`.
- Browser behaviour was verified locally in headless Chrome only (not Safari, Firefox or a phone).
- Android was verified on an emulator against a local API with stand-in provider pages. No real phone.
- **iOS was never compiled or run** (no Mac): the Apple sign-in module, the entitlement, the Keychain sharing and the Share extension changes are unverified.
- A sign-in that is under way when the app is killed is lost; the person signs in again.

## Deployment runbook (nothing of this has been run)

Before:

1. Confirm the last row of `__EFMigrationsHistory` in Production is `20261210144619_AddAdminNotificationTypes`.
2. Restore a copy of the Production database (point-in-time restore), apply the script to the copy, check the 7 `identity` tables and 14 indexes, then drop the copy.
3. Note the UTC time just before the real apply and confirm point-in-time restore covers it. The script only adds objects, is transactional (`XACT_ABORT`) and skips itself if already applied. Never run the migration's Down in Production.
4. Record the image **digest** every workload runs now (API, notify worker, billing worker, every Job, Web) - they differ. These are the rollback targets.

Apply and deploy, sign-in still off everywhere:

Order: backup and restore check -> `AddJupleSocialSignIn` -> `AddAppleLifecycleAndMemberDeletion` -> `AddAppleNotificationReview` -> verify -> new API -> workers / Jobs -> verify existing customer and operator sign-in -> limited activation. **The new code reads the new tables even while sign-in is Disabled**, so no new image goes out before all three migrations.

5. Apply `AddJupleSocialSignIn` (`infra/sql/auth/add-juple-social-sign-in.sql`), then `AddAppleLifecycleAndMemberDeletion` (`infra/sql/auth/add-apple-lifecycle-and-member-deletion.sql`), then `AddAppleNotificationReview` (`infra/sql/auth/add-apple-notification-review.sql`), **before any new API, worker or Job image**: the new code reads these tables even while sign-in is off (entitlement, account deletion, retention Job).
6. Deploy API, then workers and Jobs, then Web; verify each workload's digest.
7. Check the .NET runtime in the built image (`dotnet --list-runtimes`): the Dockerfile's `aspnet:10.0` tag floats, so confirm it is the current security patch.
8. Regression: existing customer (Entra) sign-in on Web, Android, iOS; operator Admin sign-in; membership and billing screens; public pages.

Enabling (separate approval):

9. Register the redirect / callback URIs at Google and Apple. Put keys and provider secrets in Key Vault / Container Apps secrets.
10. API: `Authentication:Juple:Mode=Pilot` first (see Modes above), `Issuer`, keys, providers, `TrustForwardedClientIp=true`, `WebRedirectUris:0=https://juple.co.kr/auth/juple/callback` (also where expired attempts are sent), Android / iOS redirect URIs. In Bicep: `jupleSignInMode`, `jupleSignInPilotSubjects` and the `jupleSignIn*` parameters of `infra/azure/app/main.bicep` (Key Vault secret names only; `app/prod.bicepparam` still needs the Google client id, Apple Services ID and key id).
11. Web, after the API is verified: `signedInWebJupleSignIn = true` in `web/prod.bicepparam` (`JUPLE_WEB_SIGN_IN=true`). This replaces the Entra sign-in on the Web: existing Entra customers can no longer sign in there.

Rollback:

- Web: remove `JUPLE_WEB_SIGN_IN` (back to Entra).
- API: `Pilot` with an empty list, `Disabled`, or the previous digest. The added tables can stay; do not drop them.
- Once people have signed up with Google / Apple, turning sign-in off or going back locks **those** accounts out until it is on again (their data stays).
