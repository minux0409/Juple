// Dev parameters for ./main.bicep. Nothing is deployed by this file existing; Application Insights does
// not exist in Dev today, and creating it is a separate, approved step.
using 'main.bicep'

// The Dev environment was torn down on 2026-12-09 (cost reduction; docs/dev-environment-teardown.md). These parameters are kept so it can be
// rebuilt, but rebuilding recreates paid resources, so the deployment refuses to compile unless the operator explicitly confirms by setting
// JUPLE_CONFIRM_DEV_REBUILD=dev (the value IS the environment name). Never set it in a shared shell profile or in CI.
param environmentName = readEnvironmentVariable('JUPLE_CONFIRM_DEV_REBUILD')

// Live Dev Service Bus namespace (read-only confirmed): the Foundation output "serviceBusNamespaceName".
param serviceBusNamespaceName = 'sb-juple-dev-lg4zigc62h2qg'

// The on-call mailbox. Supplied at deploy time - not committed.
param alertEmailAddress = readEnvironmentVariable('JUPLE_MONITORING_ALERT_EMAIL')

// Dev's Container Apps exist, so their metric alerts can be created in the same deployment.
param containerAppAlertsEnabled = true
