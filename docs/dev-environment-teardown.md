# Dev environment teardown (2026-12-09)

Cost reduction: the Azure **Dev** environment (`rg-juple-dev`) was deleted except for what is listed under "Kept". PROD (`rg-juple-prod`) was not
touched apart from the three approved schedule/replica changes below.

## What was deleted

SQL server `sql-juple-dev-*` and database `Juple`, Container Registry, the four Container Apps (api, web, notify-worker, billing-worker), the four
Container Apps Jobs (push-dispatch, blob-cleanup, billing-reconcile, ig-metadata-retry), the Container Apps environment (with its managed
certificate for `dev.juple.co.kr`), Service Bus, Log Analytics workspace, and the three dev managed identities.

## Kept

- Key Vault `kv-juple-dev-*` and Storage account `stjupledev*` (including the private container `sql-backups`).
- Dev Entra tenant / app registrations, source code, every `dev.bicepparam` and the deployment scripts.

## Consequences

- `debug` / `dogfood` / `playInternal` Android builds talk to `dev.juple.co.kr` (`apps/mobile/src/api/apiConfig.ts`, `metro.dogfood.config.js`).
  They **cannot sign in or load data** until Dev is rebuilt. `release` builds use PROD and are unaffected. Google Play Billing tests through the
  `playInternal` build are not possible while Dev is down.
- Outside Azure: the Dev DNS records and the Dev Google Pub/Sub resources were removed manually on 2026-12-09; see "External cleanup" and "External verification".

## External cleanup (manual, outside Azure)

> Done 2026-12-09 by the operator (steps below kept as the record of what was removed and how Dev was told apart from PROD).

**DNS (Gabia, zone `juple.co.kr`) - delete exactly these two records:**

| Type | Name | Value | Why it is Dev |
| --- | --- | --- | --- |
| CNAME | `dev` | `ca-juple-web-dev.proudfield-673db2f2.koreacentral.azurecontainerapps.io` | host and target contain `dev`; that Container App no longer exists (a dangling CNAME can be taken over, so remove it soon) |
| TXT | `asuid.dev` | environment verification id | only the name `asuid.dev` identifies it |

Do **not** touch `A @`, `CNAME api` / `admin` (targets `ca-juple-api-prod` / `ca-juple-admin-prod` on `blacksky-a17d32ea...`), `TXT asuid`, `TXT asuid.api`, `TXT asuid.admin`, nor MX/other records. The TXT values of `asuid.dev` and `asuid` are currently identical, so identify by NAME, never by value.
After deletion: `nslookup -type=CNAME dev.juple.co.kr` and `nslookup -type=TXT asuid.dev.juple.co.kr` must return NXDOMAIN, and `nslookup -type=CNAME api.juple.co.kr` / `admin.juple.co.kr` and `https://juple.co.kr` must be unchanged.

**Google Cloud Pub/Sub (Dev RTDN push subscription):**

- Project: `juple-9fa62` (the Dev Firebase/Google Cloud project). PROD is `juple-production`.
- Push endpoint to look for: `https://ca-juple-api-dev.proudfield-673db2f2.koreacentral.azurecontainerapps.io/api/v1/billing/google/rtdn`
- OIDC service account on that subscription: `juple-rtdn-push-dev@juple-9fa62.iam.gserviceaccount.com`
- The topic and subscription NAMES are not recorded in this repository (only the placeholder `juple-play-rtdn` in `google-play-billing-setup.md`); read them in Console > Pub/Sub > Subscriptions of project `juple-9fa62` - the right one is the push subscription with the endpoint above.
- PROD (do not change): push endpoint `https://api.juple.co.kr/api/v1/billing/google/rtdn`, service account `juple-rtdn-push@juple-production.iam.gserviceaccount.com`.
- Recommended order: first delete the Dev **subscription** (it only delivers into a host that no longer exists and will fail and retry until it expires). Keep or delete the Dev topic afterwards; if Play Console's Dev RTDN setting points at that topic, change that only together with the topic.
- After deletion: the subscription list of `juple-9fa62` has no push endpoint on `azurecontainerapps.io`; PROD billing notifications (project `juple-production`) are unaffected and still reach `api.juple.co.kr`.

## External verification (2026-12-09)

