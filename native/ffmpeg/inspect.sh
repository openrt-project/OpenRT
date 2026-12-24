#!/usr/bin/env bash
# Looks at finished library files and fails when one is outside what the game promises. build.sh runs it where the
# tools for the target are.
# usage: inspect.sh <target> <folder> <library>...
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
# shellcheck source=release.conf
. "$here/release.conf"

target=$1
folder=$2
shift 2
failures=0

fail() {
    printf '[ERROR] ERR_FFMPEG_FILE: %s\n' "$*" >&2
    failures=$((failures + 1))
}

is_ours() {
    case " $all " in *" $1 "*) return 0 ;; *) return 1 ;; esac
}
all="$*"

inspect_linux() {
    local file=$1 dynamic needed library newest headers symbols
    dynamic=$(objdump -p "$folder/$file")
    needed=$(echo "$dynamic" | awk '$1 == "NEEDED" { print $2 }')
    for library in $needed; do
        case $library in
            libc.so.6 | libm.so.6 | libpthread.so.0 | libdl.so.2 | librt.so.1 | ld-linux*) ;;
            *) is_ours "$library" || fail "$file needs $library, which is not part of glibc" ;;
        esac
    done
    [ "$(echo "$dynamic" | awk '$1 == "SONAME" { print $2 }')" = "$file" ] || fail "$file is not named as its SONAME says"
    if grep -qE '^ *(RPATH|RUNPATH|TEXTREL) ' <<<"$dynamic"; then fail "$file has a search path or code that is patched at load"; fi
    # FLAGS 0x8 and FLAGS_1 0x1 both mean that every symbol is bound at load, after which the table is read-only.
    headers=$(readelf -W -d -l -S "$folder/$file")
    grep -qE 'BIND_NOW|Flags: .*NOW' <<<"$headers" || fail "$file does not bind its symbols at load"
    grep -q 'GNU_RELRO' <<<"$headers" || fail "$file has no read-only relocations"
    grep -q 'GNU_STACK.* RW ' <<<"$headers" || fail "$file asks for an executable stack"
    if grep -q ' \.symtab ' <<<"$headers"; then fail "$file is not stripped"; fi
    symbols=$(objdump -T "$folder/$file")
    newest=$(grep -o 'GLIBC_[0-9][0-9.]*' <<<"$symbols" | sed 's/GLIBC_//' | sort -u -V | tail -n 1)
    [ "$(printf '%s\n%s\n' "$newest" "$GLIBC_MAX" | sort -V | tail -n 1)" = "$GLIBC_MAX" ] || fail "$file needs glibc $newest, newer than $GLIBC_MAX"
    case $file in
        libavcodec.*) grep -q __stack_chk_fail <<<"$symbols" || fail "$file was built without stack protection" ;;
    esac
    echo "[INFO] $file: $(wc -c <"$folder/$file") bytes, glibc $newest, needs ${needed//$'\n'/ }"
}

inspect_windows() {
    local file=$1 headers imports library machine flag
    if [ "$target" = win-x64 ]; then machine=AMD64; else machine=ARM64; fi
    headers=$(llvm-readobj --file-headers "$folder/$file")
    imports=$(llvm-readobj --coff-imports "$folder/$file" | awk '$1 == "Name:" { print $2 }')
    grep -q "IMAGE_FILE_MACHINE_$machine " <<<"$headers" || fail "$file is not for $machine"
    for flag in DYNAMIC_BASE HIGH_ENTROPY_VA NX_COMPAT GUARD_CF; do
        grep -q "IMAGE_DLL_CHARACTERISTICS_$flag " <<<"$headers" || fail "$file lacks $flag"
    done
    grep -qE 'SymbolCount: 0$' <<<"$headers" || fail "$file is not stripped"
    for library in $imports; do
        # The api-ms-win-crt files are the C library that is part of Windows 10 and 11.
        case $(echo "$library" | tr '[:upper:]' '[:lower:]') in
            kernel32.dll | bcrypt.dll | api-ms-win-*.dll) ;;
            *) is_ours "$library" || fail "$file needs $library, which Windows does not bring" ;;
        esac
    done
    echo "[INFO] $file: $(wc -c <"$folder/$file") bytes, imports ${imports//$'\n'/ }"
}

inspect_mac() {
    local file=$1 arch needed library minimum
    if [ "$target" = osx-x64 ]; then arch=x86_64; else arch=arm64; fi
    [ "$(lipo -archs "$folder/$file" | tr -d ' ')" = "$arch" ] || fail "$file is not for $arch alone"
    [ "$(otool -D "$folder/$file" | tail -n 1)" = "@loader_path/$file" ] || fail "$file is not named @loader_path/$file"
    needed=$(otool -L "$folder/$file" | tail -n +2 | awk '{ print $1 }')
    for library in $needed; do
        case $library in
            /usr/lib/libSystem.B.dylib) ;;
            @loader_path/*) is_ours "${library#@loader_path/}" || fail "$file needs $library, which is not beside it" ;;
            *) fail "$file needs $library" ;;
        esac
    done
    minimum=$(otool -l "$folder/$file" | awk '$2 == "LC_BUILD_VERSION" { found = 1 } found && $1 == "minos" { print $2; found = 0 }')
    [ "$minimum" = "$MACOS_MIN" ] || fail "$file needs macOS $minimum, not $MACOS_MIN"
    codesign --verify --strict "$folder/$file" || fail "$file has no valid seal"
    case $file in
        libavcodec.*) grep -q ___stack_chk_fail <<<"$(nm -u "$folder/$file")" || fail "$file was built without stack protection" ;;
    esac
    echo "[INFO] $file: $(wc -c <"$folder/$file") bytes, macOS $minimum, needs ${needed//$'\n'/ }"
}

total=0
for file in "$@"; do
    [ -f "$folder/$file" ] || {
        fail "$file was not built"
        continue
    }
    total=$((total + $(wc -c <"$folder/$file")))
    case $target in
        linux-*) inspect_linux "$file" ;;
        win-*) inspect_windows "$file" ;;
        osx-*) inspect_mac "$file" ;;
    esac
done

[ "$total" -le "$MAX_BYTES" ] || fail "the libraries have $total bytes, more than $MAX_BYTES"
# A build path inside a file would differ between two computers, and could name a person.
for file in "$@"; do
    if grep -qaE '/home/|/Users/|/tmp/ffmpeg-build' "$folder/$file"; then fail "$file holds a path of the computer that built it"; fi
done

echo "[INFO] $target: $total bytes in $# libraries"
[ "$failures" -eq 0 ]
