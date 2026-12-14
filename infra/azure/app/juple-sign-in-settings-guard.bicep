// Resource-less guard for Juple's own sign-in (deployed only when jupleSignInMode is not Disabled, see main.bicep): the deployment fails during
// validation, before anything changes, when a setting the API cannot start without is missing. Nothing is created or output. Only
// public identifiers and Key Vault secret NAMES are received - never a key or a secret.
targetScope = 'resourceGroup'

@minLength(1)
#disable-next-line no-unused-params
param billingKeyVaultUri string

@minLength(1)
#disable-next-line no-unused-params
param issuer string

@minLength(1)
#disable-next-line no-unused-params
param googleClientId string

@minLength(1)
#disable-next-line no-unused-params
param appleServicesId string

@minLength(1)
#disable-next-line no-unused-params
param appleBundleId string

@minLength(1)
#disable-next-line no-unused-params
param appleTeamId string

@minLength(1)
#disable-next-line no-unused-params
param appleKeyId string

@minLength(1)
#disable-next-line no-unused-params
param signingKeySecretNames array

@minLength(1)
#disable-next-line no-unused-params
param encryptionKeySecretNames array

@minLength(1)
#disable-next-line no-unused-params
param providerTokenKeys array

@minLength(1)
#disable-next-line no-unused-params
param webRedirectUris array

@minLength(1)
#disable-next-line no-unused-params
param androidRedirectUris array

@minLength(1)
#disable-next-line no-unused-params
param iosRedirectUris array
