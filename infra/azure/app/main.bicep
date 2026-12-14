// App entrypoint - resource group scope. Deployed *after* Foundation (../foundation) and *after*
// an image has been pushed to the ACR Foundation created (see ../README.md). References Foundation
// resources purely through the parameters below (Foundation's own deployment outputs) - it never
// re-declares or re-discovers them, so this file has no implicit ordering dependency on Foundation
// beyond "run it first and pass its outputs in here".
targetScope = 'resourceGroup'

@description('Short environment name - must match the Foundation deployment this is layered on top of.')
param environmentName string = 'dev'

param location string = 'koreacentral'

@description('ACR login server - Foundation output "acrLoginServer".')
param acrLoginServer string

@description('Repository name within the ACR. The image must already exist as {acrLoginServer}/{imageRepository}:{imageTag} before this deployment runs - this template never builds or pushes it.')
param imageRepository string = 'juple-api'

@description('Image tag to deploy (Dev workflow). Empty only when imageDigest is used. This template never decides a floating-tag (e.g. "latest") strategy; the deployer picks an explicit, already-pushed tag every time.')
param imageTag string = ''

@description('Immutable image digest ("sha256:" + 64 hex characters) to deploy instead of a tag - Production pins the exact image that was built, scanned and pushed, so a re-pushed tag can never change what runs. When set it wins over imageTag and the image reference becomes {acrLoginServer}/{imageRepository}@{imageDigest}. Empty = use imageTag.')
param imageDigest string = ''

@description('Container Apps Environment resource ID - Foundation output "containerAppsEnvironmentId".')
param containerAppsEnvironmentId string

@description('Container Apps Environment name (not the full resource ID) - Foundation output "containerAppsEnvironmentName". Needed only to address an existing Managed Certificate as a child resource of this Environment (Microsoft.App/managedEnvironments/managedCertificates is looked up by parent+child name, not by a standalone resource ID) - see managedCertificateName below. Unused when no custom domain is bound (see hasCustomDomain).')
param containerAppsEnvironmentName string

@description('User Assigned Managed Identity resource ID - Foundation output "managedIdentityResourceId". Used both for ACR pull and for the running app to reach Blob Storage via DefaultAzureCredential.')
param managedIdentityResourceId string

@description('User Assigned Managed Identity client ID - Foundation output "managedIdentityClientId". Not a secret (an identifier, not a credential). Passed through as AZURE_CLIENT_ID so the container\'s DefaultAzureCredential() - which takes no options in code (see BlobServiceClientFactory.cs) - resolves this specific identity rather than probing ambiguously; AZURE_CLIENT_ID is one of the environment variables DefaultAzureCredential\'s ManagedIdentityCredential reads on its own, so this requires no C# change.')
param managedIdentityClientId string

@description('Full ASP.NET Core SQL connection string, credentials included. Never put a real value in a checked-in parameter file - supply it at deploy time (e.g. from a local environment variable the deploy command reads). Stored only as a Container Apps secret; never exposed as a plain env var or a template output. Foundation deliberately does not hand this back as an output either - the deployer assembles it from Foundation\'s sqlServerFqdn output plus whatever admin credentials they supplied to that deployment.')
@secure()
param sqlConnectionString string = ''

@description('Where the SQL runtime connection string comes from. false (default - Dev): the @secure() sqlConnectionString parameter carries the VALUE into a Container Apps secret. true (Production): a Key Vault reference to the secret named by sqlConnectionStringSecretName, resolved at runtime through this workload\'s own managed identity - the deployer never reads or passes a connection string, and a supplied one is refused by ../app/sql-connection-source-guard.bicep rather than silently ignored. Requires the Key Vault URI. The vault secret holds the RUNTIME principal\'s connection string, never the administrator\'s.')
param sqlConnectionStringFromKeyVault bool = false

@description('Key Vault secret NAME (never a value) of the runtime connection string - used only when sqlConnectionStringFromKeyVault. The Container Apps secret keeps its own name, sql-connection-string, so the env secretRef is unchanged.')
param sqlConnectionStringSecretName string = 'sql-runtime-connection-string'

@description('Base64-encoded 32-byte AES-256-GCM key for Public Collection Sharing cursor encryption (see PublicCollectionItemPageCursorCodec) - Backend fails startup outright if this is absent or does not decode to exactly 32 bytes (see README.md\'s own local dev setup notes for the same fail-fast). Never put a real value in a checked-in parameter file. Must stay the same value across redeployments/revisions - rotating it invalidates every public cursor already handed out (an in-flight "load more" page simply fails to decode, not a data-loss issue, but a needless disruption for anyone mid-scroll).')
@secure()
param publicCollectionCursorEncryptionKey string = ''

@description('Base64-encoded 32-byte key for Collection unlock grants (see CollectionUnlockTokenProtector) - the short-lived tokens issued after the password of a locked Collection is entered, in the app and on the public share page. Backend fails startup outright if this is absent or does not decode to exactly 32 bytes; there is no fallback to any other key. Must be its own value, never the cursor key above. Never put a real value in a checked-in parameter file. Rotating it only invalidates grants already handed out (people re-enter the password) - no stored data depends on it. Not needed by the one-shot Jobs, which exit before this is validated.')
@secure()
param collectionUnlockGrantEncryptionKey string = ''

@description('Base64-encoded 32-byte key that seals Collection share passwords so their Owner can see them again (AES-256-GCM, see CollectionSharePasswordProtector) - the API fails startup outright if this is absent or does not decode to exactly 32 bytes; there is no fallback to any other key. Its own value, never any other key here, and never shared between environments (Production gets its own). Never put a real value in a checked-in parameter file. NOT freely rotatable: stored ciphertexts are sealed with it and only one active key is supported (no keyring) - a different value makes every existing share password unreadable to its Owner (409 sharePasswordUnreadable until they set a new one; recipients are unaffected, they are checked against a separate hash). Every redeploy must therefore pass the SAME value that is already live - there is no "omitted means keep the current one": the Container App secret is written from this parameter on every deployment. Not needed by the one-shot Jobs, which exit before it is validated - API only.')
@secure()
param collectionSharePasswordEncryptionKey string = ''

@description('Blob service endpoint URI - Foundation output "storageBlobServiceUri". No Storage key is ever used; the app authenticates via managedIdentityResourceId (see BlobServiceClientFactory.cs).')
param storageBlobServiceUri string

param blobContainerName string = 'item-images'

@description('Microsoft Entra External ID config - all public OAuth identifiers, not secrets (already committed as such in backend/src/Juple.Api/appsettings.Development.json for Dev). No default on purpose - this template used to default these three to the Dev tenant, which meant a Production deployment that forgot to override them would silently authenticate against the Dev tenant instead of failing (the same class of bug ../web/main.bicep\'s own customDomainName/managedCertificateName fix already closed for custom domains - see ../README.md). Every environment now states its own real value explicitly in its own parameter file (e.g. dev.bicepparam), never inherited from this template.')
param entraInstance string
param entraTenantId string
param entraClientId string

