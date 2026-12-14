# npm dependency audit (2026-12-14)

`npm audit` of `apps/mobile`, `apps/web` and `apps/admin`, before and after the compatible-range updates. Nothing was excluded from the scan, `npm audit fix --force` was not used, and React, React Native and the native libraries were not upgraded across a major version.

## Result

| App | Before (all / without dev) | After (all / without dev) |
| --- | --- | --- |
| mobile | critical 3, high 19, moderate 37 / critical 3, high 17, moderate 6 | high 1, moderate 28 / high 1, moderate 3 |
| web | critical 1, high 3, moderate 7 / high 1 | 0 / 0 |
| admin | critical 1, moderate 7 / 0 | 0 / 0 |

Counts include packages flagged only because they depend on a vulnerable one. "Without dev" is npm's dependency graph, not what ships: most of the mobile ones are React Native's build and dev-server tooling.

**What actually reached users** (checked against the source map of the Android release bundle): `decode-uri-component`, through React Navigation's parsing of deep-link query strings - a crafted link could freeze the app. The React Navigation minor update removes it. The other flagged packages in the bundle before were wrappers flagged through the `firebase` JavaScript chain, whose vulnerable parts are not bundled. After the update the bundle holds no vulnerable package; `react-native-svg` is listed only because of `css-what`, which is not bundled.

## Remaining (mobile)

| Package | Severity | Where it runs | Why not fixed | Exploitable in Juple |
| --- | --- | --- | --- | --- |
| `image-size` 1.2.1 (GHSA-5p2g-fcmc-qvqq, GHSA-w3rx-r6r6-pgpr: endless loop on a crafted JXL / HEIF / ICNS file) | high | Metro, at build time on the developer's machine | fixed only in 2.0.3+, a breaking API; `metro@0.87` requires `^1.0.2`. Goes away with the Metro of a later React Native | only by committing a malicious image to the repository; a build would hang. Not in the app |
| `css-what` 6.2.2 (GHSA-2xp8-p559-r942, GHSA-4x64-245j-54h4, GHSA-9j36-46c5-8qff) | moderate | `react-native-svg`'s CSS selector helper, not imported by the app | npm's only offer is a major downgrade of `react-native-svg` | no |
| `glob` 7 (GHSA-c6wh-w8c3-cv3g) | moderate | Jest | needs a different major of Jest | no, tests only |

## Fixed

Versions are before -> after. "dev" = not reachable from production dependencies. All are transitive; the only `package.json` changes are three React Navigation minors (bottom-tabs 7.22.1, native 7.5.3, native-stack 7.21.2) and an `overrides` entry `@grpc/grpc-js ^1.14.7` (Firebase's JS SDK pins an old line; the app does not bundle it).

| Package | Severity | Version | Used by | Advisories | Trigger |
| --- | --- | --- | --- | --- | --- |
| cross-spawn (all three apps) | critical | 7.0.6 -> 7.1.2 | CLI and lint tooling | GHSA-ghv9-86vm-4v8m, GHSA-m6qr-m48x-3xhh, GHSA-w3gc-668g-rf8f | spawning a Windows batch file with untrusted arguments |
| shell-quote | critical | 1.10.0 -> 1.12.0 | React Native CLI | GHSA-pqg4-j6r4-53mv | quoting an untrusted token |
| websocket-driver | critical | 0.7.5 -> 0.8.3 | Firebase JS SDK (not bundled) | GHSA-7487-9gcw-9w8w and 7 more | a malicious WebSocket peer |
| @grpc/grpc-js | high | 1.9.16 -> 1.14.7 | Firebase JS SDK (not bundled) | GHSA-f596-whhp-79r4, GHSA-m9gg-hp2v-232j | a gRPC server / client |
| body-parser, compression, ws, qs | high / moderate | minor updates | Metro dev server | GHSA-27r3-jxmh-p828, GHSA-vc2v-76pw-4v95, GHSA-37g9-w4hg-h9qr, GHSA-4mjr-xmp4-gh2g | requests to the local dev server |
| decode-uri-component | high | 0.2.2 -> removed | React Navigation (in the app) | GHSA-qr28-fpjm-wq7f, GHSA-vcc3-ghjq-m6fr | a crafted deep link |
| joi, js-yaml, launch-editor, re2js, terser, fast-xml-parser | high / moderate | patch / minor | CLI, Metro, Babel, Firebase JS | see `npm audit` | untrusted input to build tools |
| brace-expansion, minimatch, zod, typescript-eslint | high / moderate | patch / minor (dev) | lint and test tooling | GHSA-6j4f-fj2g-mc7p, GHSA-c859-jr93-m5j4, GHSA-mrhx-c7xc-m3w5 | untrusted patterns or input |
| source-map-js (web) | high | 1.2.1 -> 1.3.0 | PostCSS at build time | GHSA-68fv-2mgg-jv7q | a crafted source map |

Backend: `dotnet list package --vulnerable --include-transitive` reports none.
