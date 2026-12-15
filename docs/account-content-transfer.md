# Account content transfer (operator-run)

An operator-run, consented transfer of one person's **content** from their earlier (email / Microsoft Entra) Juple account to their new (Google / Apple) account. It exists for the handful of existing members who asked for it during the sign-in cutover (`docs/juple-sign-in-cutover.md`). It is a runtime mode of the API image, not an HTTP endpoint and not an admin screen.

**Status: implemented and tested locally; not deployed, migration not applied to PROD, never run against PROD data.** Everything below that says "PROD" is the procedure to follow once that is separately approved.

## What it will and will not do

- **Allowed:** an operator names two accounts (earlier Juple ID, new Juple ID) after confirming with the person that they want it. Nothing is ever matched by email or any other attribute, and authentication accounts are never moved or merged.
- **Never moved:** sign-in identities (`identity.ExternalIdentities`, `SocialIdentities`), provider tokens, sessions, push devices, trial / subscription / payment data (`billing.*`, the plan and trial columns of `users.Users`), the inbox (`notifications.*`), analytics, support, moderation and operator records (`admin.*`), profile fields, data export links, idempotency keys (`items.ItemSaveRequests`).
- **Moved:** saved links and their images, Collections (including trash, icon image, share link, share password and the lock flag, which live on the Collection row and keep their ids and `publicId`), links inside Collections (`AddedByUserId`), membership roles in other people's Collections, invitations / join requests / link proposals, comments and replies, comment likes, reactions, favorites, member locks, notification preferences, merge undo records, recently opened links, purchase *records* (`purchases.Purchases`, `purchases.RepeatPurchases` - the person's own optional purchase notes, not store purchases), friendships and their notes, blocks, and the person's lock password (see below).
- **Earlier-account rows other people point at** (a reply addressed to the earlier account, a block someone placed on it, membership rows the earlier account created, join-request resolver) are re-pointed to the new account in the other people's rows. Nothing else of other people is changed.
- **Never overwritten:** if the new account already has a conflicting row (same favorite / reaction / like / membership / friendship / block), the new account's row stays and the earlier account's duplicate is **left with the earlier account** (recorded as `Skipped`). Rows that would turn into a self reference (a friendship between the two accounts, an invitation from one to the other) are left too.
- **Stops (nothing changes) when it cannot continue safely:** `collectionNameConflict` (a Collection name the new account already uses), `newAccountParticipatesInEarlierCollections` (the new account is a member / invitee / requester of an earlier-owned Collection), `lockPasswordConflict`, `unexpectedBlobPrefix`, `operatorAccountsCannotBeTransferred`, `sourceIsNotAnEarlierAccount`, `sourceHasNoEarlierSignIn`, `targetIsNotASocialAccount`, `targetHasAnEarlierSignIn`, `accountAlreadyRestricted`, `transferAlreadyExists`, `sameAccount`, unknown ids.
- **The earlier account is not deleted.** After a completed transfer it stays signed-in-able but **write-restricted** (reuse is prevented); deleting it is a separate, deliberate step through the normal deletion flow, only after the person has checked the new account. Deleting it before the transfer would delete the content.

## Lock passwords

Collection locks use an ASP.NET Identity V3 PBKDF2 hash with the salt inside the string (`CollectionLockPasswordHasher`; one shared hasher object, no user id in the hash), so the hash can move unchanged and the same password keeps opening the Collection. The lock flag, version and the Collection's legacy hash live on the Collection row and move with it. The owner's password row (`collections.UserCollectionLockSettings`, primary key `UserId`) moves only if the new account has none. If the new account has a *different* lock password and anything is locked (or a member lock exists), the transfer stops with `lockPasswordConflict` - the owner's password always wins over a Collection's own hash, so continuing would silently change what opens a Collection. A lock is never removed or changed by the tool, and no password is ever read, printed or logged.

## Images