@description('The API scope name this Backend requires (see Program.cs\'s RequiredScope validation) - not tied to a specific tenant the way instance/tenantId/clientId are, so it keeps a default here. Override if a future environment\'s App Registration exposes a differently-named scope.')
param entraRequiredScope string = 'access_as_user'

@description('Public Web Viewer origin (PublicWebOptions.BaseUrl) - CollectionsController composes every share URL server-side as "{this}/c/{PublicId}" (see CollectionsController.ToShareResponse), and the same value also scopes api/v1/public/*\'s CORS policy (see Program.cs). Not a secret - a public URL. Defaults to empty, the same safe no-op appsettings.json\'s own "" default already means (CORS allows no origins; share URLs compose with an empty origin) - the real Public Web origin does not exist yet (no production domain - see ../README.md and ../web/main.bicep\'s own "no custom domain yet" note), so this must be supplied explicitly once a real Web Container App/domain exists, e.g. ../web/main.bicep\'s own containerAppUrl output before a custom domain, or the real domain after one is bound.')
param publicWebBaseUrl string = ''

@description('Origins of the signed-in Juple Web app allowed to call the authenticated API from a browser (AuthenticatedWeb:AllowedOrigins - the API\'s default CORS policy, see backend AuthenticatedWebCors): absolute scheme://host[:port] only, no wildcard or path (the API refuses to start otherwise). Never any-origin, never credentials (the bearer token travels in the Authorization header). The anonymous Public API keeps its own PublicWeb policy. Not a secret. Empty (the default) = no cross-origin browser access, so an environment that does not set it is unaffected.')
param authenticatedWebAllowedOrigins array = []

@description('MobileVersionPolicy (docs/architecture.md "App update policy"): the newest Android BUILD (versionCode) available in Google Play. 0 = no policy (nobody is prompted). Operations rule: never set a build here before that build can actually be downloaded from the store. Not a secret.')
@minValue(0)
param mobileAndroidLatestBuild int = 0

@description('The oldest Android build still allowed to run - an installed build below it is told to update (forced). 0 = nothing is forced. Must not exceed mobileAndroidLatestBuild (the API refuses to start otherwise). Raise it only when older builds are unsafe or incompatible - never automatically to the latest build.')
@minValue(0)
param mobileAndroidMinimumSupportedBuild int = 0

@description('Optional https Play Store URL. Empty: the app falls back to its own Play listing. Only emitted when non-empty.')
param mobileAndroidStoreUrl string = ''

@description('iOS counterparts (iOS is not released yet - leave 0 / 0 / empty). iOS needs the real App Store URL once a build exists; no id is invented here.')
@minValue(0)
param mobileIosLatestBuild int = 0

@minValue(0)
param mobileIosMinimumSupportedBuild int = 0

param mobileIosStoreUrl string = ''

@description('Application Insights connection string (../monitoring/main.bicep output "applicationInsightsConnectionString"). Empty (default) = not wired. NOTE: the backend has no Application Insights / OpenTelemetry SDK yet, so this only sets APPLICATIONINSIGHTS_CONNECTION_STRING and is inert until instrumentation is added.')
param applicationInsightsConnectionString string = ''

@description('Custom domain hostname bound to this Container App\'s ingress (e.g. "api.juple.co.kr" for Production - Dev has none yet). The domain must already be verified and DNS-pointed at this Container App (TXT ownership record + CNAME/A, done once outside this template via `az containerapp hostname add`/`bind` - see ../web/main.bicep\'s own customDomainName for the identical pattern already in production use there, and ../README.md\'s "Web custom domain" section for the incident that motivated it). This template never performs that binding step itself, it only declares the resulting state so a later Bicep redeploy does not drop it - Microsoft.App/containerApps\' ingress.customDomains is fully replaced (not merged) on every deployment. Shared by every environment and intentionally carries no per-environment default here - each environment\'s real value lives in its own parameter file (e.g. dev.bicepparam), never in this template, so a Production deployment can never end up referencing a Dev domain by omission. Defaults to "" (no binding, Container Apps\' own default *.azurecontainerapps.io ingress). Must be set together with managedCertificateName - see hasCustomDomain below.')
param customDomainName string = ''

@description('Name of the existing Managed Certificate resource (Microsoft.App/managedEnvironments/managedCertificates, a child of the Environment named by containerAppsEnvironmentName) that covers customDomainName. This template only references an existing certificate by name - it never creates, renews, or deletes one (Container Apps\' free managed certificate is provisioned once via `az containerapp env certificate create`/the domain-binding flow, outside this template). No per-environment default here either, same reasoning as customDomainName. Must be set together with customDomainName (both empty, or both set).')
param managedCertificateName string = ''

@description('Service Bus namespace FQDN - Foundation output "serviceBusNamespaceFqdn". Not a secret. Empty = no fast path: the API still records every notification event in SQL and the push-dispatch Job delivers them on its schedule (the behavior before Service Bus). Set it once the namespace exists and the identity has its queue roles.')
param serviceBusNamespaceFqdn string = ''

@description('Scale-to-zero by default - the cheapest Dev option. The first request after idle pays a cold-start cost; raise minReplicas to 1 if that proves disruptive.')
param minReplicas int = 0

@description('Turns on the per-request timing log of the API (RequestTiming:Enabled; Juple.Api/Diagnostics/RequestTimingMiddleware): one line per request with the route TEMPLATE, status, elapsed ms and the SQL command count of the request / total / longest. No ids, query strings, headers or bodies. Default false (Production). Dev diagnostics only.')
param requestTimingEnabled bool = false

@description('A request at or above this many ms is logged as a Warning (RequestTiming:SlowRequestThresholdMs). Only used when requestTimingEnabled.')
param requestTimingSlowThresholdMs int = 500

@description('Turns on the start-up warm-up of the API (StartupWarmup:Enabled; Juple.Api/Warmup): authentication metadata, the EF model, a few SQL connections opened at once and the hot query shapes (translated only - no command runs, no data is read) are prepared right after the process starts, and /health/ready turns healthy only when that is done. Default false (nothing changes). Dev turns it on.')
param startupWarmupEnabled bool = false

@description('How many SQL connections the warm-up opens AT THE SAME TIME to fill the pool (StartupWarmup:ConnectionPoolSize, capped at 16 by the API). Only used when startupWarmupEnabled.')
param startupWarmupConnectionPoolSize int = 4

@description('The warm-up budget in seconds (StartupWarmup:TimeoutSeconds). When it is over the instance becomes ready anyway (degraded, logged as an error) - readiness is never held back for good. Only used when startupWarmupEnabled.')
param startupWarmupTimeoutSeconds int = 45

@description('The path of the Readiness probe. Default /health (the liveness endpoint - unchanged for an environment that does not set it). With the warm-up on, /health/ready: the replica receives traffic only after the warm-up finished. Never point it at /health/ready for an image that predates that endpoint (it would never become ready).')
param readinessProbePath string = '/health'

