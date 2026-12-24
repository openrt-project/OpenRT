// Checks the download for Macs with Apple processors without starting it, so that a Mac with an Intel processor can do it:
// the expected files are there, every program and library holds code for Apple processors, and the signature is whole.
// It needs the tools of a Mac: ditto, lipo and codesign.
// usage: node scripts/check-apple-download.mjs <Apple download> <Intel download>
// The Intel download is built from the same commit and is opened; the Apple one has to hold every file that it holds.
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { pathToFileURL } from "node:url";

/**
 * Files inside OpenRT.app/Contents that the game cannot do without. The comparison with the Intel download cannot miss a
 * file that neither download has, and a package of libraries can change what it brings.
 */
export const NEEDED = [
  "Info.plist",
  "Resources/openrt.icns",
  "MacOS/OpenRT",
  "MacOS/OpenRT.dll",
  "MacOS/OpenRT.deps.json",
  "MacOS/OpenRT.runtimeconfig.json",
  "MacOS/Resources/Sounds/SOURCES.txt",
  "MacOS/libclrjit.dylib",
  "MacOS/libcoreclr.dylib",
  "MacOS/libhostfxr.dylib",
  "MacOS/libhostpolicy.dylib",
  "MacOS/libSkiaSharp.dylib",
  "MacOS/libavcodec.58.dylib",
  "MacOS/libavformat.58.dylib",
  "MacOS/libavutil.56.dylib",
  "MacOS/libbass.dylib",
  "MacOS/libbass_fx.dylib",
  "MacOS/libbassmix.dylib",
  "MacOS/libe_sqlite3.dylib",
  "MacOS/libsdl2.dylib",
  "MacOS/libswscale.5.dylib",
];

// The first four bytes of a program or library for a Mac, made for one kind of processor or for several.
const MAC_PROGRAM = new Set(["feedface", "cefaedfe", "feedfacf", "cffaedfe", "cafebabe", "cafebabf"]);

function firstBytes(file) {
  const bytes = Buffer.alloc(4);
  const open = fs.openSync(file, "r");
  try {
    fs.readSync(open, bytes, 0, bytes.length, 0);
  } finally {
    fs.closeSync(open);
  }
  return bytes.toString("hex");
}

const filesIn = (folder) =>
  fs.readdirSync(folder, { recursive: true })
    .filter((name) => !fs.lstatSync(path.join(folder, name)).isDirectory())
    .map((name) => name.split(path.sep).join("/"));

const reason = (error) => (error.stderr?.toString().trim() || error.message).split("\n").join("; ");

/**
 * What is wrong with the unpacked Apple app, one line each, and how many programs and libraries were looked at. `opened`
 * is the unpacked Intel app. `run` calls a tool of the Mac, answers with what it printed and throws when it fails.
 */
export function inspectAppleApp(app, opened, run) {
  const contents = path.join(app, "Contents");
  const present = new Set(filesIn(contents));
  const expected = new Set([...NEEDED, ...filesIn(path.join(opened, "Contents"))]);
  const problems = [...expected].filter((file) => !present.has(file)).sort().map((file) => `${file} is missing`);

  // A .dylib that is no program at all is damaged, so its name is enough to have it looked at.
  const programs = [...present].sort().filter((file) => {
    const place = path.join(contents, file);
    return file.endsWith(".dylib") || file === "MacOS/OpenRT" || (fs.statSync(place).isFile() && MAC_PROGRAM.has(firstBytes(place)));
  });
  for (const file of programs) {
    const place = path.join(contents, file);
    // Windows, where the tests of this file also run, has no such mark.
    if (file === "MacOS/OpenRT" && process.platform !== "win32" && !(fs.statSync(place).mode & 0o111)) {
      problems.push(`${file} is not marked as a program`);
    }
    try {
      const kinds = run("lipo", ["-archs", place]).trim().split(/\s+/);
      if (!kinds.includes("arm64")) problems.push(`${file} has no code for Apple processors, only for ${kinds.join(", ")}`);
      // On a Mac with an Apple processor a library without a whole signature of its own is not loaded.
      run("codesign", ["--verify", "--strict", "--all-architectures", place]);
    } catch (error) {
      problems.push(`${file}: ${reason(error)}`);
    }
  }

  try {
    run("codesign", ["--verify", "--deep", "--strict", "--all-architectures", app]);
  } catch (error) {
    problems.push(`the signature of the app is broken: ${reason(error)}`);
  }
  return { problems, programs: programs.length };
}

/** Throws one error that names every problem of the app; answers with the number of programs and libraries. */
export function checkAppleApp(app, opened, run) {
  const { problems, programs } = inspectAppleApp(app, opened, run);
  if (problems.length > 0) {
    throw new Error(`ERR_APPLE_DOWNLOAD: the download for Macs with Apple processors is broken:\n- ${problems.join("\n- ")}`);
  }
  return programs;
}

const runTool = (tool, args) => execFileSync(tool, args, { encoding: "utf8", timeout: 120_000, stdio: ["ignore", "pipe", "pipe"] });

function main(apple, intel) {
  if (process.platform !== "darwin") throw new Error(`ERR_APPLE_DOWNLOAD_SYSTEM: this check needs a Mac, not ${process.platform}`);
  const work = fs.mkdtempSync(path.join(process.env.RUNNER_TEMP || os.tmpdir(), "openrt-apple-"));
  try {
    const [app, opened] = Object.entries({ apple, intel }).map(([name, download]) => {
      const folder = path.join(work, name);
      try {
        // ditto also restores the seals of files that are not programs, as a player's Mac does.
        runTool("ditto", ["-x", "-k", path.resolve(download), folder]);
      } catch (error) {
        throw new Error(`ERR_APPLE_DOWNLOAD_UNPACK: ${download} cannot be unpacked: ${reason(error)}`);
      }
      const unpacked = path.join(folder, "OpenRT.app");
      if (!fs.existsSync(path.join(unpacked, "Contents"))) throw new Error(`ERR_APPLE_DOWNLOAD: ${download} holds no OpenRT.app`);
      return unpacked;
    });
    const programs = checkAppleApp(app, opened, runTool);
    console.log(`[SUCCESS] ${programs} programs and libraries hold code for Apple processors, and the signature is whole`);
  } finally {
    fs.rmSync(work, { recursive: true, force: true });
  }
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  if (process.argv.length !== 4) {
    console.error("usage: node scripts/check-apple-download.mjs <Apple download> <Intel download>");
    process.exit(64);
  }
  try {
    main(process.argv[2], process.argv[3]);
  } catch (error) {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  }
}
