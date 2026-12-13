#!/usr/bin/env bash
set -euo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
ARCHIVE=""
EVIDENCE_DIR=""

while (($#)); do
  case "$1" in
    --archive)
      (($# >= 2)) || { echo "FAIL --archive requires a tarball path." >&2; exit 2; }
      ARCHIVE=$2
      shift 2
      ;;
    --evidence-dir)
      (($# >= 2)) || { echo "FAIL --evidence-dir requires an output directory." >&2; exit 2; }
      EVIDENCE_DIR=$2
      shift 2
      ;;
    -h|--help)
      cat <<'EOF'
Usage: test-linux-cleanroom-podman.sh [--archive <tarball>] [--evidence-dir <dir>]
Builds and runs the Debian clean-room package test with rootless Podman.
EOF
      exit 0
      ;;
    *)
      echo "FAIL unknown option: $1" >&2
      exit 2
      ;;
  esac
done

if [[ -z "$ARCHIVE" ]]; then
  ARCHIVE=$(find "$ROOT/artifacts/evidence/LINUX-APP" -maxdepth 2 -type f \
    -name 'FrankensteinHarness-*-linux-x64.tar.gz' 2>/dev/null | sort | tail -n 1 || true)
fi
[[ -n "$ARCHIVE" && -f "$ARCHIVE" ]] || { echo "FAIL no Linux package tarball was found." >&2; exit 2; }
ARCHIVE=$(cd -- "$(dirname -- "$ARCHIVE")" && pwd -P)/$(basename -- "$ARCHIVE")

if ! command -v podman >/dev/null 2>&1; then
  echo "FAIL rootless Podman is not installed." >&2
  exit 127
fi
if [[ -z "$EVIDENCE_DIR" ]]; then
  EVIDENCE_DIR="$ROOT/artifacts/evidence/LINUX-APP/cleanroom-$(git rev-parse --short HEAD)"
fi
mkdir -p -- "$EVIDENCE_DIR/xvfb"
EVIDENCE_DIR=$(cd -- "$EVIDENCE_DIR" && pwd -P)

PODMAN_INFO="$EVIDENCE_DIR/podman-info.log"
if ! podman info --format '{{.Host.Security.Rootless}}' >"$PODMAN_INFO" 2>&1; then
  cat "$PODMAN_INFO" >&2
  echo "FAIL Podman is unavailable in this user context."
  exit 1
fi
ROOTLESS=$(tr -d '[:space:]' <"$PODMAN_INFO")
if [[ "$ROOTLESS" != "true" ]]; then
  echo "FAIL Podman is not running rootless (reported: $ROOTLESS)." >&2
  exit 1
fi
echo "PASS rootless Podman verified"

PULL_LOG="$EVIDENCE_DIR/podman-pull.log"
set +e
timeout --verbose --signal=TERM --kill-after=10s 90s podman pull docker.io/library/debian:bookworm-slim >"$PULL_LOG" 2>&1
PULL_STATUS=$?
set -e
if (( PULL_STATUS != 0 )); then
  cat "$PULL_LOG" >&2
  if (( PULL_STATUS == 124 )); then
    echo "BLOCKED-CONTAINER-REGISTRY: base image pull timed out after 90 seconds; exact last output is in $PULL_LOG."
  else
    echo "BLOCKED-CONTAINER-REGISTRY: podman pull exited $PULL_STATUS; exact pull error is in $PULL_LOG."
  fi
  exit 20
fi
cat "$PULL_LOG"

CONTEXT=$(mktemp -d /tmp/fh-cleanroom-context.XXXXXX)
IMAGE="fh-cleanroom-$(git rev-parse --short HEAD)-$$"
CAPTURE="$EVIDENCE_DIR/xvfb/AA-14-xvfb.png"
BUILD_LOG="$EVIDENCE_DIR/podman-build.log"
RUN_LOG="$EVIDENCE_DIR/podman-run.log"
cleanup() {
  local rc=$?
  rm -rf -- "$CONTEXT"
  podman image rm "$IMAGE" >/dev/null 2>&1 || true
  exit "$rc"
}
trap cleanup EXIT

mkdir -p "$CONTEXT/eng/package" "$CONTEXT/eng" "$CONTEXT/integrations/t3"
if [[ ! -s /etc/ssl/certs/ca-certificates.crt ]]; then
  echo "FAIL host CA bundle is unavailable at /etc/ssl/certs/ca-certificates.crt." >&2
  exit 1
fi
cp "$ARCHIVE" "$CONTEXT/FrankensteinHarness.tar.gz"
cp /etc/ssl/certs/ca-certificates.crt "$CONTEXT/cleanroom-ca-bundle.crt"
cp "$ROOT/eng/package/Containerfile.cleanroom" "$CONTEXT/Containerfile.cleanroom"
cp "$ROOT/eng/test-linux-package.sh" "$CONTEXT/eng/test-linux-package.sh"
cp "$ROOT/eng/package/package.py" "$CONTEXT/eng/package/package.py"
cp -a "$ROOT/integrations/t3/desktop-ui" "$CONTEXT/integrations/t3/desktop-ui"

BUILD_PROXY_ARGS=()
for proxy_name in HTTP_PROXY HTTPS_PROXY NO_PROXY; do
  lower_proxy_name=${proxy_name,,}
  proxy_value=${!lower_proxy_name:-${!proxy_name:-}}
  if [[ -n "$proxy_value" ]]; then
    BUILD_PROXY_ARGS+=(--build-arg "$proxy_name=$proxy_value" --build-arg "$lower_proxy_name=$proxy_value")
  fi
done

if ! podman build --network=host --pull=never "${BUILD_PROXY_ARGS[@]}" \
    -t "$IMAGE" -f "$CONTEXT/Containerfile.cleanroom" "$CONTEXT" >"$BUILD_LOG" 2>&1; then
  cat "$BUILD_LOG" >&2
  echo "FAIL clean-room image build after the Debian base image pull succeeded (see $BUILD_LOG)." >&2
  exit 1
fi
cat "$BUILD_LOG"

if ! podman run --rm --network=none \
    -e "FH_XVFB_CAPTURE_PATH=/evidence/AA-14-xvfb.png" \
    -v "$EVIDENCE_DIR/xvfb:/evidence" "$IMAGE" >"$RUN_LOG" 2>&1; then
  cat "$RUN_LOG" >&2
  echo "FAIL clean-room package verification (see $RUN_LOG)." >&2
  exit 1
fi
cat "$RUN_LOG"
if [[ -s "$CAPTURE" ]]; then
  echo "SCREENSHOT $CAPTURE"
else
  echo "PENDING-DESKTOP-SESSION: no Xvfb screenshot was produced."
fi
echo "CLEANROOM_LOG $RUN_LOG"
