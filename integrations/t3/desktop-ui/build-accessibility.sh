#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd -- "${SCRIPT_DIR}/../../.." && pwd)"
cd "$REPO_ROOT"

if (( $# > 1 )); then
  echo "Usage: $0 [output-directory]" >&2
  exit 2
fi

OUTPUT_DIR=${1:-integrations/t3/desktop-ui/js/accessibility}
if ! command -v tsc >/dev/null 2>&1; then
  echo "FAIL TypeScript compiler not found; install TypeScript 6.0.3 (npm install --global typescript@6.0.3)" >&2
  exit 127
fi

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
  --outDir "$OUTPUT_DIR" \
  integrations/t3/accessibility/core/announcer-policy.ts \
  integrations/t3/accessibility/core/focus-return-stack.ts \
  integrations/t3/accessibility/core/jump-anchoring.ts \
  integrations/t3/accessibility/core/motion-preference.ts \
  integrations/t3/accessibility/core/strings.ts \
  integrations/t3/accessibility/web/announcer.ts \
  integrations/t3/accessibility/web/focus-return.ts \
  integrations/t3/accessibility/web/jump-to-latest.ts \
  integrations/t3/accessibility/web/reduced-motion.ts