@description('Optional log level for the Microsoft.IdentityModel category (Logging:LogLevel:Microsoft.IdentityModel), e.g. Warning to drop the four Information lines every successful token validation writes (IDX10234 / 10239 / 10242 / 10245) while keeping every warning and error. Empty (default) = the default of the API itself.')
param identityModelLogLevel string = ''

@description('Optional log level for EF Core\'s per-command log (Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command), e.g. Warning to drop the Information "Executed DbCommand" line (with its SQL text) written for every command while keeping failed-command errors. Empty (default) = the default of the API itself. The RequestTiming SQL totals come from an interceptor, not from this log, so they are unaffected.')
param efCommandLogLevel string = ''

@description('Optional log level for the request timing log (Logging:LogLevel:Juple.Api.Diagnostics.RequestTimingMiddleware). Warning keeps only the requests at or above requestTimingSlowThresholdMs (the middleware writes those as Warning, the rest as Information); set Information (or leave empty) while investigating. Only meaningful when requestTimingEnabled.')
param requestTimingLogLevel string = ''

@description('Kept small on purpose - a personal Dev/dogfooding environment has no horizontal-scale need yet.')
param maxReplicas int = 1

@description('Smallest Consumption-plan cpu/memory pairing (0.25 cpu : 0.5Gi is one of the platform\'s allowed combinations).')
param containerCpu string = '0.25'
param containerMemory string = '0.5Gi'

// ---- Admin Web workspace and business expenses (docs/admin-workspace.md). All off by default: nothing is emitted, so an
// environment that does not set them is unchanged. They are configuration only - no secret.
@description('AdminWorkspace__Enabled: the Admin Web workspace pages. Needs their migrations applied first.')
param adminWorkspaceEnabled bool = false
@description('Expenses__Enabled: business expense records in the Admin Web.')
param expensesEnabled bool = false
@description('Expenses__AzureSyncEnabled: import Azure cost rows for the scopes below.')
param expensesAzureSyncEnabled bool = false
@description('Expenses__AzureInsightsEnabled: show Azure cost insights for the scopes below.')
param expensesAzureInsightsEnabled bool = false
@description('Azure cost scopes as objects { scope: resource group id, environment: name }. Whole-subscription collection is never allowed here.')
param expensesAzureCostScopes array = []

var containerAppName = 'ca-juple-api-${environmentName}'

// ASPNETCORE_ENVIRONMENT, from environmentName (no separate parameter): "Production" for prod,
// "AzureDevelopment" for every other Azure environment - and never "Development" anywhere in Azure
// (Program.cs maps /openapi only for the literal "Development"). Today nothing else in the API
// reads the name and there is no appsettings.{name}.json for either, so the two behave the same;
// the split keeps Production from running under a Dev-looking name and leaves room for
// Production-only configuration. The one-shot Jobs set none (.NET's own default, "Production").
var aspNetCoreEnvironment = environmentName == 'prod' ? 'Production' : 'AzureDevelopment'

// AuthenticatedWeb:AllowedOrigins as indexed env entries (an empty list adds none).
var authenticatedWebEnv = [for (origin, index) in authenticatedWebAllowedOrigins: {
  name: 'AuthenticatedWeb__AllowedOrigins__${index}'
  value: origin
}]
var containerImage = empty(imageDigest)
  ? '${acrLoginServer}/${imageRepository}:${imageTag}'
  : '${acrLoginServer}/${imageRepository}@${imageDigest}'

// Fail-closed mobile update policy (see mobile-version-policy-guard.bicep): a contradictory or non-https policy is refused at validation.
module mobileVersionPolicyGuard 'mobile-version-policy-guard.bicep' = {
  name: 'juple-${environmentName}-mobile-version-policy-guard'
  params: {
    #disable-next-line BCP329
    androidMinimumNotAboveLatest: mobileAndroidMinimumSupportedBuild <= mobileAndroidLatestBuild ? 1 : 0
    #disable-next-line BCP329
    iosMinimumNotAboveLatest: mobileIosMinimumSupportedBuild <= mobileIosLatestBuild ? 1 : 0
    #disable-next-line BCP329
    storeUrlsAreHttpsOrEmpty: (empty(mobileAndroidStoreUrl) || startsWith(mobileAndroidStoreUrl, 'https://')) && (empty(mobileIosStoreUrl) || startsWith(mobileIosStoreUrl, 'https://')) ? 1 : 0
    #disable-next-line BCP329
    buildsAreNotNegative: mobileAndroidLatestBuild >= 0 && mobileAndroidMinimumSupportedBuild >= 0 && mobileIosLatestBuild >= 0 && mobileIosMinimumSupportedBuild >= 0 ? 1 : 0
  }
}

// Fail-closed image reference (see image-reference-guard.bicep): an image must be named, and a digest must have
// the exact shape of a sha256 digest. Dev (tag only) is unaffected.
module imageReferenceGuard 'image-reference-guard.bicep' = {
  name: 'juple-${environmentName}-api-image-reference-guard'
  params: {
    #disable-next-line BCP329
    imageReferenceSupplied: (empty(imageTag) ? 0 : 1) + (empty(imageDigest) ? 0 : 1)
    imageDigestLength: length(imageDigest)
  }
}

// Both-or-neither: a custom domain binding is meaningless without the certificate that covers it,
// and vice versa. An environment with neither yet (Dev today) deploys with an empty customDomains
// array - Container Apps' own default, no different from before this parameter existed. Identical
// pattern to ../web/main.bicep's own hasCustomDomain.
// ---- Google Play billing (R39-B1). Everything here is OFF by default: with googleBillingEnabled false the API gets no
// billing secret and no billing setting, and starts exactly as before. Secrets are never parameters - they are Azure Key Vault
// references resolved through the API\'s Managed Identity (the vault itself is ../foundation/billing.bicep); only their NAMES are
// parameters. The product and base plan stay empty until they exist in Play Console (R39-B2).
@description('Turns on Google Play billing in the API (catalog / verify / restore / RTDN). Requires billingKeyVaultUri and the settings below.')
param googleBillingEnabled bool = false

@description('Key Vault URI with trailing slash - ../foundation/billing.bicep output "keyVaultUri". Needed when googleBillingEnabled or billingProgramEnabled, and when apiKeysFromKeyVault is true (it is the same one vault).')
param billingKeyVaultUri string = ''

@description('Where the API\'s three own keys (public collection cursor, collection unlock grant, collection share password) come from. false (default - Dev today): the three @secure() parameters above carry the VALUES into Container Apps secrets. true (Production): they are Key Vault references resolved at runtime through the API\'s managed identity (managedIdentityResourceId) - the deployer never reads or passes a key value, and a supplied value is rejected by api-key-source-guard.bicep rather than silently ignored. Requires billingKeyVaultUri.')
param apiKeysFromKeyVault bool = false

