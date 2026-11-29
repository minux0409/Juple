# Web workspace design review

Baseline: `2efff7ba4e89c9158365efcf5fcc2230519d7370` (master).

## Changes in this round

- Preserve the Juple logo, violet action color, existing navigation and short interactive feature guides.
- Use a 224px desktop sidebar, a 224–256px settings rail, a 1440px workspace limit, 16px card corners and denser grid gaps. Existing phone/tablet breakpoints and collapsed navigation remain.
- Unify wrapping and interaction states for actions, settings rows, notices, empty/error states and modal content. Keep keyboard focus, Escape, scroll containment and selection state.
- Correct the duplicate `--text-secondary` token: the typography value previously overwrote a color alias. Font sizes now use `--text-secondary-size`; colors continue using the semantic color token.
- At phone widths, place Collection list actions below the identity row. An owner's action buttons previously reduced the name column to 0px at 320px; the corrected Arabic fixture measured a 129px name column.
- Allow long translated paragraphs to wrap. A Japanese customer-center sentence previously overflowed its 296px content area.
- Carry the selected language from customer center, signed-out login and public welcome into legal document links. Show the existing native language labels in the legal language selector.

No API contract, ownership rule, database model, legal text/approval, consent version, billing policy or native Mobile source is changed.

## Requested twelve-item checklist

These behaviors were already implemented before this round; retain them instead of rewriting working features.

| Request | Implementation / verification scope |
| --- | --- |
| 1. Change Collection / copy / share / delete | `LinkSelection.tsx`, `LinkShareDialog.tsx`; unit tests and synthetic two-link share dialog, email/WhatsApp fallback, Escape preserving selection |
| 2. Editable title outline / unboxed source actions | Common detail styles; synthetic title border measured 1px without focus |
| 3. Sticky Collection search and view switch | `StickyControls`, `CollectionsView`; existing scrolling/view logic retained; responsive browser rendering |
| 4. Collection ownership menus and mixed removal | `useCollectionSelection`, `selectionRules`; existing tests retain delete/leave partitioning and partial failure checks; no PROD removal |
| 5. Continuous Collection feed | `CollectionLinks`; existing newest-first, pagination and unlock-grant tests retained |
| 6. Own/shared detail alignment | `ItemDetailContent`, `SharedItemContent`; synthetic rendering of both; permission differences retained |
| 7. Share in Collection link selection / no bulk report | Existing selection tests retained; individual reporting remains |
| 8. Sticky Friends search | Existing Friends page and sticky controls retained; narrow and desktop rendering |
| 9. ID lookup hint with form | Existing Friends lookup card retained |
| 10. Membership status and store icons | Existing `SubscriptionSection` retained; no Web purchase or invented expiry/price; synthetic rendering only |
| 11. Historical service notice | Previously updated historical ID 2 retained; prior Admin observation showed 17/17 languages. No notice write in this round; ID 3 untouched |
| 12. Customer-center entry cleanup | Unrelated agreement entry remains removed; customer-center legal links now preserve language |

## Consent and help

- Keep explicit Korean-original selection, version/hash/language validation, all three required checks and existing consent records.
- Preserve the currently deployed global enforcement setting; this task does not change the setting or create consent records.
- Keep the five short interactive guides on the original page. Detailed help remains a separate category route with 12 sections and Web-supported topics in the existing 17-language dictionaries.

## Validation

- Web suite after token/link changes: 1,036 passed, 0 failed.
- TypeScript passed. ESLint: 0 errors, 1 pre-existing `NoticesView` ref-cleanup warning.
- Production-mode synthetic browser checks: Home, Archive, Collections, Friends, guides, membership, customer center, notices, trash, own/shared detail, Collection links and error/empty states.
- Checked 1280px Korean/light, 320px Arabic/RTL/light and 393px English/dark; checked all 17 customer-center legal-link language parameters. Narrow Collection names and Japanese wrapping required corrective follow-up.
- Actual create/edit/delete, account deletion, purchase, restore and notices were not exercised against PROD user data. Existing relevant unit tests cover these contracts; do not interpret visual checks as live destructive-operation tests.
- Production Docker image must be built from the final source and confirmed healthy before switching traffic. Keep the pre-deployment Web image for rollback; API deployment is not required.

