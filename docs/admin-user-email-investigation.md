# Admin user list: emails and sign-in provider of earlier (Entra) members - read-only investigation (2026-12-15)

Nothing was changed: no permission, no database write, no email stored. Addresses were not printed.

| Question | Finding |
| --- | --- |
| Bulk read via Microsoft Graph | Possible. One `GET /users?$select=id,mail,identities` (paged, 999) returned all 20 users of the production tenant. |
| Exact match to Juple members | Exact by object id: `ExternalIdentities.ObjectId` = Graph `id`. 19 of 19 Juple rows of tenant `9cc10dba` matched; no email matching is involved or allowed. |
| Address and real provider | Available from `identities`: `emailAddress` (address), or `federated` with issuer `google.com` / `https://appleid.apple.com<tenant>`. Of the 19: 17 email, 1 Google, 1 Apple; all 19 have an address. |
| Graph permission | The existing deletion app registration (client in the customer tenant, same one the API already uses) holds `User.ReadWrite.All` - it can already read these fields. No new permission is needed. |
| Previous tenant (`30b18993`, 4 members) | Not readable: the registration and its secret exist only in `9cc10dba`. Reading them needs an app registration + consent in that tenant (not done). |
| Other identities | 2 rows are in tenant `6a75706c...` (not one of our two Entra tenants; origin not identified here). Juple has 25 Entra identity rows in total (19 + 4 + 2), so "29 members" is not a count this table can confirm. Only 19 can be resolved today. |
| Apple private relay | Social (new-auth) Apple accounts already store the relay address in `SocialIdentities.Email` and the Admin shows it as stored. For Entra-federated Apple members, Graph's address was not inspected here. |
| Admin authentication | Unaffected: the Admin list reads Juple tables only; nothing here touches the Admin Entra login. |

**Update:** option 1 was approved and implemented (code, additive migration, one-time backfill mode, runbook - none applied to PROD): see `entra-identity-backfill-runbook.md`, which also explains the 25 vs 29 difference.

## Options (need an approval)

1. **Store the address in Juple** (a nullable column on `ExternalIdentities`, filled once by an operator-run read-only backfill from Graph, and on each sign-in afterwards). Search and list stay one SQL query; no Graph call per row. Needs a migration, a privacy review (it is personal data) and a retention rule, plus the data-export / deletion paths.
2. **Live Graph lookup for the visible page** only (max 20 calls, cached). Allowed by the permission, but it is per-row external calls (N+1 in spirit), cannot be searched server-side, and adds an outage dependency to the Admin. Not recommended.
3. **Do nothing:** keep showing "Entra (기존 인증)" without an address (current behaviour).

Never link or merge members by address. The sign-in provider of an earlier member is shown as "Entra (기존 인증)" until option 1 stores the real provider.
