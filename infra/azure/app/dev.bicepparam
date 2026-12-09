// Dev-specific parameter values for ./main.bicep (the API Container App is otherwise
// environment-neutral - see main.bicep's own param descriptions, especially entraInstance/
// entraTenantId/entraClientId and customDomainName/managedCertificateName, both of which used to
// default to Dev-only values baked into the template itself). Mirrors ../web/dev.bicepparam's own
// structure and reasoning exactly - see that file's header comment for the fuller explanation of
// why some parameters are literals here and others use readEnvironmentVariable().
//
// This file must assign every parameter main.bicep declares without a default - `az bicep
// build-params`/`az deployment group create` reject a .bicepparam file that leaves any of them
// unassigned (error BCP258), and Azure CLI additionally only accepts a single `--parameters`
// argument once a .bicepparam file is one of them - so, unlike ../README.md's older app/job/
// blob-cleanup-job examples (written before this file existed), a second `--parameters
// key=value` cannot be layered on top of this file to fill in the rest. That includes the three
// @secure() parameters below (sqlConnectionString, publicCollectionCursorEncryptionKey,
// collectionUnlockGrantEncryptionKey, collectionSharePasswordEncryptionKey) - there is
// no other slot left to supply them in once a .bicepparam file is used, so they use
// readEnvironmentVariable() exactly like every other live/per-deployment value here. This does not
// change how secret they are: the actual value still never appears in this committed file, only
// the name of an environment variable the deployer sets transiently in their own shell right
// before running the deployment - the same "never in a checked-in parameter file" rule
// main.bicep's own @secure() param descriptions already state, just routed through
// readEnvironmentVariable() instead of a now-impossible second `--parameters key=value`.
//
// Three different kinds of values below:
//   - A fixed fact about the Dev environment itself (containerAppsEnvironmentName, the Entra Dev
//     tenant's own public identifiers, PublicWeb's already-bound Dev domain) - a literal value,
//     safe to commit, confirmed against the actual live ca-juple-api-dev Container App
//     (`az containerapp show`) rather than assumed.
//   - Deliberately empty (customDomainName/managedCertificateName) - ca-juple-api-dev has no
//     custom domain bound yet (confirmed via `az containerapp hostname list` returning `[]`),
//     unlike ../web/dev.bicepparam's Web counterpart. Leave both empty together until one is
//     actually bound - see main.bicep's own hasCustomDomain.
//   - A live Azure-generated identifier or a genuinely per-deployment/secret value - never a
//     literal here (guessing one would be exactly the kind of fabricated value
//     ../../../CLAUDE.md prohibits) - via readEnvironmentVariable(), same as
//     ../web/dev.bicepparam's own acrLoginServer/containerAppsEnvironmentId/
//     managedIdentityResourceId/imageTag/apiBaseUrl:
//
//   $env:JUPLE_APP_ACR_LOGIN_SERVER = $foundation.acrLoginServer.value
//   $env:JUPLE_APP_CONTAINER_APPS_ENVIRONMENT_ID = $foundation.containerAppsEnvironmentId.value
//   $env:JUPLE_APP_MANAGED_IDENTITY_RESOURCE_ID = $foundation.managedIdentityResourceId.value
//   $env:JUPLE_APP_MANAGED_IDENTITY_CLIENT_ID = $foundation.managedIdentityClientId.value
//   $env:JUPLE_APP_STORAGE_BLOB_SERVICE_URI = $foundation.storageBlobServiceUri.value
//   $env:JUPLE_APP_IMAGE_TAG = '<already-pushed tag>'
//   $env:JUPLE_APP_SQL_CONNECTION_STRING = '<full ASP.NET Core SQL connection string>'
//   $env:JUPLE_APP_PUBLIC_COLLECTION_CURSOR_ENCRYPTION_KEY = '<existing Base64 32-byte key - the
//     SAME value already live, never a freshly generated one; see main.bicep's own param
//     description on why rotating it disrupts in-flight pagination cursors>'
//   $env:JUPLE_APP_COLLECTION_UNLOCK_GRANT_ENCRYPTION_KEY = '<the SAME Base64 32-byte key already
//     live on ca-juple-api-dev (secret collection-unlock-grant-key) - its own value, never the
//     cursor key; see main.bicep's own param description>'
//   $env:JUPLE_APP_COLLECTION_SHARE_PASSWORD_ENCRYPTION_KEY = '<the SAME Base64 32-byte key already
//     live on ca-juple-api-dev (secret collection-share-password-key) - NEVER a freshly generated
//     one: existing share passwords are sealed with it and a different key makes them unreadable to
//     their Owners (see main.bicep's own param description and ../README.md)>'
//   az deployment group create --resource-group <rg> --parameters infra/azure/app/dev.bicepparam
using 'main.bicep'

