// Dev parameters for ./main.bicep (the Instagram metadata retry Job). Same readEnvironmentVariable() convention as
// ../app/dev.bicepparam: live identifiers and the SQL connection string come from the deployer's shell, never this file.
//
//   $env:JUPLE_APP_ACR_LOGIN_SERVER / JUPLE_APP_CONTAINER_APPS_ENVIRONMENT_ID / JUPLE_APP_MANAGED_IDENTITY_RESOURCE_ID
//   $env:JUPLE_APP_IMAGE_TAG = '<already-pushed juple-api tag>'
//   $env:JUPLE_APP_SQL_CONNECTION_STRING = '<the Dev connection string already live on the Job>'
//   az deployment group create --resource-group rg-juple-dev --parameters infra/azure/instagram-metadata-retry-job/dev.bicepparam
using 'main.bicep'

// The Dev environment was torn down on 2026-12-09 (cost reduction; docs/dev-environment-teardown.md). These parameters are kept so it can be
// rebuilt, but rebuilding recreates paid resources, so the deployment refuses to compile unless the operator explicitly confirms by setting
// JUPLE_CONFIRM_DEV_REBUILD=dev (the value IS the environment name). Never set it in a shared shell profile or in CI.
param environmentName = readEnvironmentVariable('JUPLE_CONFIRM_DEV_REBUILD')

// Off day to day (cost review 2026-10-14: an every-minute execution was ~₩11k/month, the largest single Dev cost, and Production does not
// deploy this Job). The Job stays, as a Manual-trigger Job: set true here and redeploy - ideally with the API's current image tag - for
// Instagram metadata testing, or run one pass with `az containerapp job start`.
param scheduleEnabled = false

param acrLoginServer = readEnvironmentVariable('JUPLE_APP_ACR_LOGIN_SERVER')
param containerAppsEnvironmentId = readEnvironmentVariable('JUPLE_APP_CONTAINER_APPS_ENVIRONMENT_ID')
param managedIdentityResourceId = readEnvironmentVariable('JUPLE_APP_MANAGED_IDENTITY_RESOURCE_ID')
param imageTag = readEnvironmentVariable('JUPLE_APP_IMAGE_TAG')
param sqlConnectionString = readEnvironmentVariable('JUPLE_APP_SQL_CONNECTION_STRING')
