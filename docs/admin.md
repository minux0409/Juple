# Juple Admin Web

**Admin V2 (2026-10-28):** the menu, screens, metric definitions, translation workflow, the additive migration
`AddAdminTranslationWorkflow` and the deployment order are in [admin-v2.md](admin-v2.md). The security model below is unchanged.

The 2026-10-22 local workspace/ledger expansion, new feature flags, metric definitions and safe
deployment dependencies are documented in [admin-workspace.md](admin-workspace.md). Existing UTC
analytics contracts and operator authorization remain unchanged.

The operator tool at `https://admin.juple.co.kr` is a **separate Next.js app** (`apps/admin`, its own image and Container App). It calls only `https://api.juple.co.kr/api/v1/admin/*`. It is not a hidden path of the user Web (`juple.co.kr`), and the user Web contains no admin code.

## Security model

- **The API decides; the Admin Web only presents.** Every `/api/v1/admin/*` controller carries `[Authorize(Policy = JupleAdmin)]` (a reflection test fails the build if one does not, or if a non-admin controller uses it).
- **`JupleAdmin`** = the normal Juple identity checks (authenticated, the `access_as_user` scope, `tid`/`oid` GUIDs, Entra tokens only - a Juple (Google / Apple) token is refused) **plus** `ActiveAdminRequirement`. Its handler maps the token's exact `(tid, oid)` through **`admin.AdminIdentities`** (the operator's own sign-in registry) to the internal `UserId` and reads `admin.AdminUsers` for an **active** grant on every request. It never looks at `identity.ExternalIdentities` (the customer sign-in) and has **no fallback** to it, so ending or changing the customer sign-in never changes who is an operator, and a customer identity whose user holds a grant row is still refused unless it is registered as an operator identity.
  - No token: 401.
  - A valid token whose `(tid, oid)` is not a registered operator identity, a registered one without a grant, an inactive grant or the wrong scope: 403.
  - An active grant: the request runs.
- **The source of truth is a registered operator identity (`admin.AdminIdentities`) mapped to an internal `UserId` that holds an active row in `admin.AdminUsers`.** The following never grant admin access:
  - an email (Juple stores none);
  - an Entra role or app role;
  - a token claim;
  - a request header or body;
  - anything the browser says.

  There is no "make me admin" endpoint, and no email or UserId is hard-coded anywhere.
- **The acting admin** of a change is the `UserId` that the policy authorized for that request (`AdminRequestContext`), never a value from the body.
- **Admin endpoints and account rules:**
  - Admin endpoints are exempt from the subscription write gate (`AllowWhenSubscriptionExpired`).
  - They are **not** exempt from the Terms rule: the operator is an ordinary Juple user who has accepted the current Terms.
- **Admin Web hardening** (`apps/admin/lib/securityHeaders.ts`, `proxy.ts`):
  - `noindex, nofollow, noarchive`, plus `robots.txt` `Disallow: /`.
  - `X-Frame-Options: DENY` and CSP `frame-ancestors 'none'`. The `/auth/callback` bridge is the exception: `'self'`.
  - `Referrer-Policy: no-referrer`, `nosniff`, a restrictive Permissions-Policy, HSTS, and `Cache-Control: no-store`.
  - The per-request CSP limits `connect-src` to the app itself, the configured API and the Entra hosts.
  - Tokens live only in MSAL's session-storage cache: never in our own storage, never logged.
  - The server-rendered HTML contains no admin data. Pages render only after `GET /api/v1/admin/me` succeeds.
- **A non-admin sees only "관리자 권한이 없습니다."** and a sign-out button: no navigation, no data.
  - A 403 in the middle of a session (the grant was deactivated) drops to the same screen at once.

## Data model (migration `20261019005140_AddAdminUsersAuditLogAndInquiryProgress`)

- **`admin.AdminUsers`**
  - Columns: `UserId` (unique, FK to `users.Users`, cascade), `Role` (`Owner` | `Admin`, string with a check constraint), `IsActive`, `GrantedByUserId` (null for the bootstrap Owner), `CreatedAtUtc`, `UpdatedAtUtc`.
  - Deleting the account deletes its grant.
- **`admin.AdminIdentities`** (migration `AddAdminIdentities`)
  - Columns: `UserId` (FK to `users.Users`, cascade), `TenantId`, `ObjectId` (unique together), `CreatedAtUtc`. A Juple (Google / Apple) tenant can never be registered.
  - The migration copies, once, today's mapping: for each user that already holds a grant row, every non-Juple `ExternalIdentities` row of that user. Nothing is matched by email and no API writes this table: an operator changes it with the scripts below.