// The Dev environment was torn down on 2026-12-09 (cost reduction; docs/dev-environment-teardown.md). These parameters are kept so it can be
// rebuilt, but rebuilding recreates paid resources, so the deployment refuses to compile unless the operator explicitly confirms by setting
// JUPLE_CONFIRM_DEV_REBUILD=dev (the value IS the environment name). Never set it in a shared shell profile or in CI.
param environmentName = readEnvironmentVariable('JUPLE_CONFIRM_DEV_REBUILD')

// Matches ../README.md's Naming table pattern `cae-juple-{environmentName}` - a deterministic
// name, not a generated identifier, so stating it here is not a guess.
param containerAppsEnvironmentName = 'cae-juple-dev'

// ca-juple-api-dev has no custom domain bound today - confirmed via
// `az containerapp hostname list --name ca-juple-api-dev` returning `[]`. Leave both empty
// together (see main.bicep's own hasCustomDomain) until api.juple.co.kr's Dev-equivalent, if one
// is ever bound here, is actually verified and live - never guess a name in advance.
param customDomainName = ''
param managedCertificateName = ''

// The Dev Entra External ID tenant's own public OAuth identifiers - confirmed live on
// ca-juple-api-dev via `az containerapp show` (Authentication__EntraExternalId__* env vars), not
// assumed. Not secrets (already committed as such in
// backend/src/Juple.Api/appsettings.Development.json).
param entraInstance = 'https://jupledev.ciamlogin.com/'
param entraTenantId = 'd2e79a05-cf5f-43ab-86d2-717e025a74b1'
param entraClientId = '14bcc3b7-7b37-4051-9e40-63cc2a5ffc8b'
// entraRequiredScope is left unassigned here - main.bicep's own default ('access_as_user') already
// matches Dev's live value (confirmed via the same `az containerapp show`), and that parameter
// keeps a default in main.bicep itself since it is not tenant-specific (see its own description).

// Overrides main.bicep's own scale-to-zero default (minReplicas=0) - confirmed empirically that a
// cold start from zero replicas takes over 30s (a direct `Invoke-WebRequest` to /health measured
// ~31s), well past Mobile's single-attempt 15s request timeout (see
// apps/mobile/src/api/apiClient.ts's DEFAULT_API_TIMEOUT_MS) - this was the actual root cause of a
// reproducible "backendUnavailable" error on the very first app launch after the Dev API had been
// idle long enough to scale to zero, with an immediate second launch (hitting the now-warm
// container) always succeeding. Dogfood specifically needs the Dev API to behave reliably for
// real, unattended usage on a phone with no PC/Metro to work around this - so, unlike a pure
// cost-minimized Dev posture, this trades the scale-to-zero savings for that reliability. maxReplicas/
// containerCpu/containerMemory are left at main.bicep's own Dev defaults - only the cold-start
// behavior itself was the problem, not throughput or per-replica sizing.
param minReplicas = 1

// Dev diagnostics: one structured timing line per request (route template / status / elapsed / SQL totals) in the Container App console
// log -> Log Analytics, and only warnings and errors from the IdentityModel token-validation chatter. Production does not set these.
param requestTimingEnabled = true
// Start-up warm-up (measured on Dev 2026-10-13: the first signed-in traffic after a start took 9-12 s - authentication metadata,
// EF model / first query translation, new SQL connections - and the first Home after it still 0.6-1.1 s per query shape). Prepared
// before readiness; /health/ready gates traffic. Production does not set these (its Readiness probe stays on /health).
param startupWarmupEnabled = true
param startupWarmupConnectionPoolSize = 4
param startupWarmupTimeoutSeconds = 45
param readinessProbePath = '/health/ready'
param requestTimingSlowThresholdMs = 500
param identityModelLogLevel = 'Warning'
// Everyday Dev log volume (cost review 2026-10-14: EF's per-command Information log was ~94% of the API's Log Analytics ingest). Only
// slow requests (>= 500 ms, Warning) are kept from the timing log; failed SQL commands still log as errors. While investigating
// performance, set requestTimingLogLevel = 'Information' (every request) and, if the SQL text is needed, efCommandLogLevel = 'Information'.
param efCommandLogLevel = 'Warning'
param requestTimingLogLevel = 'Warning'

// The Public Web Viewer origin CollectionsController composes every share URL against - confirmed
// live via `az containerapp show` (PublicWeb__BaseUrl). A fixed fact about Dev today (the same
// already-bound, already-verified domain literal ../web/dev.bicepparam's own customDomainName
// commits), not a value that changes on an ordinary redeploy the way imageTag does.
param publicWebBaseUrl = 'https://dev.juple.co.kr'

// Browser origins of the signed-in Web app allowed to call the Dev API (AuthenticatedWeb:AllowedOrigins): the deployed Dev Web
// (https://dev.juple.co.kr, ../web/dev.bicepparam's signedInWeb* values) and the local Web dev server - both sign in with Dev Entra and
// see the same Dev data as the Dev/dogfood mobile app.
param authenticatedWebAllowedOrigins = ['http://localhost:3000', 'https://dev.juple.co.kr']

