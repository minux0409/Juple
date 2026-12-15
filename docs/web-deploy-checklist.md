# Web production deploy checklist (juple.co.kr)

Run after every Web deployment, on the real site, with screenshots submitted for the review.

## 약관 동의 screen (real `https://juple.co.kr`, signed in with an account that still has to agree)

- [ ] The subscription-management area is not shown at all (no title, no section, no extra spacing or dividers).
- [ ] No subscription-status button and no restore-purchase buttons (Google Play / App Store).
- [ ] No Google Play or App Store subscription-management links.
- [ ] Nothing is rendered below the 다음 button (the screen ends at the checkboxes and 다음).
- [ ] Dark mode, the language switch and an RTL language (for example Arabic) still lay out correctly.
- [ ] The real membership screen (내 페이지 > 구독) still shows the subscription state and its manage link.
- [ ] Screenshots of the production screen after the change are attached to the deployment record.

Background: the removal (commit `a0ee8b82`) was on `master` while the PROD Web revision `ca-juple-web-prod--inquiry-4fc067ac` (2026-12-11) still rendered the area; source fixes do not reach users until the Web image is deployed. Regression guard: `apps/web/tests/termsNoSubscription.test.ts`.