## Figma: earlier access failure (superseded by Web V2 below)

Target: https://www.figma.com/design/MoDJB74fjAemNjN0fySM4n

Both session creation and metadata access returned that the connected account does not have edit access. No Figma screens, components, tokens or editable layers were created or modified. Existing Figma content was not replaced, and production user content was not uploaded.

This records the earlier round only. The account connection was subsequently corrected and editable designs were created; see Web V2 below.

## Operational boundaries

Preserve the current API image, consent version, minimum app versions, billing setting, secret references and all user data. Do not redeploy Admin, Worker or Jobs. The protected untracked instructions, log and DB audit report are excluded from commits.

## Figma-first Web V2

Baseline: `e475dcf8184d80ccfbbc47806acc2a91c9a94d3b`.

Design file: https://www.figma.com/design/MoDJB74fjAemNjN0fySM4n?node-id=7-2

Editable frames created before the corresponding Web changes:

- `7:2`: desktop Home, horizontal exact-count overview, saved-link work column and shortcut rail.
- `7:55`: desktop Archive.
- `7:97`: desktop Collections.
- `7:144`: desktop Friends layout study; its new two-column lookup arrangement is not implemented in this release. Existing Friends behavior is retained.
- `7:187`: desktop Settings, compact menu beside a profile form.
- `7:233`: mobile Home.

The file contains reusable navigation, primary-action, link-row and Collection-tile components, plus Light/Dark color variables, spacing and corner tokens. The official repository brand image was imported through a synthetic local page; no production user content was uploaded. The temporary raw capture was removed after the asset and layout reference were used. Existing reference frames remain.

The desktop Home composition was visually inspected. After the mobile brand/overview refinement, the Starter-plan MCP call limit prevented another Figma screenshot and further screen/state authoring. These six frames are not a complete specification of every dialog, error state or phone screen. They remain editable, rather than flattened page screenshots.

### Source implementation

- Move the existing exact-count summary above the Home columns without changing its API or missing-count behavior.
- Use a quiet neutral canvas, 12px workspace cards, solid violet primary actions and separate favorite/recent surfaces.
- Give the Home shortcut rail 320px on large windows; below 1200px put it underneath, then stack its sections on phones.
- Replace the full-height Settings rail with a 216px sticky menu card on desktop. Existing routes, subscription visibility, logout confirmation and deletion access remain.
- Use denser Collection cover proportions and a responsive 240px minimum grid column. Keep ownership and pending-request behavior.
- On narrow saved-link rows, place site/adder metadata under the title, use a two-line title and retain the separate original-link action and selection check.
- Preserve the five short interactive feature guides and all existing legal/consent, membership and billing behavior.

### Verification

- Final Web suite: 1,036 passed, 0 failed. Two initial failures were assertions of the intentionally replaced layout/palette; their expectations now cover the new layout. The related suite passed 92/92.
- TypeScript passed; ESLint has 0 errors and the existing single NoticesView cleanup warning.
- Production Web Docker build passed from the final application sources.
- Actual Chrome synthetic rendering: wide Home, Arabic RTL Collections, 393px Home, 320px dark Home, 1280px light/dark Settings and 393px Settings. The narrow-title defect was observed and then visually confirmed fixed. Settings used the real menu/profile components with only the temporary fixture's pathname set to `/me`; no production profile was edited.
- Remaining screens retain the prior round's verification evidence; do not interpret source assertions as fresh runtime verification of every screen.
- No live saves, edits, removals, consents, purchases or restores were performed. API, Admin, Mobile, database and operational policy settings are outside this release.

The API's existing billing/enforcement values are currently enabled and its consent version is `2026-11-27`. These were observed as existing deployment state, not changed by the redesign. Preserve the actual current settings rather than applying historical disabled values from older instructions.