// Live Foundation/deploy-time values and secrets - see the file header comment above. Set the
// matching environment variable in the deploying shell before running `az deployment group
// create` with this file; never hardcode a real value on these lines.
param acrLoginServer = readEnvironmentVariable('JUPLE_APP_ACR_LOGIN_SERVER')
param containerAppsEnvironmentId = readEnvironmentVariable('JUPLE_APP_CONTAINER_APPS_ENVIRONMENT_ID')
param managedIdentityResourceId = readEnvironmentVariable('JUPLE_APP_MANAGED_IDENTITY_RESOURCE_ID')
param managedIdentityClientId = readEnvironmentVariable('JUPLE_APP_MANAGED_IDENTITY_CLIENT_ID')
param storageBlobServiceUri = readEnvironmentVariable('JUPLE_APP_STORAGE_BLOB_SERVICE_URI')
// Exactly one of the two (main.bicep's image-reference guard): a pushed tag, or - to pin the exact image - its digest
// ("sha256:" + 64 hex). Leave the other variable unset.
param imageTag = readEnvironmentVariable('JUPLE_APP_IMAGE_TAG', '')
param imageDigest = readEnvironmentVariable('JUPLE_APP_IMAGE_DIGEST', '')
param sqlConnectionString = readEnvironmentVariable('JUPLE_APP_SQL_CONNECTION_STRING')
param publicCollectionCursorEncryptionKey = readEnvironmentVariable('JUPLE_APP_PUBLIC_COLLECTION_CURSOR_ENCRYPTION_KEY')
param collectionUnlockGrantEncryptionKey = readEnvironmentVariable('JUPLE_APP_COLLECTION_UNLOCK_GRANT_ENCRYPTION_KEY')
param collectionSharePasswordEncryptionKey = readEnvironmentVariable('JUPLE_APP_COLLECTION_SHARE_PASSWORD_ENCRYPTION_KEY')

// -----------------------------------------------------------------------------------------------
// Settings that were live on ca-juple-api-dev (confirmed read-only with `az containerapp show`, env
// var names and non-secret values only) but missing from this file and main.bicep - which meant the
// next Bicep redeploy of the Dev API would have silently dropped them. They are literals for the same
// reason as the Entra values above: fixed, non-secret facts about Dev, and no new environment
// variable is required, so the existing Dev deploy workflow is unchanged.
// -----------------------------------------------------------------------------------------------

// Mobile update policy: Android LatestBuild is 17 live; no MinimumSupportedBuild and no StoreUrl were
// set (0 / empty = nothing forced). NOTE: apps/mobile's current versionCode is 21, so Dev's "latest"
// is behind the code - left as it is live; changing it is a release decision, not an IaC fix.
param mobileAndroidLatestBuild = 17
param mobileAndroidMinimumSupportedBuild = 0

// Google Play billing, as live on Dev (the secret values are Key Vault references through id-juple-dev;
// only the Key Vault URI and secret NAMES - main.bicep's defaults - are here).
param googleBillingEnabled = true
param googleProductId = 'juple_monthly'
param googleBasePlanId = 'monthly'
param googlePubSubAudience = 'https://ca-juple-api-dev.proudfield-673db2f2.koreacentral.azurecontainerapps.io/api/v1/billing/google/rtdn'
param googlePushServiceAccountEmail = 'juple-rtdn-push-dev@juple-9fa62.iam.gserviceaccount.com'
param billingKeyVaultUri = 'https://kv-juple-dev-lg4zigc62h2.vault.azure.net/'
param serviceBusNamespaceFqdn = 'sb-juple-dev-lg4zigc62h2qg.servicebus.windows.net'
param billingEventsServiceBusNamespace = 'sb-juple-dev-lg4zigc62h2qg.servicebus.windows.net'
// billingProgramEnabled stays at main.bicep's default (false) - live Dev has no Billing__ProgramEnabled.

// Entra sign-in account deletion (docs/auth-session-lifecycle.md): the Dev External ID tenant and the Dev deletion app registration are
// public identifiers; its client secret is NOT a literal - set JUPLE_APP_ENTRA_DELETION_CLIENT_SECRET in the deploying shell (it exists
// only as a Container Apps secret; an empty value fails the deployment's secret validation rather than blanking the live one silently).
// Terms consent (main.bicep has no default on purpose). Dev enforces it: every Dev build that writes content shows the Terms.
param termsEnforceAcceptance = true
param termsCurrentVersion = '2026-10-25'

param entraAccountDeletionEnabled = true
param entraAccountDeletionTenantId = 'd2e79a05-cf5f-43ab-86d2-717e025a74b1'
param entraAccountDeletionClientId = '0006055e-a22e-43da-b6c4-28995e2ae5f5'
param entraAccountDeletionClientSecret = readEnvironmentVariable('JUPLE_APP_ENTRA_DELETION_CLIENT_SECRET', '')
