# Earlier-member email and provider backfill (operator-run, one time)

Stores, for the EARLIER (Entra External ID) members of the production tenant, the address and the real sign-in provider that Microsoft
Graph reports, on `identity.ExternalIdentities` (`Email nvarchar(320) NULL`, `SignInProvider tinyint NULL`: 1 Email, 2 Google, 3 Apple).
The Admin user list shows and searches them; nothing else reads them. They are never an authentication, matching or merge input.

## What it does and never does

- Default is a **dry run**; `--execute` writes. Output is counts and a failure code only - never an address, an object id or a name.
- Reads the tenant's users once (`GET /users?$select=id,mail,identities&$top=999`, all pages, next-links only on graph.microsoft.com over https)
  with the permission and app registration account deletion already uses. No new app, permission or tenant setting.
- A row matches **only** on (`TenantId` = the configured tenant `EntraAccountDeletion__TenantId`, `ObjectId` = the Graph user id). Never on an address:
  two members with one address stay two members.
- Provider = what the directory states: federated issuer `google.com` -> Google; issuer starting `https://appleid.apple.com` -> Apple;
  an `emailAddress` identity -> Email. Anything else, or conflicting answers, stays **null (not confirmed)**. It is never derived from the
  address (a gmail.com address does not make a member "Google").
- Address = the `emailAddress` identity's value, else Graph `mail`; unusable values (no `@`, whitespace, > 320) are dropped.
- The whole directory is read before any write. A Graph failure (HTTP error, bad JSON, token) writes and deletes nothing. A value the directory
  did not give never overwrites a stored one; a second run reports `changed=0`.
- Only `Email` and `SignInProvider` change; `TenantId`, `ObjectId`, `UserId` and every sign-in path are untouched.
- Rows of other tenants (the previous tenant `30b18993`: 4 rows; unidentified ones) and the rows Juple's own sign-in creates (pseudo tenant `6a75706c...`)
  are only counted (`rowsOfOtherTenants`, `rowsOfJupleSignIn`) and stay "not readable". Reading the previous tenant needs an app registration
  and consent there - not done.

## Before running in PROD (each needs its own approval)

1. Apply migration `AddExternalIdentityDirectoryInfo` (two nullable columns, additive; old API revisions ignore them). Not applied to PROD yet.
2. Deploy the API image containing `--backfill-entra-identities` and the Admin that shows the new login labels. Not deployed.
3. Create a **manually triggered** Container Apps Job from the API image (existing jobs are schedule-triggered): args `--backfill-entra-identities`,
   `replicaTimeout` >= 600 s, retry 0, identity `id-juple-prod`, env as the API's `ConnectionStrings__JupleDatabase`, `EntraAccountDeletion__Enabled=true`,
   `__TenantId`, `__ClientId`, `__ClientSecret` (secret reference). The job does not exist.

## Procedure

1. Dry run: `--backfill-entra-identities`. Expect `rowsInTenant=19 matched=19 notInDirectory=0 wouldChange=19 providerNotConfirmed=0` for the
   current production tenant (19 members read-only on 2026-12-15; Graph listed 20 users, one has no Juple row: `directoryOnly=1`).
   `outcome Failed code=...` means nothing was written; fix the cause (for example `http_403` = consent/permission, `http_429` = wait) and repeat.
2. Review the counts. `emailNotAvailable` / `providerNotConfirmed` members keep showing "Entra (기존 인증)" / no address.
3. Execute: `--backfill-entra-identities --execute`; then run the dry run again: `wouldChange=0 changed=0`.
4. Admin > 사용자: earlier members show "Email / Google / Apple (기존 인증)" with the full address (copy button); search by part of an address.

## Privacy

The address is personal data held in addition to Entra. It lives on the identity row, so it is removed with the account
(`ON DELETE CASCADE`); no other table copies it; customer APIs never return another member's address (tests: `EmailExposureTests`).
Open item for the privacy review: disclosure and retention wording for this copy (same review as the trial ledger).

## Member count versus identity rows (read-only, PROD 2026-12-15)

`users.Users` has **25** rows and every user has exactly **one** `ExternalIdentities` row (no user has two, none has none), so 25 users = 25 rows.
Of these: 19 in the production tenant (`9cc10dba`, incl. the 1 Admin operator account), 4 in the previous tenant (`30b18993`), and 2 in Juple's own
sign-in pseudo tenant - the two Pilot Google/Apple test accounts, which also have a `SocialIdentities` row. Earlier (Entra) members therefore number
**23**, not 29; no row is restricted or pending deletion. "29" is not a count any table gives: the closest figure is the trial ledger's 30 entries,
which also remembers members who already deleted their accounts. Operator accounts: 1 (in the 19).