@description('Key Vault secret NAMES (never values) of the API\'s own keys - used only when apiKeysFromKeyVault. The Container Apps secret keeps the same name as the vault secret, like the billing secrets.')
param publicCollectionCursorKeySecretName string = 'public-collection-cursor-key'
param collectionUnlockGrantKeySecretName string = 'collection-unlock-grant-key'
param collectionSharePasswordKeySecretName string = 'collection-share-password-key'

@description('The ONE allowlisted subscription product / base plan (proposed: juple_monthly / monthly - confirmed in R39-B2, never guessed).')
param googleProductId string = ''
param googleBasePlanId string = ''
@description('Additional Google Play base plan IDs, used alongside the existing primary base plan ID.')
param googleBasePlanIds array = []

@description('Pub/Sub push audience (the RTDN webhook URL the subscription is configured with) and the push service account that signs the OIDC token.')
param googlePubSubAudience string = ''
param googlePushServiceAccountEmail string = ''

@description('Key Vault secret NAMES (never values) - see ../foundation/billing.bicep for what each holds.')
param googleServiceAccountSecretName string = 'google-play-service-account'
param googlePurchaseTokenKeySecretName string = 'google-purchase-token-key'
param googleAccountHashKeySecretName string = 'google-account-hash-key'
param trialIdentityHashKeySecretName string = 'trial-identity-hash-key'

// ---- Apple App Store billing (StoreKit + App Store Server API / Notifications V2). OFF by default, exactly like Google's: with
// appleBillingEnabled false the runtime gets no Apple secret and no Apple setting. Secrets are Key Vault references through the managed
// identity (names only here). The product ids stay empty until the App Store Connect subscription group exists.
@description('Turns on App Store billing (catalog / verify / restore / Server Notifications V2). Requires billingKeyVaultUri, billingEventsServiceBusNamespace and the settings below, set the SAME on the API, the billing worker and the reconcile Job.')
param appleBillingEnabled bool = false

@description('The iOS bundle id the App Store transactions must carry.')
param appleBundleId string = 'com.juple.app'

@description('The allowlisted auto-renewable product ids of the ONE membership group (monthly and yearly). Never guessed: set once they exist in App Store Connect.')
param appleProductIds array = []

@description('The App Store Connect issuer id (UUID) and the in-app purchase API key id.')
param appleIssuerId string = ''
param appleKeyId string = ''

@description('Whether Sandbox transactions are accepted (App Review and TestFlight purchase in the Sandbox even against the production server).')
param appleAcceptSandbox bool = true

@description('Key Vault secret NAMES (never values): the .p8 in-app purchase key (PEM text), the App Account Token key and the stored-transaction handle key (Base64 >= 32 bytes / exactly 32 bytes, distinct from every other billing secret).')
param applePrivateKeySecretName string = 'apple-iap-private-key'
param appleAccountTokenKeySecretName string = 'apple-account-token-key'
param appleHandleKeySecretName string = 'apple-handle-key'

@description('Fully-qualified Service Bus namespace for the billing-events wake-up (usually the same as serviceBusNamespaceFqdn). Empty = no wake-up; the reconcile Job sweep still processes every event.')
param billingEventsServiceBusNamespace string = ''

@description('The subscription program switch (trial + entitlement). Stays false until the product launch: nothing is blocked, no trial starts. Turning it on additionally needs billingProgramStartAtUtc and the trial-identity-hash-key secret.')
param billingProgramEnabled bool = false
param billingProgramStartAtUtc string = ''

@description('Internal Juple user ids (numbers) offered the membership purchase BEFORE the program is launched - the App Review demo account, internal testers. Independent of billingProgramEnabled: it starts no trial and restricts nobody. Empty = nobody.')
param billingPurchasePreviewUserIds array = []

// ---- Juple's own Google / Apple sign-in (Authentication:Juple, see docs/juple-sign-in.md). Disabled by default: with jupleSignInMode 'Disabled'
// the API gets no sign-in secret and no sign-in setting and behaves exactly as before. Keys and provider secrets are never parameters -
// they are Azure Key Vault references through the managed identity (vault = billingKeyVaultUri); only their NAMES are parameters.
@description('Who may use Juple sign-in: Disabled (nobody), Pilot (only jupleSignInPilotSubjects) or Enabled (everyone). Anything but Disabled requires billingKeyVaultUri, the settings below and the Key Vault secrets they name, and the sign-in migrations first.')
@allowed([ 'Disabled', 'Pilot', 'Enabled' ])
param jupleSignInMode string = 'Disabled'

@description('Pilot mode: test identities as the API reports them ("google:<64 hex>" / "apple:<64 hex>"), never email addresses. Empty admits nobody.')
param jupleSignInPilotSubjects array = []

@description('The public https origin of the API with a trailing slash (e.g. https://api.juple.co.kr/) - issuer of Juple tokens and base of the provider callbacks.')
param jupleSignInIssuer string = ''

@description('Google OAuth client id (Web application type). Not a secret.')
param jupleSignInGoogleClientId string = ''

@description('Apple Services ID (web sign-in), Team ID and the key id of the Sign in with Apple .p8 key. Not secrets. The native app audience is appleBundleId.')
param jupleSignInAppleServicesId string = ''
param jupleSignInAppleTeamId string = ''
param jupleSignInAppleKeyId string = ''

@description('Allowed redirect URIs of the juple-web / juple-android / juple-ios clients. The origin of each Web URI is also what may use the refresh cookie.')
param jupleSignInWebRedirectUris array = []
param jupleSignInAndroidRedirectUris array = []
param jupleSignInIosRedirectUris array = []

@description('Rate limits use the right-most X-Forwarded-For entry (the one the Container Apps ingress appends) as the caller. Must stay true behind the ingress.')
param jupleSignInTrustForwardedClientIp bool = true

@description('Key Vault secret NAMES (never values). Signing keys (RSA PEM) and encryption keys (Base64 32 bytes): the FIRST is in use, the rest only read older tokens during a rotation.')
param jupleSignInSigningKeySecretNames array = [ 'juple-auth-signing-key' ]
param jupleSignInEncryptionKeySecretNames array = [ 'juple-auth-encryption-key' ]

@description('Keys sealing stored provider refresh tokens, as objects { id: 1..255, secretName } - the FIRST seals. An id is stored with the data: never reuse it for another key.')
param jupleSignInProviderTokenKeys array = [ { id: 1, secretName: 'juple-auth-provider-token-key-1' } ]

param jupleSignInGoogleClientSecretName string = 'juple-auth-google-client-secret'
param jupleSignInApplePrivateKeySecretName string = 'juple-auth-apple-private-key'

// Terms of Service consent (UGC safety). Deliberately WITHOUT defaults: the API's own default enforces acceptance, which would make an
// older installed app that has no Terms screen fail its content writes with 403 the moment a new backend is deployed. Every environment
// states both values in its parameter file and they are always written as Container App env vars - never left to the code default.
@description('Terms__EnforceAcceptance: true = content writes need the current Terms accepted (403 termsRequired otherwise). Production keeps false until the app build that shows the Terms is the minimum supported build.')
param termsEnforceAcceptance bool

