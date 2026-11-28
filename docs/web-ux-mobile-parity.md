# Web / Mobile UX parity — 2026-11-29

## Scope

Web UI and its tests only; no Mobile/Backend implementation, dependency or database schema changes.

- Home / Archive selection: Change collection, Copy links, Share links, Delete. Existing membership-add and deletion endpoints remain unchanged.
- Share: one visible compose dialog offers native Web Share when supported, email and WhatsApp. Native cancellation is not reported as failure; no copy-only substitute and no external submission without the person choosing a destination.
- Link details: persistent editable title border, wrapping textarea (Enter saves; Shift+Enter inserts a line break), plain source row, consistent source actions and read-only shared-link layout. Another participant's private fields are never fetched.
- Collections: only search and its equal-height view switch stay sticky. Filters scroll away. Selection has no bulk favorite action; per-card stars remain. A single collection exposes its permitted manage menu. Mixed removal confirms once and uses DELETE collection for unlocked owned collections, DELETE collaborator membership for others. Locked owned collections still require their normal password flow; skipped counts are disclosed. Failed items stay selected.
- Collection content: continuous newest-first cursor paging in every view, retaining visit grants, content gates, notification read marking and removal signals. Stale paging results are discarded.
- Friends: sticky list search, lookup hint inside the existing lookup card, narrow-screen action wrapping.
- Membership: no monthly/yearly plan card; store marks reuse existing Sidebar marks; trial explanation is integrated into the server-reported status row.
- Support: remove the unrelated Welcome/manual-agreement entry, retaining legal pages and the actual authentication/API-error agreement entry.
- Consent: explicit Korean-original selection in the current UI language; fetch/accept the displayed approved version/language/hash, clear checks when the document changes, preserve age/auth checks and existing-subscription rights. Optional close/back preserves the current route; required mode is not bypassed by Back.
- Help: 12 sections and 35 applicable topics based on the Mobile guide. Native-only Quick Save, swipe actions and Android/home shortcuts are excluded. Web selection guidance is authored in all 17 languages; existing tours remain.

## Operational notice change (not a source-code migration)

Existing notice ID 2 was saved through the authenticated PROD Admin UI in all 17 languages. It is explicitly labelled as an archived pre-launch announcement, retains its original Korean text after the historical/current-policy explanation, and links to membership notice ID 3. Original creation/publication dates and existing read state remain; important/pinned flags are off. ID 3 was not edited. Admin list confirmed 17/17 languages and the original creation date.

## Validation

- Web tests: 1,034 passed, zero failed. Updated obsolete source-shape assertions for intentional UX changes; permission, grant, individual reporting, approved-document and purchase guards remain.
- TypeScript: passed. ESLint: zero errors; existing NoticesView cleanup-ref warning remains.
- Mobile-string generation and consent-document source parity: passed. Approved legal documents/versions were not edited.
- Production Web Docker build: passed; final deployment image is rebuilt from the committed source.
- Isolated Production-mode browser fixture, synthetic data only: KO/EN/AR consent; explicit original selection; age unchecked blocks Next; mixed delete/leave partial failure; multi-link compose destinations; sticky collection/friend search; continuous links; title/source layout; 320/393/1280 widths and light/dark samples. This is not a claim of exhaustive device/browser coverage or a real external share transmission.
- No destructive end-user operations, purchase, restoration or trial initialization was exercised against PROD.

## Enforcement / rollout

Observed PROD before deployment: Billing program enabled, current terms 2026-11-27, global terms enforcement false. Preserve these actual live values; do not restore historical pre-launch settings.

Global enforcement stays OFF. Admin controllers use the global consent filter without a blanket terms exemption; the final Admin/legacy-client behavior under enforcement ON has not been demonstrated. Real existing-account / non-Korean production acceptance and return-path QA is also required before enabling it. This round does not silently add an Admin authentication bypass, accept on behalf of users, approve translations or change minimum app versions.

Deployment: Web image only, preserving existing environment/secret references and Single revision mode. API is unchanged. Roll back to the captured pre-deployment Web digest if health/public-page/authentication smoke checks fail. DB, TrialLedger, memberships, billing records and app-store builds are outside this deployment.
