// Fail-closed: the Apple revocation retry of the blob cleanup Job (../blob-cleanup-job/main.bicep) is either fully configured or off.
// Only 0/1 flags and a count reach this module - never a value.
@minValue(1)
#disable-next-line no-unused-params
param keyVaultUriProvided int
@minValue(1)
#disable-next-line no-unused-params
param appleTeamIdProvided int
@minValue(1)
#disable-next-line no-unused-params
param appleKeyIdProvided int
@minValue(1)
#disable-next-line no-unused-params
param providerTokenKeyCount int
