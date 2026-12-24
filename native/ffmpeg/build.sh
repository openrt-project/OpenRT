#!/usr/bin/env bash
# Builds the FFmpeg libraries that the game reads background videos with, looks at the finished files and runs them.
# usage: build.sh <target> <folder>   targets: linux-x64 linux-arm64 win-x64 win-arm64 osx-x64 osx-arm64
#        build.sh source <folder>     only FFmpeg's source archive and its signature
#        build.sh scripts <folder>    only the archive of these scripts, for the entry on the Releases page
# Linux and Windows targets are built in a pinned container and need Docker. Mac targets are built on a Mac of either kind.
# JOBS limits the compiler processes. The script runs on the old bash of a Mac, too.
# The names of the libraries hold no spaces, so lists of them are split on purpose.
# shellcheck disable=SC2046
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
# shellcheck source=release.conf
. "$here/release.conf"
export SOURCE_DATE_EPOCH ZERO_AR_DATE=1 LC_ALL=C TZ=UTC
name="ffmpeg-$FFMPEG_VERSION"

die() {
    printf '[ERROR] %s\n' "$*" >&2
    exit 1
}

sha256_of() {
    if command -v sha256sum >/dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | awk '{ print $1 }'
}

# fetch <url> <file> <sha256>: downloads the file unless it is there already, and refuses any other content.
fetch() {
    if [ ! -f "$2" ] || [ "$(sha256_of "$2")" != "$3" ]; then
        curl --fail --location --silent --show-error --retry 5 --retry-all-errors --max-time 900 --output "$2" "$1"
    fi
    [ "$(sha256_of "$2")" = "$3" ] || die "ERR_FFMPEG_DOWNLOAD_CHANGED: $2 does not have the pinned checksum"
}

get_source() {
    fetch "https://ffmpeg.org/releases/$name.tar.xz" "$out/$name.tar.xz" "$SOURCE_SHA256"
    fetch "https://ffmpeg.org/releases/$name.tar.xz.asc" "$out/$name.tar.xz.asc" "$SIGNATURE_SHA256"
}

# The names the files of this target have, in the order in which they can be loaded.
libraries() {
    local pair lib major
    for pair in "avutil:$AVUTIL_MAJOR" "swscale:$SWSCALE_MAJOR" "avcodec:$AVCODEC_MAJOR" "avformat:$AVFORMAT_MAJOR"; do
        lib=${pair%:*}
        major=${pair#*:}
        case $target in
            win-*) echo "$lib-$major.dll" ;;
            osx-*) echo "lib$lib.$major.dylib" ;;
            *) echo "lib$lib.so.$major" ;;
        esac
    done
}

# The names of one kind in formats.txt, separated by commas.
enabled() {
    awk -v kind="$1" '$1 == kind { print $2 }' "$here/formats.txt" | paste -s -d , -
}

# pack <archive> <folder> <file>...: the same files give the same archive, whoever packs them and whenever.
pack() {
    local archive=$1 folder=$2 stamp
    shift 2
    mkdir -p "$(dirname "$archive")"
    if [ "$(uname -s)" = Darwin ]; then
        stamp=$(date -u -r "$SOURCE_DATE_EPOCH" +%Y%m%d%H%M.%S)
        (cd "$folder" && touch -t "$stamp" "$@" && COPYFILE_DISABLE=1 tar --uid 0 --gid 0 --uname '' --gname '' -cf - "$@") | gzip -n -9 >"$archive"
    else
        stamp=$(date -u -d "@$SOURCE_DATE_EPOCH" +%Y%m%d%H%M.%S)
        (cd "$folder" && touch -t "$stamp" "$@" && tar --owner=0 --group=0 --numeric-owner -cf - "$@") | gzip -n -9 >"$archive"
    fi
}

# Runs this script again inside the container that has the compiler for the target.
in_container() {
    local image=$1 platform=$2
    command -v docker >/dev/null || die "ERR_FFMPEG_NO_DOCKER: building $target needs Docker"
    get_source
    if [ "${target%-*}" = win ]; then
        fetch "https://github.com/mstorsjo/llvm-mingw/releases/download/$LLVM_MINGW_VERSION/llvm-mingw-$LLVM_MINGW_VERSION-ucrt-ubuntu-22.04-x86_64.tar.xz" \
            "$out/llvm-mingw.tar.xz" "$LLVM_MINGW_SHA256"
    fi
    # The container runs as root; the files it leaves go back to whoever started the build.
    docker run --rm --platform "$platform" -e FFMPEG_IN_CONTAINER=1 -e JOBS -v "$here:/ffmpeg:ro" -v "$out:/out" "$image" \
        bash -c 'bash /ffmpeg/build.sh "$1" /out; status=$?; chown -R "$2" /out; exit "$status"' - "$target" "$(id -u):$(id -g)"
}

