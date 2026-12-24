# FFmpeg for background videos

Song files come from strangers, so the library that reads their videos has to get security fixes. These scripts build it
from [FFmpeg](https://ffmpeg.org)'s own source, under the LGPL 2.1 or later, with nothing of its source changed.

## What is built

Four shared libraries for each of six systems: `avutil`, `swscale`, `avcodec` and `avformat`.

| Target | File names | Runs on | Compiler |
| :--- | :--- | :--- | :--- |
| `win-x64`, `win-arm64` | `avcodec-62.dll` | Windows 11; 10 may work | [llvm-mingw](https://github.com/mstorsjo/llvm-mingw) in an Ubuntu container |
| `linux-x64`, `linux-arm64` | `libavcodec.so.62` | glibc 2.34 or newer | GCC in an AlmaLinux 9 container |
| `osx-x64`, `osx-arm64` | `libavcodec.62.dylib` | macOS 12 or newer | Apple's clang, on GitHub on an Intel Mac for both |

Load them in this order: `avutil`, `swscale`, `avcodec`, `avformat`. Each finds the ones it needs already loaded; the
Linux files name no folder to search.

`formats.txt` is the whole list of what they can read. There is no network code, no protocol (the program reads the
bytes and hands them over), no encoder and no external library. Without zlib, the rare Matroska or QuickTime files that
compress their own headers do not open.

`release.conf` pins the version, the source, the containers and the toolchain.

## Build

```sh
bash native/ffmpeg/build.sh linux-x64 /tmp/ffmpeg-out
```

Linux and Windows targets need Docker and `curl`; a Linux target also needs a computer with the same kind of processor.
Mac targets need a Mac with Xcode's command line tools, plus `nasm` for `osx-x64`. An Intel Mac builds both, but cannot
run the `osx-arm64` set. `JOBS=4` limits the compiler processes.

The folder then holds:

- `dist/ffmpeg-<version>-<target>.tar.gz`: the four libraries, the license and `BUILD.txt` with the configure options;
- `check/ffmpeg-<version>-check-<target>.tar.gz`: the program that tests them;
- `files/<target>/`: the libraries unpacked.

## Checks

- `inspect.sh` looks at every file and fails the build when one needs a library the system does not bring, lacks a
  protection or holds a path of the computer that built it. It also fails on a file that needs a newer system than
  promised (Linux and Macs) or is not stripped (Linux and Windows).
- `check.c` runs on the target system: versions and license, the configure options, exactly the formats of
  `formats.txt`, the two videos of `videos/` frame by frame, and both cut in half. `build.sh` runs it where it can; a
  Windows build is run with `test.sh` on Windows, and an `osx-arm64` build from an Intel Mac with `test.sh` on a Mac
  with an Apple processor.
- The same input gives the same archive on the same compiler. Packages that a container or a Mac installs are not
  pinned, so a newer compiler can change the bytes.

The two videos are made up: ten frames of 64×48, frame `n` gray of brightness `24 n + 16` on the left and red on the
right, as H.264 in MP4 and VP9 in WebM.

## What a pull request does not prove

The two Mac sets are built only when the repository variable `MAC_RUNNERS` is `true`
([Macs](../../docs/testing.md#macs)). Without it a pull request builds and runs the four others, and nothing is published.

With it, a pull request builds all six sets and looks at their files, but runs only five. The `osx-arm64` set is built on an
Intel Mac, and only a run of the workflow by hand on `main` runs it, on an Apple Mac, before anything is published: those
Macs are scarce on GitHub. So a pull request does not prove that the `osx-arm64` libraries load or decode.

## Publishing

On GitHub, with `MAC_RUNNERS` set, run the workflow `FFmpeg` by hand on `main`. It builds and tests all six, then
publishes the entry `ffmpeg-<version>` on the Releases page, with the archives, FFmpeg's source and signature, these
scripts and `SHA256SUMS`. A published entry is never changed: the run stops at once when the entry is there already. To
publish the same version again, raise `FFMPEG_BUILD`.

## Move to a newer version

1. Download `ffmpeg-<version>.tar.xz` and `.tar.xz.asc` from <https://ffmpeg.org/releases/> into an empty folder.
2. Check the signature with FFmpeg's release key from <https://ffmpeg.org/download.html>:

   ```sh
   curl -O https://ffmpeg.org/ffmpeg-devel.asc
   gpg --import ffmpeg-devel.asc
   gpg --verify ffmpeg-<version>.tar.xz.asc ffmpeg-<version>.tar.xz
   ```

   Go on only when it says `Good signature` and the fingerprint is the one on that page. It has been
   `FCF9 86EA 15E6 E293 A564  4F10 B432 2F04 D676 58D8`.
3. In `release.conf`, set `FFMPEG_VERSION`, set `FFMPEG_BUILD` to 1, put the `sha256sum` of both files into
   `SOURCE_SHA256` and `SIGNATURE_SHA256`, and the signature's time (`date -d "<time gpg shows>" +%s`) into
   `SOURCE_DATE_EPOCH`.
4. Set the major versions from `libavutil/version.h`, `libswscale/version_major.h`, `libavcodec/version_major.h` and
   `libavformat/version_major.h` of the source. A new major version also changes what the game's code assumes about
   these libraries, so it follows in the same pull request or before it.
5. Build one target and read what the check says. Update `formats.txt` only for a format you mean to add or lose.
6. Open a pull request. With the Mac jobs on, it builds all six and tests all but `osx-arm64`; without them it builds and
   tests the four for Windows and Linux.

Newer images or a newer llvm-mingw: change `LINUX_IMAGE`, `WINDOWS_IMAGE` (`docker buildx imagetools inspect <name>`
shows the digest) or `LLVM_MINGW_VERSION` with its checksum. The Linux image must not have a newer glibc than
`GLIBC_MAX`.