@description('Terms__CurrentVersion: the Terms version people accept (a date string such as 2026-10-14). Raising it asks everyone again.')
@minLength(1)
param termsCurrentVersion string

// The API\'s own keys: either the three values (parameter mode) or three Key Vault references (vault mode).
@description('Deletes the Microsoft Entra External ID sign-in account together with the Juple account (see docs/auth-session-lifecycle.md). Off by default: account deletion then removes Juple data only. When true it needs the customer tenant id, the deletion app registration client id and its client secret (entraAccountDeletionClientSecret, or the Key Vault secret named by entraAccountDeletionClientSecretName when apiKeysFromKeyVault).')
param entraAccountDeletionEnabled bool = false
param entraAccountDeletionTenantId string = ''
param entraAccountDeletionClientId string = ''

@secure()
@description('The deletion app registration client secret as a value (Dev). Leave empty when apiKeysFromKeyVault: the secret is then read from Key Vault. Never committed.')
param entraAccountDeletionClientSecret string = ''
param entraAccountDeletionClientSecretName string = 'entra-account-deletion-client-secret'

// Names and order are the same in both modes, so the Container App's env secretRefs never change.
var apiKeySecretsFromParameters = [
  {
    name: 'public-collection-cursor-key'
    value: publicCollectionCursorEncryptionKey
  }
  {
    name: 'collection-unlock-grant-key'
    value: collectionUnlockGrantEncryptionKey
  }
  {
    name: 'collection-share-password-key'
    value: collectionSharePasswordEncryptionKey
  }
]

var apiKeySecretsFromKeyVault = [
  {
    name: 'public-collection-cursor-key'
    keyVaultUrl: '${billingKeyVaultUri}secrets/${publicCollectionCursorKeySecretName}'
    identity: managedIdentityResourceId
  }
  {
    name: 'collection-unlock-grant-key'
    keyVaultUrl: '${billingKeyVaultUri}secrets/${collectionUnlockGrantKeySecretName}'
    identity: managedIdentityResourceId
  }
  {
    name: 'collection-share-password-key'
    keyVaultUrl: '${billingKeyVaultUri}secrets/${collectionSharePasswordKeySecretName}'
    identity: managedIdentityResourceId
  }
]

var apiKeySecrets = apiKeysFromKeyVault ? apiKeySecretsFromKeyVault : apiKeySecretsFromParameters

var entraDeletionSecrets = entraAccountDeletionEnabled
  ? [
      apiKeysFromKeyVault
        ? {
            name: 'entra-deletion-client-secret'
            keyVaultUrl: '${billingKeyVaultUri}secrets/${entraAccountDeletionClientSecretName}'
            identity: managedIdentityResourceId
          }
        : {
            name: 'entra-deletion-client-secret'
            value: entraAccountDeletionClientSecret
          }
    ]
  : []

var entraDeletionEnv = entraAccountDeletionEnabled
  ? [
      {
        name: 'EntraAccountDeletion__Enabled'
        value: 'true'
      }
      {
        name: 'EntraAccountDeletion__TenantId'
        value: entraAccountDeletionTenantId
      }
      {
        name: 'EntraAccountDeletion__ClientId'
        value: entraAccountDeletionClientId
      }
      {
        name: 'EntraAccountDeletion__ClientSecret'
        secretRef: 'entra-deletion-client-secret'
      }
    ]
  : []

var billingSecrets = concat(
  googleBillingEnabled
    ? [
        {
          name: 'google-play-credential'
          keyVaultUrl: '${billingKeyVaultUri}secrets/${googleServiceAccountSecretName}'
          identity: managedIdentityResourceId
        }
        {
          name: 'google-purchase-token-key'
          keyVaultUrl: '${billingKeyVaultUri}secrets/${googlePurchaseTokenKeySecretName}'
          identity: managedIdentityResourceId
        }
        {
          name: 'google-account-hash-key'
          keyVaultUrl: '${billingKeyVaultUri}secrets/${googleAccountHashKeySecretName}'
          identity: managedIdentityResourceId
        }
      ]
    : [],
  appleBillingEnabled
      ? [
          {
            name: 'apple-iap-private-key'
            keyVaultUrl: '${billingKeyVaultUri}secrets/${applePrivateKeySecretName}'
            identity: managedIdentityResourceId
          }
          {
            name: 'apple-account-token-key'
            keyVaultUrl: '${billingKeyVaultUri}secrets/${appleAccountTokenKeySecretName}'
            identity: managedIdentityResourceId
          }
          {
            name: 'apple-handle-key'
            keyVaultUrl: '${billingKeyVaultUri}secrets/${appleHandleKeySecretName}'
            identity: managedIdentityResourceId
          }
        ]
      : [],
  billingProgramEnabled
    ? [
        {
          name: 'trial-identity-hash-key'
          keyVaultUrl: '${billingKeyVaultUri}secrets/${trialIdentityHashKeySecretName}'
          identity: managedIdentityResourceId
        }
      ]
    : []
)

// One env var per purchase-preview account (Billing:PurchasePreviewUserIds).
var purchasePreviewEnv = [for (userId, index) in billingPurchasePreviewUserIds: {
  name: 'Billing__PurchasePreviewUserIds__${index}'
  value: string(userId)
}]

// One env var per allowlisted product id (a for-expression must be a variable's own value).
var appleProductIdEnv = [for (productId, index) in appleProductIds: {
  name: 'Billing__Apple__ProductIds__${index}'
  value: productId
}]

var googleBasePlanIdsEnv = [for (basePlanId, index) in googleBasePlanIds: {
  name: 'Billing__Google__BasePlanIds__${index}'
  value: basePlanId
}]