build() {
    local work files root prefix jobs file arch triple cflags ldflags compiler compiled_with
    local flags check_flags
    jobs=${JOBS:-$(getconf _NPROCESSORS_ONLN)}
    # Inside a container the folder is always the same one, so that no path differs between two builds.
    if [ -n "${FFMPEG_IN_CONTAINER:-}" ]; then work=/tmp/ffmpeg-build; else work="$out/work/$target"; fi
    # The libraries stay in the output folder, so that one that fails the look at it can be examined.
    files="$out/files/$target"
    rm -rf "$work" "$files"
    mkdir -p "$work/check" "$files"
    tar -xJf "$out/$name.tar.xz" -C "$work"
    mv "$work/$name" "$work/src"

    # One decoder, demuxer, parser or filter more than formats.txt names, and the check fails. IAMF, a container for sound,
    # stays on under --disable-all, and the MOV reader would bring its parser.
    flags=(
        --disable-static --enable-shared
        --disable-all --disable-autodetect
        --disable-network --disable-iconv --disable-debug --disable-iamf
        --enable-avcodec --enable-avformat --enable-swscale
        "--enable-demuxer=$(enabled demuxer)"
        "--enable-decoder=$(enabled decoder)"
        "--enable-parser=$(enabled parser)"
        "--enable-bsf=$(enabled bsf)"
    )
    check_flags=(-std=c11 -O2 -Wall -Wextra -Werror)
    case $target in
        linux-*)
            cflags="-fstack-protector-strong -fstack-clash-protection -U_FORTIFY_SOURCE -D_FORTIFY_SOURCE=2"
            if [ "$target" = linux-x64 ]; then cflags="$cflags -fcf-protection=full"; else cflags="$cflags -mbranch-protection=standard"; fi
            ldflags="-Wl,-z,relro -Wl,-z,now -Wl,-z,noexecstack"
            flags+=(--enable-pthreads "--extra-cflags=$cflags" "--extra-ldflags=$ldflags")
            # The linker reads $ORIGIN itself, as the folder of the program.
            # shellcheck disable=SC2016,SC2054
            check_flags+=(-Wl,-rpath,'$ORIGIN')
            triple="" compiler=cc
            ;;
        win-*)
            if [ "$target" = win-x64 ]; then arch=x86_64; else arch=aarch64; fi
            triple="$arch-w64-mingw32" compiler="$arch-w64-mingw32-gcc"
            check_flags+=(-mguard=cf)
            # Windows' own threads need no DLL beside them. The linker sets ASLR and DEP itself.
            flags+=(
                --enable-cross-compile --target-os=mingw32 "--arch=$arch" "--cross-prefix=$triple-"
                --enable-w32threads --disable-pthreads
                "--extra-cflags=-fstack-protector-strong -mguard=cf"
                "--extra-ldflags=-mguard=cf -Wl,--no-insert-timestamp"
            )
            ;;
        osx-*)
            if [ "$target" = osx-x64 ]; then arch=x86_64; else arch=arm64; fi
            export MACOSX_DEPLOYMENT_TARGET="$MACOS_MIN"
            cflags="-arch $arch -mmacosx-version-min=$MACOS_MIN"
            flags+=(
                "--cc=clang" "--arch=$([ "$arch" = arm64 ] && echo aarch64 || echo x86_64)"
                --enable-pthreads --install-name-dir=@loader_path
                # configure links three of Apple's frameworks whatever is asked for; the linker drops those no code uses.
                "--extra-cflags=$cflags -fstack-protector-strong" "--extra-ldflags=$cflags -Wl,-dead_strip_dylibs"
            )
            if [ "$arch" != "$(uname -m)" ]; then flags+=(--enable-cross-compile --target-os=darwin); fi
            check_flags+=(-arch "$arch" "-mmacosx-version-min=$MACOS_MIN")
            triple="" compiler=clang
            ;;
        *) die "ERR_FFMPEG_TARGET: unknown target $target" ;;
    esac

    # Built inside the source tree, which is unpacked anew each time: built anywhere else, __FILE__ in the libraries holds
    # the full path of this computer.
    (cd "$work/src" && ./configure "${flags[@]}") || {
        tail -n 40 "$work/src/ffbuild/config.log" >&2
        die "ERR_FFMPEG_CONFIGURE: configure failed for $target"
    }
    nice make -C "$work/src" -j "$jobs" >"$work/make.log" 2>&1 || {
        grep -i -B5 -A5 'error' "$work/make.log" | tail -n 60 >&2 || tail -n 60 "$work/make.log" >&2
        die "ERR_FFMPEG_COMPILE: make failed for $target"
    }
    make -C "$work/src" install DESTDIR="$work/root" >"$work/install.log" 2>&1 || {
        tail -n 40 "$work/install.log" >&2
        die "ERR_FFMPEG_INSTALL: make install failed for $target"
    }
    root="$work/root"
    prefix="$root/usr/local"

    for file in $(libraries); do
        if [ "${target%-*}" = win ]; then cp "$prefix/bin/$file" "$files/$file"; else cp -L "$prefix/lib/$file" "$files/$file"; fi
        # strip breaks the seal that the linker put on the file; a Mac with an Apple processor loads no unsealed one.
        if [ "${target%-*}" = osx ]; then codesign --force --sign - "$files/$file"; fi
    done
    cp "$work/src/COPYING.LGPLv2.1" "$files/COPYING.LGPLv2.1"
    # The first line of what the compiler says about itself.
    read -r compiled_with <<<"$("$compiler" --version)"
    {
        echo "FFmpeg $FFMPEG_VERSION shared libraries for $target, under the LGPL, version 2.1 or later (COPYING.LGPLv2.1)."
        echo "Built from $name.tar.xz (SHA-256 $SOURCE_SHA256) without changes to it."
        echo "This software is based in part on the work of the Independent JPEG Group."
        echo "Compiled with: $compiled_with"
        echo "Configured with:"
        printf '  %s\n' "${flags[@]}"
    } >"$files/BUILD.txt"

    "$here/inspect.sh" "$target" "$files" $(libraries)

    check_flags+=(
        "-DEXPECT_VERSION=\"$FFMPEG_VERSION\""
        "-DEXPECT_AVUTIL=$AVUTIL_MAJOR" "-DEXPECT_SWSCALE=$SWSCALE_MAJOR"
        "-DEXPECT_AVCODEC=$AVCODEC_MAJOR" "-DEXPECT_AVFORMAT=$AVFORMAT_MAJOR"
        "-I$prefix/include" "$here/check.c" "-L$prefix/lib" -lavformat -lavcodec -lswscale -lavutil
    )
    "$compiler" "${check_flags[@]}" -o "$work/check/ffmpeg-check$([ "${target%-*}" = win ] && echo .exe)"
    # A Mac with an Apple processor runs no unsealed program, and this one may be built on an Intel Mac.
    if [ "${target%-*}" = osx ]; then codesign --force --sign - "$work/check/ffmpeg-check"; fi

    pack "$out/dist/$name-$target.tar.gz" "$files" BUILD.txt COPYING.LGPLv2.1 $(libraries)
    pack "$out/check/$name-check-$target.tar.gz" "$work/check" $(ls "$work/check")

    # Linux: this is the run on the oldest glibc that is promised. A Windows file cannot run where it is built, and a file for
    # Apple processors cannot run on an Intel Mac.
    case $target in
        win-*) echo "[INFO] $target: the check runs on Windows" ;;
        osx-arm64)
            if [ "$(uname -m)" = arm64 ]; then
                "$here/test.sh" "$out/dist/$name-$target.tar.gz" "$out/check/$name-check-$target.tar.gz"
            else
                echo "[INFO] $target: the check runs on a Mac with an Apple processor"
            fi
            ;;
        *) "$here/test.sh" "$out/dist/$name-$target.tar.gz" "$out/check/$name-check-$target.tar.gz" ;;
    esac
    echo "[SUCCESS] $out/dist/$name-$target.tar.gz"
}

