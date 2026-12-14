// Production parameter values for ./main.bicep - see ./dev.bicepparam's own header comment for the
// full explanation of why some parameters are literals and others use readEnvironmentVariable().
// Production Foundation/App do not exist in Azure yet (see ../README.md) - this file exists so the
// eventual first Production deployment has a ready, environment-neutral parameter source to use,
// not because a deployment is imminent. No Azure mutation happens from this file merely existing.
//
// IMPORTANT: unlike dev.bicepparam, several values below genuinely do not exist yet - the
// Production Entra External ID tenant/App Registration has not been created, and no image has
// been pushed to a Production ACR because no Production ACR exists. These use
// readEnvironmentVariable() the same as any other live/per-deployment value (see dev.bicepparam),
// which is exactly what makes this fail closed: deploying this file today, before those things
// exist, fails immediately with a clear BCP427 "environment variable not set" error - it can never
// silently deploy with a blank, guessed, or Dev-borrowed value. Nothing here is a placeholder or a
// fabricated value (see ../../../CLAUDE.md's own rule against guessing product/config facts).
using 'main.bicep'

param environmentName = 'prod'

// Matches ../README.md's Naming table pattern `cae-juple-{environmentName}` - a deterministic name
// derived from the naming convention itself, not a guess about a resource that does not exist yet.
param containerAppsEnvironmentName = 'cae-juple-prod'

// No Production custom domain is bound yet - both stay empty together (see main.bicep's own
// hasCustomDomain) until api.juple.co.kr (the documented canonical Production API domain - see
// ../README.md) is actually verified and bound via `az containerapp hostname add`/`bind`, exactly
// the same one-time CLI step ../web/dev.bicepparam's own customDomainName documents for Dev. Once
// that happens, replace these two lines with the real values - never guess a Managed Certificate
// name in advance.
param customDomainName = 'api.juple.co.kr'
param managedCertificateName = 'mc-cae-juple-prod-api-juple-co-kr-5548'

// The Production Entra External ID tenant does not exist yet - no literal to commit, unlike
// dev.bicepparam's own (already-live) Dev tenant values. readEnvironmentVariable() makes a
// deployment attempt before this tenant/App Registration exists fail closed with a clear error
// rather than silently falling back to Dev's tenant (see main.bicep's own entraInstance
// description for the incident class this whole file exists to prevent) or deploying with an
// empty/wrong value.
param entraInstance = readEnvironmentVariable('JUPLE_APP_PROD_ENTRA_INSTANCE')
param entraTenantId = readEnvironmentVariable('JUPLE_APP_PROD_ENTRA_TENANT_ID')
param entraClientId = readEnvironmentVariable('JUPLE_APP_PROD_ENTRA_CLIENT_ID')
// entraRequiredScope is left unassigned here too - main.bicep's own default ('access_as_user')
// applies unless Production's actual App Registration exposes a differently-named scope, in which
// case add an explicit override here once that is known (see main.bicep's own description).

// (superseded - see the explicit publicWebBaseUrl at the end of this file.) publicWebBaseUrl was
// deliberately left unassigned - main.bicep's own "" default applies (a safe
// no-op: CORS allows no origins, share URLs compose against an empty origin). juple.co.kr (the
// documented canonical Production Web domain - see ../README.md) is not bound to
// ca-juple-web-prod yet. Add `param publicWebBaseUrl = 'https://juple.co.kr'` here only once that
// binding is actually verified and live - the same order Dev itself followed (bind Web's domain
// first, update the API's publicWebBaseUrl only after - see ../README.md's "Web custom domain"
// deployment order), never set in advance of the real binding.

// Confirmed initial Production scale/sizing decision (see ../README.md's "Production SKU/scale"
// section for the full reasoning) - a fixed fact about how Production is meant to run, not a
// live-generated or per-deployment value, so a literal here is safe to commit (same category as
// containerAppsEnvironmentName above). Unlike Dev's scale-to-zero posture (main.bicep's own
// defaults: minReplicas=0, maxReplicas=1, 0.25 vCPU/0.5Gi), Production keeps one instance always
// warm (no cold start on a real user's first request) with burst headroom, and doubles per-replica
// sizing since minReplicas=1 means this allocation is now a genuine 24/7 commitment, not a
// scale-to-zero convenience.
param minReplicas = 1
param maxReplicas = 3
param containerCpu = '0.5'
param containerMemory = '1Gi'