var billingEnv = concat(
  googleBillingEnabled ? googleBasePlanIdsEnv : [],
  googleBillingEnabled
    ? [
        {
          name: 'Billing__Google__Enabled'
          value: 'true'
        }
        {
          name: 'Billing__Google__ProductId'
          value: googleProductId
        }
        {
          name: 'Billing__Google__BasePlanId'
          value: googleBasePlanId
        }
        {
          name: 'Billing__Google__ServiceAccountCredentialJson'
          secretRef: 'google-play-credential'
        }
        {
          name: 'Billing__Google__PurchaseTokenEncryptionKey'
          secretRef: 'google-purchase-token-key'
        }
        {
          name: 'Billing__Google__AccountHashKey'
          secretRef: 'google-account-hash-key'
        }
        {
          name: 'Billing__Google__PubSub__Audience'
          value: googlePubSubAudience
        }
        {
          name: 'Billing__Google__PubSub__PushServiceAccountEmail'
          value: googlePushServiceAccountEmail
        }
        {
          name: 'Billing__Events__ServiceBusNamespace'
          value: billingEventsServiceBusNamespace
        }
      ]
    : [],
  appleBillingEnabled
      ? concat(
          [
            {
              name: 'Billing__Apple__Enabled'
              value: 'true'
            }
            {
              name: 'Billing__Apple__BundleId'
              value: appleBundleId
            }
            {
              name: 'Billing__Apple__IssuerId'
              value: appleIssuerId
            }
            {
              name: 'Billing__Apple__KeyId'
              value: appleKeyId
            }
            {
              name: 'Billing__Apple__AcceptSandbox'
              value: string(appleAcceptSandbox)
            }
            {
              name: 'Billing__Apple__PrivateKeyPem'
              secretRef: 'apple-iap-private-key'
            }
            {
              name: 'Billing__Apple__AccountTokenKey'
              secretRef: 'apple-account-token-key'
            }
            {
              name: 'Billing__Apple__HandleEncryptionKey'
              secretRef: 'apple-handle-key'
            }
            {
              name: 'Billing__Events__ServiceBusNamespace'
              value: billingEventsServiceBusNamespace
            }
          ],
          appleProductIdEnv
        )
      : [],
  billingProgramEnabled
    ? [
        {
          name: 'Billing__ProgramEnabled'
          value: 'true'
        }
        {
          name: 'Billing__ProgramStartAtUtc'
          value: billingProgramStartAtUtc
        }
        {
          name: 'Billing__TrialIdentityHashKey'
          secretRef: 'trial-identity-hash-key'
        }
      ]
    : [],
  purchasePreviewEnv
)

// ---- Juple sign-in secrets and settings (empty while the mode is Disabled).
var jupleSignInOn = jupleSignInMode != 'Disabled'
var jupleSignInPilotEnv = [for (subject, index) in jupleSignInPilotSubjects: {
  name: 'Authentication__Juple__PilotSubjects__${index}'
  value: subject
}]
var jupleSigningKeySecrets = [for (secretName, index) in jupleSignInSigningKeySecretNames: {
  name: 'juple-auth-signing-key-${index}'
  keyVaultUrl: '${billingKeyVaultUri}secrets/${secretName}'
  identity: managedIdentityResourceId
}]
var jupleEncryptionKeySecrets = [for (secretName, index) in jupleSignInEncryptionKeySecretNames: {
  name: 'juple-auth-encryption-key-${index}'
  keyVaultUrl: '${billingKeyVaultUri}secrets/${secretName}'
  identity: managedIdentityResourceId
}]
var jupleProviderTokenKeySecrets = [for (providerKey, index) in jupleSignInProviderTokenKeys: {
  name: 'juple-auth-provider-token-key-${index}'
  keyVaultUrl: '${billingKeyVaultUri}secrets/${providerKey.secretName}'
  identity: managedIdentityResourceId
}]

var jupleSigningKeyEnv = [for (secretName, index) in jupleSignInSigningKeySecretNames: {
  name: 'Authentication__Juple__SigningKeys__${index}'
  secretRef: 'juple-auth-signing-key-${index}'
}]
var jupleEncryptionKeyEnv = [for (secretName, index) in jupleSignInEncryptionKeySecretNames: {
  name: 'Authentication__Juple__EncryptionKeys__${index}'
  secretRef: 'juple-auth-encryption-key-${index}'
}]
var jupleProviderTokenKeyIdEnv = [for (providerKey, index) in jupleSignInProviderTokenKeys: {
  name: 'Authentication__Juple__ProviderTokenKeys__${index}__Id'
  value: string(providerKey.id)
}]
var jupleProviderTokenKeyEnv = [for (providerKey, index) in jupleSignInProviderTokenKeys: {
  name: 'Authentication__Juple__ProviderTokenKeys__${index}__Key'
  secretRef: 'juple-auth-provider-token-key-${index}'
}]
var jupleWebRedirectEnv = [for (uri, index) in jupleSignInWebRedirectUris: {
  name: 'Authentication__Juple__WebRedirectUris__${index}'
  value: uri
}]
var jupleAndroidRedirectEnv = [for (uri, index) in jupleSignInAndroidRedirectUris: {
  name: 'Authentication__Juple__AndroidRedirectUris__${index}'
  value: uri
}]
var jupleIosRedirectEnv = [for (uri, index) in jupleSignInIosRedirectUris: {
  name: 'Authentication__Juple__IosRedirectUris__${index}'
  value: uri
}]

var jupleSignInSecrets = jupleSignInOn
  ? concat(jupleSigningKeySecrets, jupleEncryptionKeySecrets, jupleProviderTokenKeySecrets, [
      {
        name: 'juple-auth-google-client-secret'
        keyVaultUrl: '${billingKeyVaultUri}secrets/${jupleSignInGoogleClientSecretName}'
        identity: managedIdentityResourceId
      }
      {
        name: 'juple-auth-apple-private-key'
        keyVaultUrl: '${billingKeyVaultUri}secrets/${jupleSignInApplePrivateKeySecretName}'
        identity: managedIdentityResourceId
      }
    ])
  : []

var jupleSignInEnv = jupleSignInOn
  ? concat(
      [
        // Mode, never the older Enabled flag: an image that does not know Pilot then stays off instead of opening to everyone.
        { name: 'Authentication__Juple__Mode', value: jupleSignInMode }
        { name: 'Authentication__Juple__Issuer', value: jupleSignInIssuer }
        { name: 'Authentication__Juple__Google__ClientId', value: jupleSignInGoogleClientId }
        { name: 'Authentication__Juple__Google__ClientSecret', secretRef: 'juple-auth-google-client-secret' }
        { name: 'Authentication__Juple__Apple__ServicesId', value: jupleSignInAppleServicesId }
        { name: 'Authentication__Juple__Apple__BundleId', value: appleBundleId }
        { name: 'Authentication__Juple__Apple__TeamId', value: jupleSignInAppleTeamId }
        { name: 'Authentication__Juple__Apple__KeyId', value: jupleSignInAppleKeyId }
        { name: 'Authentication__Juple__Apple__PrivateKeyPem', secretRef: 'juple-auth-apple-private-key' }
        { name: 'Authentication__Juple__TrustForwardedClientIp', value: jupleSignInTrustForwardedClientIp ? 'true' : 'false' }
      ],
      jupleSigningKeyEnv,
      jupleEncryptionKeyEnv,
      jupleProviderTokenKeyIdEnv,
      jupleProviderTokenKeyEnv,
      jupleWebRedirectEnv,
      jupleAndroidRedirectEnv,
      jupleIosRedirectEnv,
      jupleSignInPilotEnv
    )
  : []

var mobileVersionPolicyEnv = concat(
  [
    {
      name: 'MobileVersionPolicy__Android__LatestBuild'
      value: string(mobileAndroidLatestBuild)
    }
    {
      name: 'MobileVersionPolicy__Android__MinimumSupportedBuild'
      value: string(mobileAndroidMinimumSupportedBuild)
    }
    {
      name: 'MobileVersionPolicy__Ios__LatestBuild'
      value: string(mobileIosLatestBuild)
    }
    {
      name: 'MobileVersionPolicy__Ios__MinimumSupportedBuild'
      value: string(mobileIosMinimumSupportedBuild)
    }
  ],
  empty(mobileAndroidStoreUrl)
    ? []
    : [
        {
          name: 'MobileVersionPolicy__Android__StoreUrl'
          value: mobileAndroidStoreUrl
        }
      ],
  empty(mobileIosStoreUrl)
    ? []
    : [
        {
          name: 'MobileVersionPolicy__Ios__StoreUrl'
          value: mobileIosStoreUrl
        }
      ]
)