Reported by the operator (not independently verifiable from Azure): Gabia records `CNAME dev` and `TXT asuid.dev` deleted; Pub/Sub topics and subscriptions in `juple-9fa62` are empty; the PROD subscription `juple-google-play-rtdn-push-prod` (topic `projects/juple-production/topics/juple-google-play-rtdn-prod`, endpoint `https://api.juple.co.kr/api/v1/billing/google/rtdn`, service account `juple-rtdn-push@juple-production.iam.gserviceaccount.com`) is active; Play Console RTDN topic equals the PROD topic.

Checked from here:

- **DNS:** `dev.juple.co.kr` CNAME and `asuid.dev.juple.co.kr` TXT return NXDOMAIN (resolver 8.8.8.8). `https://dev.juple.co.kr` does not connect. `juple.co.kr`, `api.juple.co.kr` and `admin.juple.co.kr` resolve and serve valid HTTPS (certificate verifies; `/` returns 200 / 404 (the API has no route at `/`; `/api/v1/app-update/android` returns 200) / 200).
- **Play Console test notification (14:14:57 UTC):** PROD API log `billing.rtdn.ingested EventId=29 IsNew=True EventType=test`. An event is stored only after the Pub/Sub OIDC token (signature, audience, push service account) is verified, so authentication succeeded. The API's request metric shows one `200` in that minute (the only request then; attributed by timing, the access log itself is not kept). The billing worker then logged `billing.rtdn.processed EventId=29 Result=Ignored` (2 s later).
- **No data change:** during processing the only table touched was `billing.StoreEvents` (the event's own `ProcessedAtUtc` / `Result`); no `StorePurchases`, entitlement or user table was read or written in that window. The previous real events (EventId 21-28, 2026-11-27/28) are unchanged in kind. No row-level before/after comparison of PROD data was made (no DB access was used).
- The same request logged an Entra-scheme JWT message `IDX40003` (no `tid` claim) because the Google token is not an Entra token; the request was still accepted and ingested, so it is noise from the default scheme, not a rejection.

Not verified: a real purchase / renewal notification end to end after Dev removal (only the Play Console test message was exercised).

## Dev database backup

`sql-backups/juple-dev-20261209.bacpac` in the dev Storage account (private; public access disabled; shared-key access disabled, so access needs
Entra RBAC such as *Storage Blob Data Reader*). It was exported with `sqlpackage` 162.1.172 and test-restored into a local SQL Server (LocalDB);
the restored copy had the same 42 tables / 884 rows as the source. It contains Dev data only.

Restore (after Dev SQL is rebuilt with `infra/azure/foundation/dev.bicepparam`):

```powershell
az storage blob download --account-name <stjupledev...> -c sql-backups -n juple-dev-20261209.bacpac --file juple-dev.bacpac --auth-mode login
$tok = az account get-access-token --resource https://database.windows.net/ --query accessToken -o tsv
sqlpackage /Action:Import /SourceFile:juple-dev.bacpac /TargetServerName:<new-sql-server>.database.windows.net /TargetDatabaseName:Juple /AccessToken:$tok
```

The importing identity must be the SQL server's Entra administrator and its client IP must be allowed by the server firewall.

## Rebuilding Dev

Every `infra/azure/*/dev.bicepparam` now requires `JUPLE_CONFIRM_DEV_REBUILD=dev` (the value is the environment name); without it the parameters
file does not compile (BCP427). Rebuilding recreates paid resources (SQL, ACR, Container Apps environment, Service Bus, Log Analytics).
Follow `infra/azure/README.md`; push images again (the Dev ACR and its images are gone).

## PROD cost changes made at the same time

| Item | Before | After |
| --- | --- | --- |
| `caj-juple-push-dispatch-prod` (recovery sweep; the fast path is the notification worker) | every minute | every 5 minutes |
| `ca-juple-admin-prod` min replicas | 1 | 0 (max replicas and size unchanged; first request after idle has a cold start) |
| `caj-juple-blob-cleanup-prod` (also retries Entra account deletion) | every 5 minutes | every 30 minutes |
| Alert `alert-juple-prod-job-failures` | 3 failures per job in 30 min | 1-hour window, per-job tolerance: blob-cleanup / retention / azure-cost-sync 1, billing-reconcile 2, push-dispatch and others 3 |

Roll back by restoring the previous values (Bicep: `job/prod.bicepparam` remove `cronExpression`, `blob-cleanup-job/prod.bicepparam` `*/5`,
`admin/prod.bicepparam` `minReplicas = 1`; live: `az containerapp job update --cron-expression` / `az containerapp update --min-replicas`).