Image blobs are named `items/{userId}/...` and read access requires that prefix, so they are **copied** (never moved) to `items/{newUserId}/...` with the same remaining path (main, `.thumb.webp` thumbnail, Collection icon). Each copy is downloaded, hashed, uploaded with the same content type / cache control, read back and hashed again; length and SHA-256 must match, and an existing destination is accepted only if identical. The earlier originals stay until the earlier account is deleted (its deletion cleanup removes `items/{oldId}/`, which no longer holds anything the new account references - tested). A thumbnail that never existed is a warning (`sourceBlobMissing`), not a failure. Failure cleanup deletes only copies this run made *and* that no row references.

## Safety mechanics

1. **Dry run is the default** and is the real run followed by a rollback, so its counts, conflicts and verification are exactly what execute would do. It prints a **plan hash** (every moved / skipped row, the image manifest with sizes, the lock decision, both Juple IDs).
2. **Execute needs that hash** and a consent note. The hash is recomputed inside the final transaction; any change in between (a new link, a changed row) stops with `dataChangedSinceDryRun` and rolls back.
3. **Write guard on both accounts - the `Running` ledger record itself.** From the moment the record exists (before the first image copy) until the transfer ends, `AccountTransferGuardFilter` (a global MVC filter, one indexed lookup) answers every authenticated POST/PUT/PATCH/DELETE of **either** account with 423 `accountTransferInProgress`. Unlike the general 계정 이용 제한 this includes the paths that restriction deliberately allows: collection-lock password change and removal, profile, push devices, support, billing verify, member locks and **account deletion** (`DELETE /api/v1/account`). Always allowed: reads, `/api/v1/auth/*`, `POST /api/v1/users/me/bootstrap`, `/api/v1/admin*` (Admin Entra auth), anonymous endpoints (store notifications such as the Google RTDN), background jobs, and every other member. Admin-initiated deletion (`AdminMemberDeletionService`) refuses an account in a running transfer (`accountTransferInProgress`, the request stays open); the provider-initiated deletion (Apple consent revoked) is a compliance obligation and is **not** blocked - if it wins the race, the transfer stops with `accountNoLongerExists` before any row moves. A crash leaves the `Running` record, so the guard stays until `--recover` ends it (no permanent state is set mid-run). The general restriction is **not** used during the run and is never lifted by the tool. At completion, in the final transaction, the **earlier account is restricted** (`SourceRestrictedByTransfer`) and the new account is unaffected. `--drain-seconds` (default 10) waits after the record exists for requests already past the filter; a write that still slips in changes the plan hash or takes the row locks of the final transaction and stops the run (tested).
4. **One SERIALIZABLE transaction**: system-wide exclusive application lock (`sp_getapplock`), both account rows held (`UPDLOCK, HOLDLOCK`), every move written with `OUTPUT ... INTO` the ledger, then verification, then `Completed`. Any failure rolls the whole thing back.
5. **Verification inside the transaction:** rows still referencing the earlier account equal the recorded `Skipped` rows; every `Moved` row is at the new account; image rows of moved items no longer point at the earlier prefix; lock settings moved when decided; checksums of the two accounts' identity, plan / trial, store-purchase, grant, account-link, moderation, operator and idempotency rows are identical before and after. Any mismatch aborts and rolls back.
6. **No duplicate runs:** unique filtered indexes allow one live (`Running` / `Completed`) transfer per earlier account and per new account; the application lock serialises runs; a pair already transferred, or either account involved in another live transfer, is refused.
7. **Ledger** (`users.AccountContentTransfers`, `users.AccountContentTransferChanges`, no foreign keys to users so it survives their deletion): who / consent note, status, plan hash, restriction flags, lease, and for every row the table, row id, column, previous and new value, or the reason it was left. Ids and counters only - never titles, URLs, memos, names or credentials. The audit and the rollback are both this record.

## Recovery