var adminWorkspaceEnv = concat(
  adminWorkspaceEnabled ? [ { name: 'AdminWorkspace__Enabled', value: 'true' } ] : [],
  expensesEnabled ? [ { name: 'Expenses__Enabled', value: 'true' } ] : [],
  expensesAzureSyncEnabled ? [ { name: 'Expenses__AzureSyncEnabled', value: 'true' } ] : [],
  expensesAzureInsightsEnabled ? [ { name: 'Expenses__AzureInsightsEnabled', value: 'true' } ] : []
)

var expenseScopeEnv = flatten(map(range(0, length(expensesAzureCostScopes)), index => [
  { name: 'Expenses__AzureScopes__${index}__Scope', value: expensesAzureCostScopes[index].scope }
  { name: 'Expenses__AzureScopes__${index}__Environment', value: expensesAzureCostScopes[index].environment }
  { name: 'Expenses__AzureScopes__${index}__AllowWholeSubscription', value: 'false' }
]))

var termsEnv = [
  {
    name: 'Terms__EnforceAcceptance'
    value: termsEnforceAcceptance ? 'true' : 'false'
  }
  {
    name: 'Terms__CurrentVersion'
    value: termsCurrentVersion
  }
]

var observabilityEnv = empty(applicationInsightsConnectionString)
  ? []
  : [
      {
        name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
        value: applicationInsightsConnectionString
      }
    ]

// Dev diagnostics (all default off / unchanged): per-request timing log (route template, status, elapsed, SQL totals - never ids, query,
// headers or bodies) and the framework's own log level for the successful-token-validation chatter. Production's parameter file sets
// neither, so Production keeps today's env exactly.
var diagnosticsEnv = concat(
  requestTimingEnabled
    ? [
        {
          name: 'RequestTiming__Enabled'
          value: 'true'
        }
        {
          name: 'RequestTiming__SlowRequestThresholdMs'
          value: string(requestTimingSlowThresholdMs)
        }
      ]
    : [],
  empty(identityModelLogLevel)
    ? []
    : [
        {
          name: 'Logging__LogLevel__Microsoft.IdentityModel'
          value: identityModelLogLevel
        }
      ],
  empty(efCommandLogLevel)
    ? []
    : [
        {
          name: 'Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command'
          value: efCommandLogLevel
        }
      ],
  empty(requestTimingLogLevel)
    ? []
    : [
        {
          name: 'Logging__LogLevel__Juple.Api.Diagnostics.RequestTimingMiddleware'
          value: requestTimingLogLevel
        }
      ]
)

var startupWarmupEnv = startupWarmupEnabled
  ? [
      {
        name: 'StartupWarmup__Enabled'
        value: 'true'
      }
      {
        name: 'StartupWarmup__ConnectionPoolSize'
        value: string(startupWarmupConnectionPoolSize)
      }
      {
        name: 'StartupWarmup__TimeoutSeconds'
        value: string(startupWarmupTimeoutSeconds)
      }
    ]
  : []

var hasCustomDomain = !empty(customDomainName) && !empty(managedCertificateName)
var managedCertificateResourceId = hasCustomDomain
  ? resourceId('Microsoft.App/managedEnvironments/managedCertificates', containerAppsEnvironmentName, managedCertificateName)
  : ''

// Fail-closed key source (see api-key-source-guard.bicep): Key Vault mode needs the vault URI and must not
// also receive key values; parameter mode needs all three values. Only 0/1 flags reach the guard - a
// rejected @secure() value would otherwise be echoed back in the validation error.
module apiKeysKeyVaultGuard 'api-key-source-guard.bicep' = if (apiKeysFromKeyVault) {
  name: 'juple-${environmentName}-api-keys-keyvault-guard'
  params: {
    #disable-next-line BCP329
    keyVaultUriProvided: empty(billingKeyVaultUri) ? 0 : 1
    #disable-next-line BCP330
    plaintextKeyValuesSupplied: (empty(publicCollectionCursorEncryptionKey) ? 0 : 1) + (empty(collectionUnlockGrantEncryptionKey) ? 0 : 1) + (empty(collectionSharePasswordEncryptionKey) ? 0 : 1)
  }
}

module apiKeysParameterGuard 'api-key-source-guard.bicep' = if (!apiKeysFromKeyVault) {
  name: 'juple-${environmentName}-api-keys-parameter-guard'
  params: {
    #disable-next-line BCP329
    apiKeyValuesSupplied: (empty(publicCollectionCursorEncryptionKey) ? 0 : 1) + (empty(collectionUnlockGrantEncryptionKey) ? 0 : 1) + (empty(collectionSharePasswordEncryptionKey) ? 0 : 1)
  }
}

// Fail-closed: with billing enabled, an empty required setting stops the deployment during validation
// (see billing-settings-guard.bicep) instead of producing an API that cannot start - or, worse, one that
// quietly runs without billing.
module billingSettingsGuard 'billing-settings-guard.bicep' = if (googleBillingEnabled) {
  name: 'juple-${environmentName}-api-billing-settings-guard'
  params: {
    googleProductId: googleProductId
    googleBasePlanId: googleBasePlanId
    googlePubSubAudience: googlePubSubAudience
    googlePushServiceAccountEmail: googlePushServiceAccountEmail
    billingKeyVaultUri: billingKeyVaultUri
    billingEventsServiceBusNamespace: billingEventsServiceBusNamespace
  }
}

// Fail-closed Juple sign-in (see juple-sign-in-settings-guard.bicep): an incomplete configuration stops the deployment during validation
// instead of rolling out a revision that cannot start.
module jupleSignInSettingsGuard 'juple-sign-in-settings-guard.bicep' = if (jupleSignInOn) {
  name: 'juple-${environmentName}-api-juple-sign-in-guard'
  params: {
    billingKeyVaultUri: billingKeyVaultUri
    issuer: jupleSignInIssuer
    googleClientId: jupleSignInGoogleClientId
    appleServicesId: jupleSignInAppleServicesId
    appleBundleId: appleBundleId
    appleTeamId: jupleSignInAppleTeamId
    appleKeyId: jupleSignInAppleKeyId
    signingKeySecretNames: jupleSignInSigningKeySecretNames
    encryptionKeySecretNames: jupleSignInEncryptionKeySecretNames
    providerTokenKeys: jupleSignInProviderTokenKeys
    webRedirectUris: jupleSignInWebRedirectUris
    androidRedirectUris: jupleSignInAndroidRedirectUris
    iosRedirectUris: jupleSignInIosRedirectUris
  }
}

