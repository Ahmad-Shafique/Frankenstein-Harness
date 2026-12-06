#!/usr/bin/env bash
set -uo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
UI_REL='integrations/t3/desktop-ui'
ASSET_GROUPS=(index.html styles js fixtures)

audit_assets() {
    local base=$1 label=$2 path group failed=0
    for group in "${ASSET_GROUPS[@]}"; do
        path="$base/$group"
        if [[ $group == index.html ]]; then
            if [[ -f $path && -s $path ]]; then
                printf 'PASS %s %s\n' "$label" "$group"
            else
                printf 'FAIL %s %s (missing or empty file)\n' "$label" "$group"
                failed=1
            fi
        elif [[ -d $path ]] && find "$path" -type f -size +0c -print -quit | grep -q .; then
            printf 'PASS %s %s\n' "$label" "$group"
        else
            printf 'FAIL %s %s (missing directory or no non-empty files)\n' "$label" "$group"
            failed=1
        fi
    done
    return "$failed"
}

self_test() {
    local temp complete missing status failed=0 group
    temp=$(mktemp -d "${TMPDIR:-/tmp}/audit-desktop-package.XXXXXX") || return 1
    trap 'rm -rf -- "$temp"' RETURN
    complete="$temp/complete/$UI_REL"
    missing="$temp/missing/$UI_REL"
    for group in "${ASSET_GROUPS[@]}"; do
        if [[ $group == index.html ]]; then
            mkdir -p -- "$complete" "$missing"
            printf '<!doctype html>\n' > "$complete/$group"
            printf '<!doctype html>\n' > "$missing/$group"
        else
            mkdir -p -- "$complete/$group" "$missing/$group"
            printf 'fixture\n' > "$complete/$group/probe.txt"
            printf 'fixture\n' > "$missing/$group/probe.txt"
        fi
    done
    printf 'SELF-TEST complete fixture\n'
    audit_assets "$complete" 'SELF-TEST' || failed=1
    # Negative control 1: a required directory removed.
    rm -rf -- "$missing/styles"
    printf 'SELF-TEST missing-directory fixture\n'
    if audit_assets "$missing" 'SELF-TEST'; then
        printf 'FAIL SELF-TEST missing directory was accepted\n'
        failed=1
    else
        printf 'PASS SELF-TEST missing directory rejected\n'
    fi
    # Negative control 2: the required file removed (its own branch, never exercised above).
    rm -f -- "$missing/index.html"
    printf 'SELF-TEST missing-file fixture\n'
    if audit_assets "$missing" 'SELF-TEST'; then
        printf 'FAIL SELF-TEST missing file was accepted\n'
        failed=1
    else
        printf 'PASS SELF-TEST missing file rejected\n'
    fi
    # Negative control 3: an empty directory is not an asset.
    : > "$missing/fixtures/probe.txt"
    rm -f -- "$missing/fixtures/probe.txt"
    printf 'SELF-TEST empty-directory fixture\n'
    if audit_assets "$missing" 'SELF-TEST'; then
        printf 'FAIL SELF-TEST empty directory was accepted\n'
        failed=1
    else
        printf 'PASS SELF-TEST empty directory rejected\n'
    fi
    if (( failed == 0 )); then
        printf 'SUMMARY self-test PASS\n'
        return 0
    fi
    printf 'SUMMARY self-test FAIL\n'
    return 1
}

if [[ ${1-} == --self-test ]]; then
    if [[ $# -ne 1 ]]; then
        printf 'Usage: %s [--self-test]\n' "${BASH_SOURCE[0]}" >&2
        exit 2
    fi
    self_test
    exit $?
elif [[ $# -ne 0 ]]; then
    printf 'Usage: %s [--self-test]\n' "${BASH_SOURCE[0]}" >&2
    exit 2
fi

source_dir="$ROOT/$UI_REL"
printf 'Desktop package source asset audit\n'
if self_test; then
    self_status=0
else
    self_status=1
fi
if audit_assets "$source_dir" 'SOURCE'; then
    source_status=0
else
    source_status=1
fi

if [[ $(uname -s) == Linux ]]; then
    printf 'SKIP dotnet publish (net9.0-windows requires EnableWindowsTargeting on Linux)\n'
else
    printf 'SKIP dotnet publish (package publishing is performed by eng/package.ps1)\n'
fi

if (( source_status == 0 && self_status == 0 )); then
    printf 'SUMMARY source audit PASS; self-test PASS\n'
    exit 0
fi
printf 'SUMMARY source audit %s; self-test %s\n' \
    "$([[ $source_status == 0 ]] && printf PASS || printf FAIL)" \
    "$([[ $self_status == 0 ]] && printf PASS || printf FAIL)"
exit 1