- **`admin.AdminAuditLogs`**
  - Columns: `AdminUserId`, `Action`, `TargetType`, `TargetId`, `Detail`, `CreatedAtUtc`.
  - No FKs, so the record outlives the admin's account. The history views join the user table by `AdminUserId` and show `-` / `#id` when that account is gone (tested), and nothing in a handover or an account deletion changes a row.
  - It is written in the **same `SaveChanges` (one transaction)** as the change it records.
  - Actions: `support.inquiry.status_changed` (detail `Pending->InProgress`) and `support.inquiry.answered` (detail `X->Answered (N chars)`). **The answer text itself is never copied into the audit log.**
- **`support.SupportInquiries`**
  - New state `InProgress` (처리중). The check constraints are updated, and an answer is present exactly when the state is `Answered`.
  - New column `UpdatedAtUtc`.
  - `Down` turns every `InProgress` back into `Pending` before restoring the old constraints.

## Bootstrap: the first Owner (one-time operator procedure)

1. The person signs in to the Juple app once, so their account exists, and reads their Juple ID (내 페이지, e.g. `@K7MP-4Q8N`).
2. An operator runs the script against the target database. Use **their own** database sign-in, never the application's managed identity:
   - **Preferred:** an Entra database login (`-G`), if the server has an Entra admin.
   - **Otherwise:** the SQL administrator login, read from Key Vault into memory for this one run. It is never printed, typed into a file or committed.

   In Production the server is `sql-juple-prod-y5v2isrk3zbwu.database.windows.net` and the database is `Juple`. Open a temporary firewall rule for the operator's IP the same way as for migrations, and remove it afterwards. Only the Juple ID is passed:

   ```
   sqlcmd -S <server> -d <database> -G -v JupleId="K7MP4Q8N" -i infra/sql/admin/grant-first-owner.sql
   ```

   The script behaves as follows:
   - It accepts `@`, dashes and any letter case.
   - It refuses an unknown Juple ID (error 51001).
   - It refuses when **another** active Owner already exists (51002).
   - Running it again for the same person changes nothing.
   Then register the operator's Entra sign-in. The Admin API resolves operators only through `admin.AdminIdentities`, so without this row the grant cannot be used. The ids are the `tid` and `oid` of the operator's Entra token - exact values, never an email:

   ```
   sqlcmd -S <server> -d <database> -G -v JupleId="K7MP4Q8N" -v TenantId="<tid>" -v ObjectId="<oid>" -i infra/sql/admin/register-admin-identity.sql
   ```

   It refuses an unknown Juple ID (51143), an account with no grant (51144), the Juple tenant (51142) and an Entra sign-in that already maps to another account (51145).
3. Verify that exactly one active Owner exists, and that it is that person:

   ```sql
   SELECT a.[Id], u.[PublicCode], a.[Role], a.[IsActive], a.[GrantedByUserId], a.[CreatedAtUtc]
   FROM [admin].[AdminUsers] a JOIN [users].[Users] u ON u.[Id] = a.[UserId];
   ```

   Expect one row: the person's Juple ID, `Owner`, `IsActive = 1`, `GrantedByUserId` NULL.
4. The person opens the Admin Web and signs in.

**Emergency stop:** `infra/sql/admin/deactivate-admin.sql` (same `-v JupleId=`) sets `IsActive = 0`. Access ends with the very next request, and the row is kept for the record.

Granting further admins is a later, audited Owner flow. It is not built yet, and there is no API for it.

## Moving the operator to a new account (one-time operator procedure)

