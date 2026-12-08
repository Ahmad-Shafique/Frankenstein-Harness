#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd -- "${SCRIPT_DIR}/../../.." && pwd)"
cd "$REPO_ROOT"

tsc \
  --target ES2022 \
  --module ES2022 \
  --moduleResolution bundler \
  --strict \
  --skipLibCheck \
  --forceConsistentCasingInFileNames \
  --rewriteRelativeImportExtensions \
  --declaration false \
  --sourceMap false \
  --rootDir integrations/t3/accessibility \
  --outDir integrations/t3/desktop-ui/js/accessibility \
  integrations/t3/accessibility/core/announcer-policy.ts \
  integrations/t3/accessibility/core/focus-return-stack.ts \
  integrations/t3/accessibility/core/jump-anchoring.ts \
  integrations/t3/accessibility/core/motion-preference.ts \
  integrations/t3/accessibility/core/strings.ts \
  integrations/t3/accessibility/web/announcer.ts \
  integrations/t3/accessibility/web/focus-return.ts \
  integrations/t3/accessibility/web/jump-to-latest.ts \
  integrations/t3/accessibility/web/reduced-motion.ts