| Situation | What is left | Action |
| --- | --- | --- |
| Failure or stop before the transaction (copy error, stale plan) | `Failed` record (guard ends), no data change, copies removed | Fix the cause, dry-run again |
| Failure inside the transaction | Everything rolled back; same as above | Same |
| Process killed / job timed out | `Running` record with an expiring lease (guard still active for both accounts), some copies, **no data change** (the transaction died with the process) | After the lease (30 min) expires: `--recover <transferId>` fails the record (guard ends) and removes unreferenced copies. A live lease is refused (`transferStillRunning`) |
| Completed, verified later | `Completed`, earlier account restricted | `--verify <transferId>` (read-only) reports `rollbackPossible:yes/no`, whether the earlier account still exists / is restricted and whether the new images exist |
| Wrong transfer completed | `Completed` | `--rollback <transferId> --note ...` restores exactly the recorded values, one row at a time. **Refused, with nothing changed,** when: the earlier or new account no longer exists (`earlierOrNewAccountDeleted`); any moved value changed since (`rollbackBlockedByLaterChanges`); the earlier account's original image blobs no longer exist (`earlierImagesNoLongerExist`, e.g. after deletion cleanup). It takes the same guard as a transfer: the checks run again inside a SERIALIZABLE transaction under the application lock and both account rows, and the earlier account's restriction is lifted only if the transfer set it. Copies at the new prefix stay. **After the earlier account is deleted there is no rollback** - so run `--verify`, and have the person confirm, before that deletion (a separate approval) |

Whole-database point-in-time restore is not part of this procedure; the record is the per-transfer recovery.

## Write paths reviewed

All authenticated changes of both accounts are blocked by the guard above, tested one by one for the paths the general restriction misses (collection lock, profile, push, support, billing, account deletion, member lock, items) and for the allowed ones (read, auth, bootstrap, anonymous), plus: other members are unaffected; after completion the new account works and the earlier one is restricted; a write that slipped in during the run stops it; an account deleted during the run stops it before any row moves.

**Other people** keep working during a transfer: their writes into a Collection being handed over wait for the few seconds of the transaction (row locks), then succeed against the same Collection (same id, same share link), now owned by the new account. Background jobs only touch rows by id and are unaffected.

**Not covered by a test:** real Azure Blob Storage (tests use Azurite); a second writer racing *inside* the final transaction beyond the slipped-in-write case.

## Dry run side effects

A dry run is the real run inside a SERIALIZABLE transaction that is rolled back. Outside SQL it does only blob HEAD requests: no blob is created or deleted (tested with counters and a container listing), no notification or external call, no restriction, no guard record (the ledger rows exist only inside the rolled-back transaction, transfer id 0). A killed dry run leaves nothing (tested). It briefly holds the application lock and row locks, which only delays writers.


## Procedure (per person, after the new sign-in is live and the person has signed in to the new account)

1. Confirm consent with the person directly. Get both Juple IDs from the person (Account page), never from an email match. Write down who confirmed and how (the `--note`, max 500 chars, no personal content).
2. Ask the person to close the old app (not relied on for safety; the server block is).
3. **Dry run:** `--transfer-account-content --from <EARLIER_ID> --to <NEW_ID>`. Read the `transfer.stop` lines first, then `transfer.rows` (moved / leftWithEarlierAccount), `transfer.blobs`, warnings. Resolve stops (rename a Collection, have the new account leave a Collection) and repeat.
4. Review the counts with the person ("N links, M Collections, X images"). Keep the `transfer.planHash`.
5. **Execute:** `--transfer-account-content --execute --from ... --to ... --note "<consent record>" --confirm-hash <planHash>` (optional `--drain-seconds N`). Exit code 0 completed, 2 stopped by a check (nothing changed), 1 failure (cleaned up; run `--recover` if the process was killed).
6. Check together: sign in to the new account, links, images, Collections, shared Collections, friends; open a locked Collection with the person's password.
7. Do **not** delete the earlier account yet. Delete it later, deliberately, through the normal flow, after the person confirms.
8. Failure at any point: do not edit data by hand; use `--recover` / `--rollback` and report.