// Live Foundation/deploy-time values and secrets - none of these exist yet either (no Production
// Foundation has been deployed - see ../README.md). Set the matching environment variable in the
// deploying shell before running `az deployment group create` with this file; never hardcode a
// real value on these lines, and never reuse a Dev value here.
param acrLoginServer = readEnvironmentVariable('JUPLE_APP_PROD_ACR_LOGIN_SERVER')
param containerAppsEnvironmentId = readEnvironmentVariable('JUPLE_APP_PROD_CONTAINER_APPS_ENVIRONMENT_ID')
param managedIdentityResourceId = readEnvironmentVariable('JUPLE_APP_PROD_MANAGED_IDENTITY_RESOURCE_ID')
param managedIdentityClientId = readEnvironmentVariable('JUPLE_APP_PROD_MANAGED_IDENTITY_CLIENT_ID')
param storageBlobServiceUri = readEnvironmentVariable('JUPLE_APP_PROD_STORAGE_BLOB_SERVICE_URI')
// Production deploys an IMMUTABLE digest (sha256:<64 hex>), never a tag: the digest of the image that was built
// from a known commit, inspected and pushed. No tag is passed at all.
param imageDigest = readEnvironmentVariable('JUPLE_APP_PROD_IMAGE_DIGEST')
// The SQL RUNTIME connection string is a Key Vault reference (secret sql-runtime-connection-string in the
// Production vault, built for the contained database user juple_runtime - never the administrator), resolved
// through this workload's managed identity. The deployer never reads or passes it: there is no environment
// variable for it, and a value supplied anyway is refused during validation
// (../app/sql-connection-source-guard.bicep). The administrator credential (jupleadmin, Key Vault secret
// sql-admin-password) is for migrations and operations only and has no path into a Production workload.
param sqlConnectionStringFromKeyVault = true
// The API's own cryptographic keys (public collection cursor, collection unlock grant, collection share
// password) are Key Vault references resolved at runtime through the API's managed identity
// (managedIdentityResourceId above, role Key Vault Secrets User on the vault). The deployer never reads or
// passes a key value: there is no environment variable for them, and a value supplied anyway is refused
// during validation (api-key-source-guard.bicep). The vault URI comes from billingKeyVaultUri below; the
// secret names are main.bicep's defaults (public-collection-cursor-key, collection-unlock-grant-key,
// collection-share-password-key), which are the names of the Production vault's secrets. This is a literal
// on purpose, not an environment variable: Production has no "plaintext" mode to fall back to.
// Production's keys were generated once for Production and are never Dev's; the share-password key in
// particular is not rotatable (see ../README.md "Collection share password key").
param apiKeysFromKeyVault = true