[ $# -eq 2 ] || die "usage: build.sh <linux-x64|linux-arm64|win-x64|win-arm64|osx-x64|osx-arm64|source|scripts> <folder>"
target=$1
mkdir -p "$2"
out="$(cd "$2" && pwd)"

case $target in
    source)
        get_source
        ;;
    scripts)
        git -C "$here/../.." archive --format=tar HEAD native/ffmpeg .github/workflows/ffmpeg.yml .github/workflows/ffmpeg-system.yml | gzip -n -9 >"$out/$name-build-scripts.tar.gz"
        ;;
    linux-x64 | linux-arm64)
        if [ -z "${FFMPEG_IN_CONTAINER:-}" ]; then
            in_container "$LINUX_IMAGE" "$([ "$target" = linux-x64 ] && echo linux/amd64 || echo linux/arm64)"
        else
            dnf -q -y --enablerepo=crb install gcc make nasm diffutils xz binutils >/dev/null
            build
        fi
        ;;
    win-x64 | win-arm64)
        if [ -z "${FFMPEG_IN_CONTAINER:-}" ]; then
            in_container "$WINDOWS_IMAGE" linux/amd64
        else
            apt-get update -q >/dev/null
            DEBIAN_FRONTEND=noninteractive apt-get install -y -q --no-install-recommends gcc libc6-dev make nasm xz-utils >/dev/null
            mkdir -p /opt/llvm-mingw
            tar -xJf "$out/llvm-mingw.tar.xz" -C /opt/llvm-mingw --strip-components=1
            export PATH="/opt/llvm-mingw/bin:$PATH"
            build
        fi
        ;;
    osx-x64 | osx-arm64)
        [ "$(uname -s)" = Darwin ] || die "ERR_FFMPEG_NEEDS_MAC: build $target on a Mac"
        get_source
        build
        ;;
    *)
        die "ERR_FFMPEG_TARGET: unknown target $target"
        ;;
esac