How the mode is run in PROD is not set up: it needs a manually triggered Container Apps Job (same image as the API, command arguments above, the API's SQL and Blob identity, no secrets in the arguments) or an equivalent one-off execution, plus the EF migration `AddAccountContentTransfers` applied through the normal migration step. Neither is done; each needs its own approval.

## Verified / not verified

Verified (local SQL Server + Azurite, 27 integration tests in `AccountContentTransferIntegrationTests`): plain links and images, Collections and shared Collections, friends / notes / comments / reactions / likes / favorites / blocks / purchase records, locked Collections and password verification, new-account conflicts, name and membership stops, lock conflicts, image copy failure and cleanup, SQL failure rollback, process death and recovery, double and concurrent execution, stale plan hash, dry run side effects, the write guard (every gap path, both accounts, bystanders, completion, slipped-in write, deletion during the run), dry-run side effects, `--verify` and rollback refusals, old-account deletion and blob cleanup afterwards, rollback from the record, other members' data unchanged, missing thumbnail, blob copy verification.

Not verified: any PROD data or PROD infrastructure; Azure Blob Storage with managed identity (only Azurite); the Container Apps Job invocation; Azure SQL specifics (`sp_getapplock`, `OUTPUT INTO` and SERIALIZABLE are standard but only SQL Server 2022 container was used); behaviour with a person actively using the app during the drain window; the privacy-policy / consent wording for the transfer.


## PROD read-only inspection (2026-12-15, nothing changed)

- **Azure SQL** (`Juple`, Standard, geo-redundant backup): short-term PITR retention **7 days**, earliest restore point 2026-12-08. A PITR restore is a whole-database tool and not part of this procedure (it would also undo other members' changes). `sp_getapplock`, `OUTPUT INTO`, SERIALIZABLE and `CHECKSUM` are standard Azure SQL features; database compatibility level **170** (read-only query, 2026-12-15), `READ_COMMITTED_SNAPSHOT` **ON** and snapshot isolation ON in PROD. The tool's own locks (`sp_getapplock`, `UPDLOCK, HOLDLOCK`, SERIALIZABLE) work under RCSI; the untouched-data checksums read with `READCOMMITTED` and so see the last committed row versions. The local test database's RCSI setting was not compared with PROD, so the tests prove the logic but not PROD's isolation behaviour.
- **Blob Storage** (`item-images` container, shared-key access disabled): the API's user-assigned identity `id-juple-prod` (also used by the blob-cleanup job) holds `Storage Blob Data Contributor` on the storage account - enough for read, write and delete.
- **Paths:** original `items/{userId}/...main.webp`, thumbnail `.thumb.webp` next to it, collection icons `items/{ownerId}/collections/{id}/...`; reading requires the `items/{userId}/` prefix, so copies are made under the new account's prefix.
- **Manual run needs:** a manually triggered Container Apps Job (existing jobs use schedule triggers and `replicaTimeout` 240 s - too short, set at least 1800 s, retry 0), the API image, args `--transfer-account-content ...`, identity `id-juple-prod`, env `ConnectionStrings__JupleDatabase` (secret reference), `BlobStorage__ServiceUri`, `BlobStorage__ContainerName`, `AZURE_CLIENT_ID`; no other secrets. The job does not exist and was not created. The migration `AddAccountContentTransfers` is not applied to PROD.

## Remaining risks (final list)

- **Background jobs have no transfer guard.** The write guard is an HTTP filter. Workers and Jobs (push dispatch, notify worker, Instagram metadata retry, billing worker / reconcile, retention, blob cleanup) are not blocked. They touch rows by id and were reviewed as not changing the moved columns, but only the final transaction's plan-hash check and row locks - not a guard - catch a job that does change one.
- **Provider-initiated deletion is not blocked (Apple consent revoked).** It is a compliance obligation. If it deletes either account mid-run the transfer stops with `accountNoLongerExists` before any row moves, but copies already made are only removed by the failure cleanup / `--recover`, and the person's Apple deletion is not undone or delayed.
- **After the earlier account is deleted there is no rollback**; originals of its images may also be cleaned up then.
- **Real PROD never exercised:** Azure Blob with managed identity, Azure SQL under RCSI, the Container Apps Job, behaviour with a person actively using the app during the drain window.
- **Consent / privacy wording** for the transfer is not reviewed.
- Integration baseline: 53 failing tests are identical by name (and, for the 50 with a message, by reason) before and after this work - 40 need the RET environment, the rest fail on a clean HEAD (analytics, join, link-submission, one chart/KPI count).