// -----------------------------------------------------------------------------------------------
// Google Play billing (R39-B) - explicit, never silently off. main.bicep's own default is false (it is
// shared with environments that do not run billing), so Production states it here and has NO default:
// JUPLE_APP_PROD_GOOGLE_BILLING_ENABLED must be 'true' or 'false' ('false' is a conscious "API without
// billing", e.g. the first deployment before Play Console/Key Vault are ready). With 'true', an empty
// product / plan / audience / push service account / Key Vault URI / Service Bus value stops the
// deployment during validation (billing-settings-guard.bicep), and the API itself refuses to start on
// an incomplete billing configuration. None of these values is a secret; the secret VALUES are Key
// Vault secrets referenced by name through the API's managed identity (see main.bicep) - this file
// never carries one.
// -----------------------------------------------------------------------------------------------
param googleBillingEnabled = bool(readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_BILLING_ENABLED'))
// The four Google values below may stay empty ONLY while billing is explicitly off: when googleBillingEnabled is
// true an empty one stops the deployment during validation (billing-settings-guard.bicep) and the API itself
// refuses to start. They are not placeholders - an empty value means "no Play product configured yet".
param googleProductId = readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_PRODUCT_ID', '')
param googleBasePlanId = readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_BASE_PLAN_ID', '')
param googleBasePlanIds = json(readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_BASE_PLAN_IDS', '[]'))
// The exact RTDN webhook URL the Production Pub/Sub push subscription is configured with
// (https://api.juple.co.kr/api/v1/billing/google/rtdn once that domain is bound) and the push
// subscription's service account e-mail.
param googlePubSubAudience = readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_PUBSUB_AUDIENCE', '')
param googlePushServiceAccountEmail = readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_PUSH_SERVICE_ACCOUNT_EMAIL', '')
// Foundation's billing.bicep output "keyVaultUri" (trailing slash).
param billingKeyVaultUri = readEnvironmentVariable('JUPLE_APP_PROD_BILLING_KEY_VAULT_URI')
// Foundation output "serviceBusNamespaceFqdn": the notification fast path (NotificationPipeline__ServiceBusNamespace)
// and the billing-events wake-up (Billing__Events__ServiceBusNamespace) use the same namespace.
param serviceBusNamespaceFqdn = readEnvironmentVariable('JUPLE_APP_PROD_SERVICE_BUS_NAMESPACE_FQDN')
param billingEventsServiceBusNamespace = readEnvironmentVariable('JUPLE_APP_PROD_SERVICE_BUS_NAMESPACE_FQDN')

// The subscription program (trial + enforcement) has been ON since 2026-11-27. These are literals so a redeploy can neither
// switch it off nor move its start (every account's trial window is computed from that instant). The trial hash key is the
// existing Key Vault secret trial-identity-hash-key - never generate a new one.
param billingProgramEnabled = true
param billingProgramStartAtUtc = '2026-11-27T01:00:07Z'
// The App Review / internal preview account (internal Juple user id).
param billingPurchasePreviewUserIds = [38]

// Apple App Store billing - ON in Production (the live settings). The product ids, issuer and key id are public identifiers;
// the private key and the two handle keys are Key Vault secrets referenced by name (main.bicep's default names).
param appleBillingEnabled = true
param appleBundleId = 'com.juple.app'
param appleProductIds = ['com.juple.app.membership.monthly', 'com.juple.app.membership.yearly']
param appleIssuerId = 'cb27bb31-c1c8-4d08-bb15-09d9d2c1e257'
param appleKeyId = '49R7C6LZYM'
param appleAcceptSandbox = true

// Terms consent (main.bicep has no default on purpose). Production ENFORCES the 2026-11-27 terms (in force since that day).
// Raising the version asks everyone to agree again - change it only together with the published terms.
param termsEnforceAcceptance = true
param termsCurrentVersion = '2026-11-27'

// Juple's own Google / Apple sign-in (docs/juple-sign-in.md): OFF. Enabling is a separate, approved step - first the
// AddJupleSocialSignIn migration and the Key Vault secrets (main.bicep names them), then this flag together with the public ids:
// jupleSignInGoogleClientId, jupleSignInAppleServicesId, jupleSignInAppleKeyId (public identifiers, registered below; inert while
// the mode is Disabled). Secret values never go into this file.
param jupleSignInMode = 'Disabled'
// 'Pilot' admits only these; keys come from the refusal page of the tester's own sign-in (docs/juple-sign-in.md, Pilot mode).
param jupleSignInPilotSubjects = []
param jupleSignInIssuer = 'https://api.juple.co.kr/'
param jupleSignInGoogleClientId = '112483990517-sv935f08j7hrlb3gbrmudh811uqr3grq.apps.googleusercontent.com'
param jupleSignInAppleServicesId = 'com.juple.app.signin'
param jupleSignInAppleTeamId = '3N2K257SW3'
// The Sign in with Apple key, not the billing key (appleKeyId above).
param jupleSignInAppleKeyId = 'PUF553L3HG'
param jupleSignInWebRedirectUris = ['https://juple.co.kr/auth/juple/callback']
param jupleSignInAndroidRedirectUris = ['com.juple.app.auth://oauthredirect']
param jupleSignInIosRedirectUris = ['com.juple.app.auth://oauthredirect']
param jupleSignInTrustForwardedClientIp = true

// Entra sign-in account deletion (docs/account-deletion-entra.md) - ON since the Production activation round (2026-10-15):
// app registration "Juple Account Deletion" in the Production External ID tenant (Graph application permission User.ReadWrite.All,
// admin-consented), its 180-day client secret (keyId 38f037fc-..., ends 2027-04-13T05:16:49Z - rotate before, see the runbook) stored ONLY
// in Key Vault as entra-account-deletion-client-secret (vault exp set to the same instant) and read through the Managed Identity.
// This API and the blob-cleanup Job are enabled together (the Job first); apiKeysFromKeyVault above makes it a Key Vault reference. The secret value never goes through a parameter.
param entraAccountDeletionEnabled = true
param entraAccountDeletionTenantId = '9cc10dba-a023-436b-a90b-181829718f38'
param entraAccountDeletionClientId = '90d45800-2f56-4920-97d7-3323eb1c9372'
param entraAccountDeletionClientSecretName = 'entra-account-deletion-client-secret-juple'

// -----------------------------------------------------------------------------------------------
// Mobile update policy (MobileVersionPolicy) - Android builds are versionCode numbers. The app reads it from the anonymous
// GET /api/v1/app-update/android (and from the bootstrap response); a policy change is a configuration deployment, not an app release.
//
// Operations rule - NEVER raise a number before that build is DOWNLOADABLE by the people who would be told to update:
//   1. upload the new AAB to the target Play track and confirm a target account can actually update to it;
//   2. only then set mobileAndroidLatestBuild (optional prompt: the build is older than the latest), and
//   3. raise mobileAndroidMinimumSupportedBuild only when older builds must stop (forced update: a blocking dialog with no way in).
// A forced minimum for a build Play is not yet serving would lock users out of the app.
//   optional update:  latest = 25, minimum = 24     required update:  latest = 25, minimum = 25
// 24 is the first build that carries this client (23 predates the pre-sign-in check). These equal the live API configuration so a
// redeploy from this file never lowers them. Builds saved in the Admin Web (admin.MobileVersionPolicies) take precedence over these.
param mobileAndroidLatestBuild = 33
param mobileAndroidMinimumSupportedBuild = 24
param mobileAndroidStoreUrl = 'https://play.google.com/store/apps/details?id=com.juple.app'
param mobileIosLatestBuild = 8
param mobileIosMinimumSupportedBuild = 0
param mobileIosStoreUrl = 'https://apps.apple.com/kr/app/id6826603114'

// Admin Web workspace and business expenses (live since their rollout). Cost rows come from this resource group only.
param adminWorkspaceEnabled = true
param expensesEnabled = true
param expensesAzureSyncEnabled = true
param expensesAzureInsightsEnabled = true
param expensesAzureCostScopes = [
  { scope: '/subscriptions/37402353-9fc3-4fd7-bc9a-d5d2197b6b6b/resourceGroups/rg-juple-prod', environment: 'PROD' }
]

// Traffic reaches a replica only after the start-up endpoint says it is ready.
param readinessProbePath = '/health/ready'

// Application Insights connection string (../monitoring/main.bicep). Optional and currently inert -
// the backend has no telemetry SDK yet (see docs/production-bring-up.md).
param applicationInsightsConnectionString = readEnvironmentVariable('JUPLE_APP_PROD_APPLICATIONINSIGHTS_CONNECTION_STRING', '')

// Ordinary EF command completion lines dominate API log volume. Keep failed-command errors and
// request timing warnings while suppressing SQL text for every successful command.
param efCommandLogLevel = 'Warning'

// The Public Web Viewer origin the API composes every share URL against and scopes api/v1/public/* CORS
// to. Required, no default: an empty value silently means "no CORS origin, share URLs without an origin",
// which is not a launchable state. Set it to the real origin - https://juple.co.kr once that domain is
// bound to ca-juple-web-prod, or until then the Web Container App's own https://<fqdn>. Only an https URL
// without a trailing path belongs here.
param publicWebBaseUrl = readEnvironmentVariable('JUPLE_APP_PROD_PUBLIC_WEB_BASE_URL')

// Browser origins allowed to call the Production API with a bearer token (AuthenticatedWeb:AllowedOrigins - the API's default CORS
// policy, no credentials): the signed-in Juple Web app (activated 2026-10-16, ../web/prod.bicepparam signedInWeb*) and the Admin Web
// (../admin/prod.bicepparam). https only - never localhost, a Dev origin or a wildcard (AuthenticatedWebCorsTests reads this line).
param authenticatedWebAllowedOrigins = ['https://juple.co.kr', 'https://admin.juple.co.kr']
