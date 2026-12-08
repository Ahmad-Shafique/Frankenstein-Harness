# T3 license and notice manifest (Milestone 4, card A0)

What the pinned T3 upstream code licenses oblige us to do, what its trademark
policy forbids, what third-party notices the upstream tree ships, and which
notice file our packages must carry. Pin: `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`
(see [README.md](README.md)).

## 1. Upstream license: MIT

Upstream root `LICENSE` is the MIT License, "Copyright (c) 2026 T3 Tools Inc."
(verbatim text at the pin:
<https://github.com/pingdotgg/t3code/blob/9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb/LICENSE>).

Obligations on us when we reuse, adapt or redistribute any of it:

1. **Include the copyright and permission notice** in all copies or substantial
   portions of the Software — in source distributions and inside the packaged
   Windows/Android products (see the notice file requirement in section 4).
2. Keep our own additions documented as local adaptations
   ([MODULE-MANIFEST.md](MODULE-MANIFEST.md)) so downstream reviewers can tell
   upstream bytes from Frankenstein Harness changes.
3. No other conditions. The license is permissive: use, copy, modify, merge,
   publish, distribute, sublicense and sell are all granted, with the software
   provided "AS IS" and no liability for the upstream authors.

## 2. Trademark constraints (upstream `TRADEMARK.md`)

The MIT license covers the **source code only**. It grants no rights to T3
Tools, Inc.'s trademarks, trade names, trade dress or branding. At the pin,
`TRADEMARK.md` states:

Protected marks include the names **T3 Code**, **T3 Connect**, **T3 Tools**,
the **T3** wordmark and logos, application icons (including everything under
upstream `assets/` and the `T3Wordmark`), visual trade dress, and the official
domains (`t3.codes`, `app.t3.codes`) and store listings.

For our fork:

- **Use our own branding.** The Frankenstein Harness identity stays on the shell,
  window titles, icons, package metadata and store listings. Remove/replace T3
  wordmarks, logos and app icons wherever reused UI or the T3-derived Android
  client ships.
- **Make the derivation unmistakably unofficial.** Product documentation and
  the shipped notice state, in plain text, that this project is derived from
  the T3 Code source and is not affiliated with, endorsed by, or maintained by
  T3 Tools, Inc.
- **Factual attribution only.** "An unofficial fork based on the T3 Code source
  code" is the permitted form. No T3 logos or wordmarks, no "T3" in our product
  name or domain, no implied official status.
- Practical consequence already applied: the A0 spike and later C1 desktop UI
  carry Frankenstein Harness chrome and redraw or omit T3 brand glyphs; vendor
  wordmarks and T3-specific artwork are not copied into our packages.

## 3. Upstream third-party license inventory

At the pin, the repository ships generated third-party notices under
`third-party-licenses/spdx/v3.28.0/` (root script
`scripts/sync-third-party-license-notices.ts`, npm script `licenses:sync`).
The directory contains these SPDX license texts:

| SPDX file | License |
|---|---|
| `Apache-2.0.json` | Apache License 2.0 |
| `BSD-2-Clause.json` | BSD 2-Clause |
| `BSD-3-Clause.json` | BSD 3-Clause |
| `CC0-1.0.json` | CC0 1.0 |
| `ISC.json` | ISC |
| `MIT.json` | MIT |
| `OFL-1.1.json` | SIL Open Font License 1.1 |
| `Unlicense.json` | Unlicense |

All eight are permissive licenses. Summary of the obligations they add when the
corresponding code is redistributed:

- **Apache-2.0**: keep the license text and all copyright notices; state
  significant changes; do not use contributor trademarks; NOTICE file
  requirements carry over.
- **BSD-2/3-Clause**: keep copyright + license + disclaimer in redistributions;
  the 3-clause variant adds "do not use contributor names for promotion".
- **MIT / ISC / Unlicense / CC0**: keep the notice; otherwise unrestricted
  (CC0/Unlicense effectively public-domain dedications).
- **OFL-1.1**: fonts stay under their license when bundled; font renaming rules
  of the OFL apply to modified versions.

Upstream also carries vendored tarballs and patches (`patches/`, e.g.
`apps/web/deps/pierre-words-*.tgz`,
`apps/mobile/deps/react-native-enriched-markdown-*.tgz`); any package that
ships those upstream artifacts must ship their notices too.

## 4. The notice file our packages must ship

The Windows package and the Android APK that reuse T3-derived code ship a
bundled **THIRD-PARTY-NOTICES** document containing, at minimum:

1. The verbatim upstream MIT `LICENSE` text (copyright "T3 Tools Inc.") plus a
   factual attribution line, e.g.:
   "This product includes software derived from the T3 Code project
   (https://github.com/pingdotgg/t3code), revision
   9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb, licensed under the MIT License.
   This project is unofficial and is not affiliated with or endorsed by
   T3 Tools, Inc."
2. The upstream SPDX third-party license set (the eight permissive texts in
   section 3) for the dependencies actually redistributed.
3. The WebView2 SDK/runtime attribution line used by the Windows host
   (Microsoft WebView2, distributed under its own terms) and any other
   non-T3 dependencies A0/C1 introduce.

The file lives with each package's payload (Windows: alongside the app
binaries; Android: packaged as an asset). F1's release acceptance
(M4-12) checks that both package hashes were built from a tree containing it.
Card A0's spike does not ship a package, so the notice obligation activates
from C1's first packaged candidate onward; this manifest is the source for its
content.

## 5. Verification at the pin

```bat
:: license and trademark docs at the pin
type F:\Harnesses\vendor\t3code\LICENSE
type F:\Harnesses\vendor\t3code\TRADEMARK.md
dir F:\Harnesses\vendor\t3code\third-party-licenses\spdx\v3.28.0
```

Observed at acquisition (4 December 2026): MIT text with "Copyright (c) 2026
T3 Tools Inc."; TRADEMARK.md as summarized above; exactly the eight SPDX files
listed in section 3.