For handing the Admin Owner role to another account (for example the operator's own new Google account) while the Admin Web keeps its Entra sign-in. The operator's Entra sign-in stays what it is; only the Juple user it maps to changes. Scripts in `infra/sql/admin`, each one transaction, run with an operator's own database login (`sqlcmd -S <server> -d Juple -G -v FromJupleId=... -v ToJupleId=... -i <script>`), idempotent, refusing with a numbered error (nothing changed) when a precondition fails. Nothing is matched by email and no content is touched.

| Step | What | Access during it |
| --- | --- | --- |
| 0 | Apply migration `AddAdminIdentities` (adds the table and copies today's mapping), **then** deploy the API that reads it. In this order the old API still works (it reads `ExternalIdentities`) and the new one already finds the mapping: no gap. | unchanged |
| 1 | `switch-admin-identity.sql`: in ONE transaction the new account gets an active Owner grant and every operator identity of the old account is re-pointed to it. The old grant stays. | the same Entra sign-in now authorizes the NEW account; the old grant is merely unused |
| 2 | Verify in the Admin Web (sign in, `GET /admin/me` shows the new account, a write is audited under it). | - |
| 3 | `remove-admin-grant.sql` for the OLD account (refused while an identity still maps to it, and for the last Owner). The content transfer refuses any account that still holds a grant ROW, a deactivated one included. | unchanged |
| 4 | Content transfer old -> new with `--allow-operator-target` (the new account is the operator; see `account-content-transfer.md`). | unchanged |
| 5 | `finalize-admin-identity-handover.sql`: the operator's Entra rows in `ExternalIdentities` (the Terms calls the Admin Web also makes resolve through them) move to the new account, so the old account owns no Entra sign-in. | unchanged |
| 6 | Delete the old account the normal way. Protections: an account holding a grant row is refused deletion; an operator Entra identity is never registered for Entra deletion and a pending task for one is closed without calling the directory (also for tasks queued earlier). | unchanged |

**Rollback** (`rollback-admin-identity.sql`, one transaction, safe at any point from step 1): re-creates or reactivates the old Owner grant, moves the operator's Entra rows and every operator identity back to the old account, deactivates the new account's grant. It needs the old account to still exist.

| After step | Previous API image | Procedure |
| --- | --- | --- |
| 0 | Works (the table is ignored) | Redeploy the previous image; leave the table. |
| 1, 2 | Works: it reads `ExternalIdentities`, which step 1 did not change, and the old grant is still active | `rollback-admin-identity.sql`, or just redeploy the previous image |
| 3, 4 | Works only after `rollback-admin-identity.sql` (the old grant row is gone) | Run the rollback script first, then the image if needed |
| 5 | **Not on its own**: the previous API resolves the operator through `ExternalIdentities`, which now points at the new account | `rollback-admin-identity.sql` moves the rows back, then the image |
| 6 (old account deleted) | **No.** The old account and its grant no longer exist: the previous image cannot authorize the operator at all. Stay on the current API; if the operator role is lost, restore it with `grant-first-owner.sql` against an existing account and an identity row for it | forward only |

Never delete the old account before steps 2 to 5 are verified.

## Features (round 1)

| Sidebar | State | Source |
| --- | --- | --- |
| 대시보드 | live | `GET dashboard/summary`: SQL `COUNT` aggregates (users total / today / 7 days, links not in trash, links saved today, Collections, shared Collections, open inquiries). "Today" starts at the admin browser's local midnight (validated: at most 36 h before now). |
| 사용자 | read-only | (Owner: 저장 링크, see "Saved links of a member") `GET users`: newest first, keyset paging, exact Juple ID search; link and Collection counts. |
| 콘텐츠 (링크/컬렉션) | disabled (준비중) | No moderation scope decided. |
| 문의 | live | `GET support/inquiries` (전체/접수/처리중/답변완료), `GET {id}`, `PUT {id}/status` (접수 <-> 처리중 only; an answered inquiry cannot go back), `PUT {id}/answer` (1..8000 chars; replaces the answer). The answer is written to the **same row** the person reads in 고객센터 > 문의내역. |
| 분석 (개요 / 사용자 / 저장 활동 / 국가 / 플랫폼) | live (Round 4) | `GET analytics/overview?range=7d\|30d\|90d`. It covers DAU/WAU/MAU from `analytics.UserDailyActivities`, signups, saved links, Collections and platforms; country is "not collected yet". All definitions are in `docs/analytics.md`. |
| 운영 > 앱 버전 | live (Owner edits) | `GET operations/app-version`: the policy the API serves, per platform, with its source. `PUT operations/app-version/{android\|ios}`: the Owner saves one platform's latest / minimum supported build. See "App version policy" below. |
| 운영 > 시스템 상태 | live | API `/health`, `GET operations/system` (environment, API build, server time) and the Admin Web build (`JUPLE_ADMIN_BUILD_VERSION`). |

### App version policy (운영 > 앱 버전, `/operations/app-version`)

- **Storage.** `admin.MobileVersionPolicies` (migration `20261026015229_AddMobileVersionPolicies`): at most one row per platform (`Platform` = `android` | `ios`, the key), `LatestBuild`, `MinimumSupportedBuild`, `UpdatedByAdminUserId` (no FK, null = written by an operator procedure), `UpdatedAtUtc`, `Version` (rowversion). Check constraints repeat the API's rules (builds >= 1, minimum <= latest, known platform).
- **Precedence.** A platform with a row serves the row's builds; a platform without one serves the deployed `MobileVersionPolicy` configuration exactly as before. The store URL is always configuration. An API revision older than the table, or a rollback, simply serves configuration again.
- **Serving.** `GET /api/v1/app-update/{platform}` and the bootstrap's `mobileVersionPolicy` read `MobileVersionPolicySource`: a per-replica cache of 30 s (the replica that saved drops it at once), then the public 60 s HTTP cache - a save reaches every app within about 90 s. If the table cannot be read, the configuration is served and a warning is logged. A contradictory row is served as "no policy", never as a block. Response shapes are unchanged.
- **Editing.** Any active admin can read; only the **Owner** can save (403 `ownerRequired` otherwise; the page shows the editor only when the API says `canEdit`). The server checks every value: whole numbers 1..2100000000, minimum <= latest, the `version` the operator loaded (409 `appVersionChanged` when someone saved in between - the page reloads instead of overwriting), and explicit confirmations: `confirmMinimumIncrease` for raising the minimum (forced update for older builds) and `confirmLatestDecrease` for lowering the latest. Values equal to the current ones write nothing. Each save writes the audit record `operations.app_version.updated` (target `MobileVersionPolicy`, id = platform, detail `latest 33->34; minimum 24->24; from configuration`) in the same transaction.
- **Operations rule (unchanged).** Enter only builds the store can actually deliver, and raise the minimum only after the new build is confirmed downloadable (`docs/architecture.md`, "Rolling out an update").

### Saved links of a member (사용자 > 저장 링크, `/users/{id}/links`)

Read only, Owner only. The 사용자 table's link count opens it, and the member detail page (`/users/{id}`) embeds the same list. It shows the totals (전체 / 정상 보관 / 휴지통), then one page of links: photo, saved title, address, site, saved time, edit time, Collections and state; a click opens one link with the member's memo.

- **API.** `GET /api/v1/admin/users/{userId}/links` (`search`, `searchField` all | title | url | site, `status` all | active | trash, `sort` savedDesc | savedAsc, `page`, `pageSize` 20 | 50 | 100) and `GET .../links/{linkId}[?reveal=true]`. The Owner check runs on the server for every request (403 `ownerRequired` for another operator; 401/403 for a member token or no token); an unknown or deleted member, or a link that is not that member's, is 404. Every query starts from `Items.UserId = member` in SQL, paging/filter/sort happen in SQL, so one page is loaded at a time and another member's link cannot be returned.
- **Audit.** Every look is written before the answer leaves (the request fails if the record cannot be written): `pii.user.links_viewed` (target `UserLink`, id = member id), `pii.user.link_viewed` and `pii.user.link_address_revealed` (id = `member/link`). Only ids and the NAMES of the query filters are kept, never a searched word.
- **Masking.** The stored address is masked by default: credentials before the host, the value of parameters that look like secrets (token, key, signature, code, session ...), 40+ character opaque query values and opaque path segments are replaced by `•••`; addresses inside the memo too. The original is returned only by `reveal=true` (a button in the detail), recorded separately. Searching the URL still matches the stored address.
- **No outside access.** The Admin never opens an address, fetches a page or preview, or collects metadata; addresses are plain text, not links. The thumbnail is the member's OWN uploaded photo through the same signed, short-lived, per-owner read URL the apps use (`IItemImageStorage`, only blobs under `items/{member}/`). A web preview address (`PreviewImageUrl`) is only reported as "stored", never loaded. For that the CSP allows `img-src https://*.blob.core.windows.net` besides `'self' data:`.
- **Collections.** The member's own Collections are named; a Collection of another member the link was added to is shown only as "다른 회원의 컬렉션" (no name, no id). Deleted (trashed) Collections are not listed.
- **What Juple does not store.** There is no edit time, site name or description column on a link, so 수정 일시 always reads "기록 없음" (the API field `updatedAtUtc` is null; a time is never guessed), the site is the address's host, and the only free text is the memo. Adding them needs a migration and would not cover existing links.
- **Not offered.** Editing, deleting, restoring or moving a link; export. A member's links behind a Collection lock are shown to the Owner like any other (the lock protects against other people in the apps, not against the operator audit trail).

### Still not available

- **DAU / WAU / MAU before activity tracking started:** not backfilled, because there is no reliable source. The pages show the tracking start date (`docs/analytics.md`).
- **Country:** not collected, and raw IP addresses are never stored. The options and the recommendation are in `docs/analytics.md` "Country".

## Production infrastructure (`infra/azure/admin`)

`ca-juple-admin-prod` follows the user Web (`infra/azure/web`) and creates nothing else. It shares with the user Web:

- the Container Apps environment `cae-juple-prod`;
- the ACR;
- the identity `id-juple-prod`, which already has AcrPull;
- Log Analytics, through the environment.

A read-only `what-if` of `admin/prod.bicepparam` against `rg-juple-prod` shows one change: **Create `ca-juple-admin-prod`**. Every other resource is Ignore.

| Setting | Value | Why |
| --- | --- | --- |
| Ingress | external, target port 3000, `allowInsecure: false`, revisions `Single` | same as the user Web |
| Image | `{acr}/juple-admin@sha256:...` (digest only in Production) | `app/image-reference-guard.bicep` rejects a missing or malformed digest |
| CPU / memory | 0.25 vCPU / 0.5 GiB | the smallest Consumption pair; the app is a thin client-rendered UI |
| Replicas | min **0**, max **1** | operator-only traffic, so it costs nothing while idle (see "Cost" below) |
| Probes | liveness and readiness `GET /health` | `app/health/route.ts`: 200 `ok` from the Next.js process, with no sign-in, API call or configuration |
| Secrets | none | every env value is a public identifier |
| Custom domain | `admin.juple.co.kr`, certificate `mc-cae-juple-prod-admin-juple-co-k-2603` (bound 2026-10-19) | both literals in `admin/prod.bicepparam` (`bindCustomDomain = true`), because `ingress.customDomains` is replaced on every deployment |

### Runtime environment (7 values, all public configuration, none of them a secret)

| Variable | Production value | Source in `admin/prod.bicepparam` |
| --- | --- | --- |
| `JUPLE_ADMIN_API_BASE_URL` | `https://api.juple.co.kr` | literal |
| `JUPLE_ADMIN_ENTRA_AUTHORITY` | `https://juple.ciamlogin.com` | literal |
| `JUPLE_ADMIN_ENTRA_TENANT_ID` | `9cc10dba-a023-436b-a90b-181829718f38` | literal (the same tenant as the user Web) |
| `JUPLE_ADMIN_ENTRA_API_SCOPE` | `api://a61bc80e-2d14-4ff0-9fd7-bc6a63c8e2a0/access_as_user` | literal |
| `JUPLE_ADMIN_BASE_URL` | `https://admin.juple.co.kr` | literal |
| `JUPLE_ADMIN_ENTRA_CLIENT_ID` | the "Juple Admin Web (PROD)" SPA client id | deployer's shell: `JUPLE_ADMIN_ENTRA_CLIENT_ID`. **Not committed.** No default. |
| `JUPLE_ADMIN_BUILD_VERSION` | the commit the image was built from | deployer's shell: `JUPLE_ADMIN_PROD_BUILD_VERSION`. No default. |

- **Fail-fast in two places:**
  - A missing variable fails the parameter build (BCP427).
  - `admin/admin-config-guard.bicep` rejects the deployment during validation when any of these holds:
    - a URL is not `https://host`;
    - a tenant or client id is not a GUID;
    - the scope is not `api://…/access_as_user`;
    - Production points at localhost, `127.0.0.1`, a `dev.` host or `jupledev`;
    - `bindCustomDomain=true` lacks the domain or certificate, or `adminBaseUrl` is not `https://<that domain>`.
- **The app checks again:** in `next start` / the container, `lib/adminConfig.ts` accepts only https, no local host, GUID ids and the `access_as_user` scope. Otherwise it shows "관리자 웹 설정이 완료되지 않았습니다."
- **Future secrets:** a secret added later goes through a Container Apps secret / Key Vault reference, never a plain env value or bicepparam literal.

### API CORS

`app/prod.bicepparam` now reads:

```
authenticatedWebAllowedOrigins = ['https://juple.co.kr', 'https://admin.juple.co.kr']
```

- It is https only, with no wildcard, no localhost and no credentials.
- The Admin Web sends `Authorization: Bearer` and `Content-Type: application/json`, using GET, and PUT on the two inquiry actions. Both headers and methods are already in `AuthenticatedWebCors`. No cookie is involved (`credentials: 'omit'`).
- `AuthenticatedWebCorsTests` reads this line from the file and runs a real preflight evaluation:
  - the user Web and the Admin Web are allowed;
  - `https://evil.example`, `http://admin.juple.co.kr` and `https://admin.juple.co.kr.evil.example` are refused.
- A read-only `what-if` of the API with live values shows exactly one change: env `AuthenticatedWeb__AllowedOrigins__1 = https://admin.juple.co.kr`.
- The same file now also states `mobileAndroidLatestBuild = 31`, the value the live API serves. It used to say 26, so a redeploy would have lowered it. The minimum stays 24.

### Content-Security-Policy (per request, `proxy.ts`)

```
frame-ancestors 'none'; base-uri 'self'; object-src 'none'; form-action 'self';
connect-src 'self' https://api.juple.co.kr https://juple.ciamlogin.com https://9cc10dba-a023-436b-a90b-181829718f38.ciamlogin.com; img-src 'self' data: https://*.blob.core.windows.net
```

- `script-src` is not restricted, because Next's inline bootstrap needs nonces. There is no `*`.
- The `/auth/callback` bridge alone uses `frame-ancestors 'self'`.
- **Measured in headless Chrome against the production image:**
  - Starting sign-in fetches only `https://juple.ciamlogin.com/juple.onmicrosoft.com/v2.0/.well-known/openid-configuration`, then navigates to `https://juple.ciamlogin.com/<tenant>/oauth2/v2.0/authorize`.
  - No `login.microsoftonline.com` call is made (instance discovery is skipped because the authority is in `knownAuthorities`).
  - There were no CSP violations.
  - The token and logout endpoints in the discovery document are on `juple.ciamlogin.com` too.

### Cost

min 0 / max 1 at 0.25 vCPU / 0.5 GiB costs nothing while idle.

- **Cold start:** the first request after idle waits for the platform to scale from zero. The user Web measured up to ~29 s.
- **Impact:** an operator sees a slow first page. Sign-in itself is unaffected, because the redirect returns to a warm replica, and so are health probes.
- **If it bothers the operators:** set `minReplicas = 1`, about USD 6 a month, the same as the user Web.

## Production rollout (in this order)

The `InProgress` state is the constraint:

- an API revision older than migration `AddAdminUsersAuditLogAndInquiryProgress` cannot read an `InProgress` inquiry;
- a user Web older than `b0baf7e` drops it from the list.

So the migration comes first, then the API and the user Web. **No inquiry is set to 처리중 before both are fully rolled out.**

1. **PROD DB migration.** Use the existing reviewed procedure (`infra/azure/README.md` "EF Core migration 적용"):
   1. Open a temporary firewall rule.
   2. `SELECT` `__EFMigrationsHistory`.
   3. Generate the idempotent script, review it and apply it.
   4. Remove the rule.

   The migration is additive: the new `admin` schema, a nullable `UpdatedAtUtc`, and widened check constraints. The running API keeps working.
2. **API.** Build `juple-api` from the release commit, push it, record its digest, then deploy `app/prod.bicepparam`. This one deployment carries the new code **and** the Admin CORS origin. Do a `what-if` first.
3. **API healthy.** The new revision is Running, and `/health` and `/health/ready` return 200. Retire the old revision before anything is set to 처리중.
4. **User Web.** Deploy `juple-web` from the same release, with the 처리중 label.
5. **Web healthy.** Check `https://juple.co.kr` and the 고객센터 page.
6. **First Owner.** See "Bootstrap" below.
7. **Admin Container App, phase A.**
   1. Build and push `juple-admin` (see "Image").
   2. Set the variables: `JUPLE_ADMIN_ENTRA_CLIENT_ID`, `JUPLE_ADMIN_PROD_BUILD_VERSION`, `JUPLE_ADMIN_PROD_IMAGE_DIGEST`, `JUPLE_ADMIN_PROD_ACR_LOGIN_SERVER`, `JUPLE_ADMIN_PROD_CONTAINER_APPS_ENVIRONMENT_ID`, `JUPLE_ADMIN_PROD_MANAGED_IDENTITY_RESOURCE_ID`. In this phase `bindCustomDomain` was `false` (done 2026-10-19).
   3. Run `what-if`, then `az deployment group create -g rg-juple-prod --parameters infra/azure/admin/prod.bicepparam`.
   4. The outputs give `containerAppFqdn` and `customDomainVerificationId`.
   5. `https://<fqdn>/health` returns 200. Sign-in cannot work on the FQDN yet, because the redirect URI is `admin.juple.co.kr`.
8. **CORS.** Already live since step 2.
9. **DNS (Gabia, `ns.gabia.co.kr`), phase B:**
   - `CNAME admin` → the `containerAppFqdn` from step 7.
   - `TXT asuid.admin` → `customDomainVerificationId`. This is the environment's verification id, the same value `asuid` / `asuid.api` already carry.

   Check with `nslookup -type=CNAME admin.juple.co.kr` and `nslookup -type=TXT asuid.admin.juple.co.kr`.
10. **Certificate and binding, phase C.** This is a one-time step outside Bicep, the same as `juple.co.kr` and `api.juple.co.kr`:

    ```
    az containerapp hostname add  -g rg-juple-prod -n ca-juple-admin-prod --hostname admin.juple.co.kr
    az containerapp hostname bind -g rg-juple-prod -n ca-juple-admin-prod --hostname admin.juple.co.kr --environment cae-juple-prod --validation-method CNAME
    az containerapp env certificate list -g rg-juple-prod -n cae-juple-prod --managed-certificates-only -o table   # the new certificate's name
    ```

    Then write that certificate name and `bindCustomDomain = true` into `admin/prod.bicepparam` as literals (done 2026-10-19: `mc-cae-juple-prod-admin-juple-co-k-2603`). A `what-if` must then show `ingress.customDomains` unchanged.
11. **Admin login.** Open `https://admin.juple.co.kr` and sign in as the Owner.
12. **Owner check.** The Owner gets the dashboard, and `GET /api/v1/admin/me` returns 200 with role `Owner`.
13. **Non-admin check.** A non-admin Juple account sees only "관리자 권한이 없습니다." (403).
14. **Inquiry E2E.**
    1. Write a test inquiry in the app.
    2. Admin: 처리중. The app shows 처리중.
    3. Admin: answer. The app shows 답변완료 and the answer.
    4. The detail page's 처리 이력 shows both audit entries.

### Image

This follows the user Web's procedure: build locally, push, deploy by digest. There is no CI workflow (`.github/workflows` does not exist).

```
docker build -f apps/admin/Dockerfile -t <acr>.azurecr.io/juple-admin:admin-<commit>-prod-<yyyymmdd> apps/admin
az acr login --name <acr>
docker push <acr>.azurecr.io/juple-admin:admin-<commit>-prod-<yyyymmdd>
docker inspect --format '{{index .RepoDigests 0}}' <acr>.azurecr.io/juple-admin:admin-<commit>-prod-<yyyymmdd>   # -> JUPLE_ADMIN_PROD_IMAGE_DIGEST
```

- The build context is `apps/admin`. The image has no build-time configuration, so one image serves every environment.
- It runs as the non-root `node` user and is about 79 MB.

### Rollback

- **API:** redeploy the previous image digest with the same parameter file. Revisions are `Single`, so the previous revision cannot simply take traffic next to the new one. Do it **only if that image can read the current data.**
  - Once anything is `InProgress`, a revision older than the migration fails on those rows.
  - First set those inquiries back: an admin moves them to 접수. Or, as an operator, run `UPDATE support.SupportInquiries SET Status = N'Pending' WHERE Status = N'InProgress'`.
- **User Web:** redeploy the previous image. Under the same condition, it would hide `InProgress` inquiries.
- **Admin Web:** new and standalone. Deactivate its revision, scale it to 0, or remove the hostname binding and the DNS records. Nothing else depends on it.
  - Removing the Admin origin from `authenticatedWebAllowedOrigins` (an API redeploy) closes the browser path entirely.
  - The API's JupleAdmin policy stays the real barrier either way.
- **Database:** do **not** run the migration's `Down` in Production once admin data exists. It drops `admin.AdminUsers` and `admin.AdminAuditLogs`, including the audit history, and rewrites `InProgress`.
  - The migration is additive, so rolling back code never requires rolling back the schema. Leave it in place.

## Compatibility notes

- Older mobile builds show an `InProgress` inquiry as 접수. That is acceptable, and nothing breaks.
- The Entra SPA registration "Juple Admin Web (PROD)" is configured as follows:
  - redirect `https://admin.juple.co.kr/auth/callback`;
  - the API's `access_as_user` with admin consent, and Microsoft Graph removed;
  - implicit grant off, public client flows off, no secret;
  - the `JupleSignUpSignIn` user flow.

  Its client id goes only into `JUPLE_ADMIN_ENTRA_CLIENT_ID` at deployment.

## Operator cleanup of abandoned accounts

`--delete-accounts-by-operator --operator <Owner Juple ID> --ids <ID,ID,...>` is a one-shot mode of the API image (a temporary manual Container Apps Job with the API's settings; never an HTTP endpoint, no admin screen). It is separate from "existing member deletion" (email code) and is only for accounts the Owner has confirmed as abandoned, including ones that cannot sign in. It runs the normal deletion service, so trial memory, legal retention, Blob cleanup and Entra deletion follow the deployed build. Default is a dry run; `--execute --confirm-hash <hash>` runs exactly that plan. One blocked account stops the whole run: operator accounts, transfer destinations, a running transfer, a live paid subscription, other members' data in the account's Collections, or a missing trial memory. A sign-in of a retired tenant is reported (`retiredTenantSignInNotDeleted`) and left in that directory. Each deletion writes `account.operator_deletion.started` / `.completed` audit records under the named Owner; the Owner ID is an argument, so who may start the Job is controlled by Azure access. Use a build whose migrations are applied to the target database. Deletion cannot be undone.

**Google / Apple (Juple sign-in) accounts.** They are no longer refused outright, but an Owner can only remove one with a stated basis: `--provider-basis ownerConsent|operatorTestAccount|policyOrSafety` and a `--reason` of at least 20 characters (both are part of the plan hash and written to both audit records; a different basis or reason at `--execute` is refused). Without them the run stops with `providerAccountBasisRequired` / `providerAccountReasonRequired`; an account with only half of its sign-in (provider identity without the Juple-tenant identity or the reverse) stops with `providerIdentityInconsistent`. The Owner is attesting the basis - the command cannot verify consent, and an account having no content is never a basis by itself. Deletion is the same service as the member's own: Juple sessions and refresh tokens, the provider link and pending auth flows go in the account's transaction, the Apple refresh token is detached and queued for revocation (best effort at once, then the provider-token Job), and the trial ledger, legal records and store purchases are handled exactly as for the member's own deletion. Operator accounts, transfer destinations and live subscriptions stay protected. The dry run adds non-hashed `delete.info` lines (provider, created / last sign-in time, provider token count). `noSignInIdentity` means no sign-in of any kind is stored; a Google / Apple account has its sign-in in the Juple tenant (not a directory), so it no longer reports it.

Running it (PROD; `az login` on the production subscription):

1. Confirm the list of Juple IDs. Only those IDs are ever touched; at most 50 per run.
2. Pick the image: an API build from a commit whose migrations are **all** applied to the database (normally the image the API runs, once it contains this mode). The command stops with `databaseBehindBuild` otherwise. Do not use the one-off 2026-12-18 build (from before legal retention).
3. From `infra/azure/account-cleanup-job`, set `JUPLE_JOB_IMAGE=<registry>/juple-api@sha256:<digest>` and run `python run.py create`. The job takes the API's environment variables and Key Vault secret references; no secret value is read or written.
4. `python run.py run dry-run --operator <Owner> --ids <ID,ID> --reason "<why these accounts go and who approved it>"`. The reason (up to 200 characters, part of the confirmed plan) is written to every audit record of the run, with the ids of any store purchases that stay behind detached and the terms version the account had accepted. Read every `delete.account`, `delete.warning` and `delete.stop` line. Resolve or remove a blocked ID and dry-run again.
5. `python run.py run execute --operator <Owner> --ids <ID,ID> --reason "<same text>" --execute --confirm-hash <delete.planHash>`.
6. Verify: the accounts are gone, nothing but transfer history refers to their user ids, `users.PendingEntraIdentityDeletions` is empty, legal records exist for accounts that had complaints or purchases.
7. `python run.py delete`, and keep `runs.log` with the operation's evidence (ids and counts only; do not commit it).

A run that fails part way has deleted the accounts reported as `delete.done`; take them out of the list and dry-run again. The script was generalised from the one used on 2026-12-18 (image from a variable, delete action); the generalised copy was used for the second PROD run (2026-12-18, three accounts) and works as documented.

Paid records: a purchase is classified from the store, not guessed. App Store: the environment inside the stored, Apple-signed handle (`Sandbox` or `Production`). Google Play: `testPurchase` from `subscriptionsv2.get` - Google answers 410 for a subscription expired for a long time, then the renewal pattern in `billing.StoreEvents` decides (a monthly test subscription renews every few minutes). Real payment records are never deleted: the deletion detaches the purchase from the account and the retention Job purges it on its schedule.
