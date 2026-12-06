#!/usr/bin/env bash
# Static guard against the C1/03 defect class: the packaged desktop shipping a
# different asset set than the package test demands, or the launcher selecting a
# surface other than the M4 desktop.
#
# Runs on Linux with no PowerShell, no Windows and no dotnet publish. It reads the
# single source of truth from the scripts themselves instead of duplicating a list:
#   - eng/package.ps1      : the groups copied into the package
#   - eng/test-package.ps1 : the individual files the package test requires
#   - eng/start-package.ps1: the launch route the package ships
#
# Usage: audit-package-drift.sh [--self-test]
set -uo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)

# Extracts the quoted paths from a PowerShell `foreach ($runtimePath in @(...))` list.
extract_list() {
    local file=$1
    sed -n 's/.*foreach (\$runtimePath in @(\(.*\))) .*/\1/p' "$file" |
        tr ',' '\n' |
        tr -d " '\"" |
        sed '/^[[:space:]]*$/d'
}

# Every local file the shipped UI actually loads: the references in index.html plus
# the transitive ES-module imports they pull in. This is the real shipping closure;
# the hand-maintained list in test-package.ps1 is only a subset of it.
ui_closure() {
    local ui=$1
    local -a queue=() seen=()
    local ref current dir imported

    while IFS= read -r ref; do
        [[ -n $ref ]] && queue+=("$ref")
    done < <(grep -oE '(src|href)="[^"]+"' "$ui/index.html" 2>/dev/null |
             sed 's/.*="//; s/"$//' | grep -vE '^(https?:|#|data:|//)' | sort -u)

    local i=0
    while (( i < ${#queue[@]} )); do
        current=${queue[$i]}
        i=$((i + 1))
        current=${current#./}
        [[ " ${seen[*]} " == *" $current "* ]] && continue
        seen+=("$current")
        [[ $current == *.js ]] || continue
        dir=$(dirname -- "$current")
        while IFS= read -r imported; do
            [[ -z $imported ]] && continue
            imported=${imported#./}
            if [[ $dir == "." ]]; then queue+=("$imported"); else queue+=("$dir/$imported"); fi
        done < <(grep -hoE 'from "\./[^"]+"' "$ui/$current" 2>/dev/null |
                 sed 's/from "//; s/"$//')
    done

    printf '%s\n' "${seen[@]}"
}

audit() {
    local root=$1 label=$2 failed=0 path group first
    local package_ps1="$root/eng/package.ps1"
    local test_ps1="$root/eng/test-package.ps1"
    local launcher_ps1="$root/eng/start-package.ps1"
    local ui="$root/integrations/t3/desktop-ui"

    for f in "$package_ps1" "$test_ps1" "$launcher_ps1"; do
        if [[ ! -f $f ]]; then
            printf 'FAIL %s missing %s\n' "$label" "${f#"$root"/}"
            return 1
        fi
    done

    local -a copied required
    mapfile -t copied < <(extract_list "$package_ps1")
    mapfile -t required < <(extract_list "$test_ps1")

    if [[ ${#copied[@]} -eq 0 ]]; then
        printf 'FAIL %s package.ps1 copy list could not be parsed\n' "$label"; failed=1
    fi
    if [[ ${#required[@]} -eq 0 ]]; then
        printf 'FAIL %s test-package.ps1 required list could not be parsed\n' "$label"; failed=1
    fi

    # 1. Every file the package test demands must exist in the source tree.
    for path in "${required[@]}"; do
        if [[ -s "$ui/$path" ]]; then
            printf 'PASS %s source has %s\n' "$label" "$path"
        else
            printf 'FAIL %s package test requires %s but the source has no such non-empty file\n' "$label" "$path"
            failed=1
        fi
    done

    # 2. Everything required must be reachable from a group the packager copies.
    #    A required file under a group that is never copied can never ship.
    for path in "${required[@]}"; do
        first=${path%%/*}
        if [[ " ${copied[*]} " == *" $first "* ]]; then
            continue
        fi
        printf 'FAIL %s %s is required by the package test but the packager does not copy the %s group\n' \
            "$label" "$path" "$first"
        failed=1
    done
    if (( failed == 0 )); then
        printf 'PASS %s every required file falls under a copied group (%s)\n' "$label" "${copied[*]}"
    fi

    # 3. The packaged launcher must still select the M4 desktop view.
    if grep -q "'--m4-desktop'" "$launcher_ps1"; then
        printf 'PASS %s launcher selects --m4-desktop\n' "$label"
    else
        printf 'FAIL %s launcher no longer selects --m4-desktop\n' "$label"
        failed=1
    fi

    # 4. The UI's real shipping closure — index.html plus transitive module imports —
    #    must be complete and reachable from a copied group. test-package.ps1's hand
    #    list is only a subset: it does not name announce.js, which main.js imports.
    local closure_count=0
    while IFS= read -r path; do
        [[ -z $path ]] && continue
        closure_count=$((closure_count + 1))
        if [[ ! -s "$ui/$path" ]]; then
            printf 'FAIL %s UI loads %s but the source has no such non-empty file\n' "$label" "$path"
            failed=1
        fi
        first=${path%%/*}
        if [[ " ${copied[*]} " != *" $first "* ]]; then
            printf 'FAIL %s UI loads %s from the %s group the packager does not copy\n' \
                "$label" "$path" "$first"
            failed=1
        fi
    done < <(ui_closure "$ui")
    if (( closure_count == 0 )); then
        printf 'FAIL %s could not resolve the UI shipping closure\n' "$label"; failed=1
    elif (( failed == 0 )); then
        printf 'PASS %s shipping closure complete (%s files: index.html + imports)\n' "$label" "$closure_count"
    fi

    # 5. The package test's required list must actually cover the module files, so a
    #    dropped import fails the Windows package test rather than the user's first launch.
    local missing_from_test=0 imported_file
    while IFS= read -r path; do
        [[ $path == *.js ]] || continue
        [[ $path == js/* ]] || continue
        if [[ " ${required[*]} " != *" $path "* ]]; then
            printf 'FAIL %s %s ships but test-package.ps1 does not verify it\n' "$label" "$path"
            missing_from_test=1
        fi
    done < <(ui_closure "$ui")
    if (( missing_from_test == 0 )); then
        printf 'PASS %s test-package.ps1 verifies every shipped module\n' "$label"
    else
        failed=1
    fi

    return "$failed"
}

self_test() {
    local temp fixture failed=0
    temp=$(mktemp -d "${TMPDIR:-/tmp}/audit-drift.XXXXXX") || return 1
    trap 'rm -rf -- "$temp"' RETURN

    # Fixture A: consistent checker scripts and a complete UI tree -> must pass.
    fixture="$temp/good"
    mkdir -p "$fixture/eng" "$fixture/integrations/t3/desktop-ui"/{styles,js,fixtures/review}
    printf '<html><link rel="stylesheet" href="styles/app.css"><script type="module" src="js/main.js"></script></html>\n' > "$fixture/integrations/t3/desktop-ui/index.html"
    printf 'a{}\n' > "$fixture/integrations/t3/desktop-ui/styles/app.css"
    printf 'b{}\n' > "$fixture/integrations/t3/desktop-ui/styles/tokens.css"
    printf 'x\n' > "$fixture/integrations/t3/desktop-ui/js/main.js"
    printf '{}' > "$fixture/integrations/t3/desktop-ui/fixtures/review/active.json"
    printf "    foreach (\$runtimePath in @('index.html', 'styles', 'js', 'fixtures')) {\n" > "$fixture/eng/package.ps1"
    printf "foreach (\$runtimePath in @('index.html', 'styles/tokens.css', 'js/main.js', 'fixtures/review/active.json')) {\n" > "$fixture/eng/test-package.ps1"
    printf "Start-Process -FilePath \"x/Desktop.exe\" -ArgumentList @('--m4-desktop', \$pipe)\n" > "$fixture/eng/start-package.ps1"
    printf 'SELF-TEST consistent fixture\n'
    if audit "$fixture" 'SELF-TEST'; then
        printf 'PASS SELF-TEST consistent tree accepted\n'
    else
        printf 'FAIL SELF-TEST consistent tree rejected\n'; failed=1
    fi

    # Fixture B: the packager stops copying the js group while the test still demands it.
    fixture="$temp/drift-group"
    cp -a "$temp/good" "$fixture"
    printf "    foreach (\$runtimePath in @('index.html', 'styles', 'fixtures')) {\n" > "$fixture/eng/package.ps1"
    printf 'SELF-TEST group-drift fixture\n'
    if audit "$fixture" 'SELF-TEST' >/dev/null 2>&1; then
        printf 'FAIL SELF-TEST group drift was accepted\n'; failed=1
    else
        printf 'PASS SELF-TEST group drift rejected\n'
    fi

    # Fixture C: a required file disappears from the source tree.
    fixture="$temp/drift-missing"
    cp -a "$temp/good" "$fixture"
    rm -f "$fixture/integrations/t3/desktop-ui/js/main.js"
    printf 'SELF-TEST missing-file fixture\n'
    if audit "$fixture" 'SELF-TEST' >/dev/null 2>&1; then
        printf 'FAIL SELF-TEST missing required file was accepted\n'; failed=1
    else
        printf 'PASS SELF-TEST missing required file rejected\n'
    fi

    # Fixture D: the launcher silently switches to another surface.
    fixture="$temp/drift-route"
    cp -a "$temp/good" "$fixture"
    printf "Start-Process -FilePath \"x/Desktop.exe\" -ArgumentList @('--legacy-dashboard', \$pipe)\n" > "$fixture/eng/start-package.ps1"
    printf 'SELF-TEST route-drift fixture\n'
    if audit "$fixture" 'SELF-TEST' >/dev/null 2>&1; then
        printf 'FAIL SELF-TEST launch route drift was accepted\n'; failed=1
    else
        printf 'PASS SELF-TEST launch route drift rejected\n'
    fi

    # Fixture E: a module the UI imports is shipped but absent from test-package.ps1's
    # list — the exact announce.js hole this audit was written to find.
    fixture="$temp/drift-unverified"
    cp -a "$temp/good" "$fixture"
    printf 'import { announce } from "./announce.js";\n' > "$fixture/integrations/t3/desktop-ui/js/main.js"
    printf 'export const announce = 1;\n' > "$fixture/integrations/t3/desktop-ui/js/announce.js"
    printf 'SELF-TEST unverified-module fixture\n'
    if audit "$fixture" 'SELF-TEST' >/dev/null 2>&1; then
        printf 'FAIL SELF-TEST a shipped module missing from the package test was accepted\n'; failed=1
    else
        printf 'PASS SELF-TEST shipped-but-unverified module rejected\n'
    fi

    if (( failed == 0 )); then
        printf 'SUMMARY self-test PASS\n'; return 0
    fi
    printf 'SUMMARY self-test FAIL\n'; return 1
}

if [[ ${1-} == --self-test ]]; then
    [[ $# -eq 1 ]] || { printf 'Usage: %s [--self-test]\n' "${BASH_SOURCE[0]}" >&2; exit 2; }
    self_test; exit $?
elif [[ $# -ne 0 ]]; then
    printf 'Usage: %s [--self-test]\n' "${BASH_SOURCE[0]}" >&2; exit 2
fi

printf 'Packaged desktop drift audit\n'
self_status=0; self_test >/dev/null 2>&1 || self_status=1
audit "$ROOT" 'SOURCE' || source_status=$?
source_status=${source_status:-0}
if (( source_status == 0 && self_status == 0 )); then
    printf 'SUMMARY source audit PASS; self-test PASS\n'; exit 0
fi
printf 'SUMMARY source audit %s; self-test %s\n' \
    "$([[ $source_status == 0 ]] && printf PASS || printf FAIL)" \
    "$([[ $self_status == 0 ]] && printf PASS || printf FAIL)"
exit 1
