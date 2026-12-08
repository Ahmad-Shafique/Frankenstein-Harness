#!/usr/bin/env bash
# Select an installed SDK matching the version pinned in global.json.

resolve_pinned_dotnet() {
  local repo=$1
  local pinned_sdk candidate requested resolved sdk_list path_dir
  local -a requested_candidates=() candidates=() path_dirs=()
  local -A seen=()

  pinned_sdk=$(sed -nE 's/.*"version"[[:space:]]*:[[:space:]]*"([^"]+)".*/\1/p' "$repo/global.json" | head -n 1)
  if [[ -z "$pinned_sdk" ]]; then
    echo "FAIL could not read the pinned .NET SDK version from $repo/global.json" >&2
    return 2
  fi

  if [[ -n "${DOTNET:-}" ]]; then
    requested_candidates+=("$DOTNET")
  fi
  if [[ -n "${HOME:-}" ]]; then
    requested_candidates+=("$HOME/.dotnet/dotnet" "$HOME/.dotnet/dotnet.exe")
  fi

  IFS=: read -r -a path_dirs <<< "${PATH:-}"
  for path_dir in "${path_dirs[@]}"; do
    [[ -n "$path_dir" ]] || path_dir=.
    requested_candidates+=("$path_dir/dotnet" "$path_dir/dotnet.exe")
  done

  for requested in "${requested_candidates[@]}"; do
    resolved=''
    if [[ -f "$requested" && -x "$requested" ]]; then
      resolved=$requested
    elif resolved=$(command -v -- "$requested" 2>/dev/null); then
      :
    fi
    if [[ -n "$resolved" && -x "$resolved" && -z "${seen[$resolved]+present}" ]]; then
      seen[$resolved]=1
      candidates+=("$resolved")
    fi
  done

  for candidate in "${candidates[@]}"; do
    if ! sdk_list=$("$candidate" --list-sdks 2>/dev/null); then
      printf 'SDK discovery could not query %s\n' "$candidate" >&2
      continue
    fi
    if awk -v required="$pinned_sdk" '$1 == required { found = 1 } END { exit !found }' <<<"$sdk_list"; then
      DOTNET_BIN=$candidate
      printf 'PASS .NET SDK selected version=%s path=%s\n' "$pinned_sdk" "$DOTNET_BIN"
      return 0
    fi
    printf 'SDK mismatch at %s. Required %s, installed %s\n' \
      "$candidate" "$pinned_sdk" "$(awk '{ printf "%s%s", separator, $1; separator = ", " }' <<<"$sdk_list")" >&2
  done

  printf 'FAIL .NET SDK %s pinned by %s is unavailable in DOTNET, HOME/.dotnet, and PATH candidates.\n' \
    "$pinned_sdk" "$repo/global.json" >&2
  return 127
}