// The SQL connection string secret: a Key Vault reference (vault mode) or the supplied value (parameter mode).
// Same secret name in both modes, so the env secretRef below never changes.
var sqlConnectionStringSecret = sqlConnectionStringFromKeyVault
  ? {
      name: 'sql-connection-string'
      keyVaultUrl: '${billingKeyVaultUri}secrets/${sqlConnectionStringSecretName}'
      identity: managedIdentityResourceId
    }
  : {
      name: 'sql-connection-string'
      value: sqlConnectionString
    }

// Fail-closed connection string source (see ../app/sql-connection-source-guard.bicep): vault mode needs the vault
// URI and must not also receive a value; parameter mode needs the value. Only 0/1 flags reach the guard.
module sqlConnectionSourceVaultGuard './sql-connection-source-guard.bicep' = if (sqlConnectionStringFromKeyVault) {
  name: 'juple-${environmentName}-app-sql-source-vault-guard'
  params: {
    #disable-next-line BCP329
    keyVaultUriProvided: empty(billingKeyVaultUri) ? 0 : 1
    #disable-next-line BCP330
    plaintextConnectionStringSupplied: empty(sqlConnectionString) ? 0 : 1
  }
}

module sqlConnectionSourceParameterGuard './sql-connection-source-guard.bicep' = if (!sqlConnectionStringFromKeyVault) {
  name: 'juple-${environmentName}-app-sql-source-parameter-guard'
  params: {
    #disable-next-line BCP329
    connectionStringSupplied: empty(sqlConnectionString) ? 0 : 1
  }
}

resource containerApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: containerAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${managedIdentityResourceId}': {}
    }
  }
  properties: {
    environmentId: containerAppsEnvironmentId
    configuration: {
      activeRevisionsMode: 'Single'
      // External: an Android phone over the internet must reach this with no VPN. HTTPS is
      // terminated by Container Apps' own ingress - either the default *.azurecontainerapps.io
      // managed certificate, or, once customDomainName/managedCertificateName are set, the
      // existing Managed Certificate declared below (same pattern as ../web/main.bicep). The
      // container behind it only ever speaks plain HTTP on targetPort 8080 either way (see
      // backend/src/Juple.Api/Dockerfile).
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
        // Declared here (not left to a one-off `az containerapp hostname add` CLI call) because
        // ingress.customDomains is fully replaced - not merged - on every deployment of this
        // resource. A binding added only via CLI therefore disappears on the next plain Bicep
        // redeploy (e.g. a runtime env change) unless the binding is also expressed in the
        // template that owns this resource - see ../README.md's "Web custom domain" section for
        // the incident this exact pattern (copied from ../web/main.bicep) was introduced to fix.
        customDomains: hasCustomDomain
          ? [
              {
                name: customDomainName
                bindingType: 'SniEnabled'
                certificateId: managedCertificateResourceId
              }
            ]
          : []
      }
      // ACR pull via the Managed Identity's AcrPull role (granted in ../foundation/resources.bicep)
      // - no username/password secret of any kind.
      registries: [
        {
          server: acrLoginServer
          identity: managedIdentityResourceId
        }
      ]
      secrets: concat(
        [
          sqlConnectionStringSecret
        ],
        apiKeySecrets,
        billingSecrets,
        entraDeletionSecrets,
        jupleSignInSecrets
      )
    }
    template: {
      containers: [
        {
          name: 'juple-api'
          image: containerImage
          resources: {
            cpu: json(containerCpu)
            memory: containerMemory
          }
          env: concat([
            {
              // Never "Development" - see aspNetCoreEnvironment above.
              name: 'ASPNETCORE_ENVIRONMENT'
              value: aspNetCoreEnvironment
            }
            {
              name: 'ConnectionStrings__JupleDatabase'
              secretRef: 'sql-connection-string'
            }
            {
              name: 'PublicCollectionCursor__EncryptionKey'
              secretRef: 'public-collection-cursor-key'
            }
            {
              name: 'CollectionUnlockGrant__EncryptionKey'
              secretRef: 'collection-unlock-grant-key'
            }
            {
              name: 'CollectionSharePassword__EncryptionKey'
              secretRef: 'collection-share-password-key'
            }
            {
              // Deliberately no ConnectionStrings__BlobStorage - its absence is what makes
              // BlobServiceClientFactory.cs fall through to the ServiceUri + DefaultAzureCredential
              // (Managed Identity) path instead of a Shared Key connection string.
              name: 'BlobStorage__ServiceUri'
              value: storageBlobServiceUri
            }
            {
              // Not a secret - a public identifier (see managedIdentityClientId's description
              // above). Never pair this with AZURE_TENANT_ID/AZURE_CLIENT_SECRET - those belong to
              // Service Principal auth, which this app does not use.
              name: 'AZURE_CLIENT_ID'
              value: managedIdentityClientId
            }
            {
              name: 'BlobStorage__ContainerName'
              value: blobContainerName
            }
            {
              name: 'Authentication__EntraExternalId__Instance'
              value: entraInstance
            }
            {
              name: 'Authentication__EntraExternalId__TenantId'
              value: entraTenantId
            }
            {
              name: 'Authentication__EntraExternalId__ClientId'
              value: entraClientId
            }
            {
              name: 'Authentication__EntraExternalId__RequiredScope'
              value: entraRequiredScope
            }
            {
              // Not a secret. The API only SENDS to it (a post-commit wake-up signal per change, ids
              // only, bounded) - it never receives, and never calls FCM/APNs. Empty = no fast path.
              name: 'NotificationPipeline__ServiceBusNamespace'
              value: serviceBusNamespaceFqdn
            }
            {
              // Not a secret. Empty is a safe no-op (see publicWebBaseUrl's own description) -
              // always passed through as-is rather than conditionally omitted, so a redeploy
              // without an explicit value predictably resets to "unconfigured" instead of silently
              // keeping whatever a previous revision happened to have.
              name: 'PublicWeb__BaseUrl'
              value: publicWebBaseUrl
            }
          ], authenticatedWebEnv, mobileVersionPolicyEnv, termsEnv, billingEnv, entraDeletionEnv, observabilityEnv, diagnosticsEnv, startupWarmupEnv, adminWorkspaceEnv, expenseScopeEnv, jupleSignInEnv)
          probes: [
            {
              type: 'Liveness'
              httpGet: {
                path: '/health'
                port: 8080
              }
              initialDelaySeconds: 10
              periodSeconds: 30
              timeoutSeconds: 5
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: {
                path: readinessProbePath
                port: 8080
              }
              initialDelaySeconds: 5
              periodSeconds: 10
              timeoutSeconds: 5
              failureThreshold: 3
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
      }
    }
  }
}

output containerAppName string = containerApp.name
output containerAppFqdn string = containerApp.properties.configuration.ingress.fqdn
output containerAppHealthUrl string = 'https://${containerApp.properties.configuration.ingress.fqdn}/health'
