using 'main.bicep'

// Production: one replica always warm so a subscription change is applied within about a second; KEDA adds replicas for bursts.
param environmentName = 'prod'
param minReplicas = 1
param maxReplicas = 4
param pollingIntervalSeconds = 15
param cooldownPeriodSeconds = 300

// Every value below uses the JUPLE_APP_PROD_* namespace - never the Dev worker's JUPLE_APP_* names - so a
// shell that still holds Dev values can never feed Dev settings into a Production deployment. None has
// a default: a missing one fails the build with BCP427.
//
// Explicit, never silent: Production billing is neither on nor off by omission. Set
// JUPLE_APP_PROD_GOOGLE_BILLING_ENABLED to 'true' or 'false' (any other value fails). When false the
// runtime is deployed inert (see main.bicep); the API must be given the same value.
param googleBillingEnabled = bool(readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_BILLING_ENABLED'))

param acrLoginServer = readEnvironmentVariable('JUPLE_APP_PROD_ACR_LOGIN_SERVER')
param containerAppsEnvironmentId = readEnvironmentVariable('JUPLE_APP_PROD_CONTAINER_APPS_ENVIRONMENT_ID')
param billingIdentityResourceId = readEnvironmentVariable('JUPLE_APP_PROD_BILLING_IDENTITY_RESOURCE_ID')
param billingIdentityClientId = readEnvironmentVariable('JUPLE_APP_PROD_BILLING_IDENTITY_CLIENT_ID')
param serviceBusNamespaceName = readEnvironmentVariable('JUPLE_APP_PROD_SERVICE_BUS_NAMESPACE_NAME')
param billingKeyVaultUri = readEnvironmentVariable('JUPLE_APP_PROD_BILLING_KEY_VAULT_URI')
// Production pins the exact image the API runs (the same digest variable as ../app/prod.bicepparam), never a tag.
param imageDigest = readEnvironmentVariable('JUPLE_APP_PROD_IMAGE_DIGEST')
// The SQL RUNTIME connection string is a Key Vault reference (secret sql-runtime-connection-string in the
// Production vault, built for the contained database user juple_runtime - never the administrator), resolved
// through this workload's managed identity. The deployer never reads or passes it: there is no environment
// variable for it, and a value supplied anyway is refused during validation
// (../app/sql-connection-source-guard.bicep). The administrator credential (jupleadmin, Key Vault secret
// sql-admin-password) is for migrations and operations only and has no path into a Production workload.
param sqlConnectionStringFromKeyVault = true
param googleProductId = readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_PRODUCT_ID')
param googleBasePlanId = readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_BASE_PLAN_ID')
param googleBasePlanIds = json(readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_BASE_PLAN_IDS', '[]'))
param googlePubSubAudience = readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_PUBSUB_AUDIENCE')
param googlePushServiceAccountEmail = readEnvironmentVariable('JUPLE_APP_PROD_GOOGLE_PUSH_SERVICE_ACCOUNT_EMAIL')

// Apple App Store billing - ON in Production (the live settings). The product ids, issuer and key id are public identifiers;
// the private key and the two handle keys are Key Vault secrets referenced by name (main.bicep's default names).
param appleBillingEnabled = true
param appleBundleId = 'com.juple.app'
param appleProductIds = ['com.juple.app.membership.monthly', 'com.juple.app.membership.yearly']
param appleIssuerId = 'cb27bb31-c1c8-4d08-bb15-09d9d2c1e257'
param appleKeyId = '49R7C6LZYM'
param appleAcceptSandbox = true
