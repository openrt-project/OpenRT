// Fetches the default sounds that a release ships. They are not in the repository; CREDITS.md says where they come from.
// usage: node scripts/get-default-sounds.mjs   (needs the GitHub command line tool, signed in)
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

/** The entry on the Releases page that holds the archive. */
const ENTRY = "default-sounds";
const ARCHIVE = "default-sounds.tar.gz";
/** Change it together with the archive, so that nobody can swap the sounds unnoticed. */
export const SHA256 = "c523bcd07231981befb1dadfcb5d5ff7517b31bc967248d164ca361caad5a02f";
export const FILES = ["hitsound.wav", "typesound.wav", "correctsound.mp3", "combobreak.mp3", "buttonsound.ogg", "SOURCES.txt"];

/** Names the archive that the sounds came from, so that a new SHA256 replaces an older set. */
export const STAMP = ".archive-sha256";

export function missingFrom(folder) {
  return FILES.filter((name) => !fs.existsSync(path.join(folder, name)));
}

export function isCurrent(folder, expected = SHA256) {
  const stamp = path.join(folder, STAMP);
  return missingFrom(folder).length === 0 && fs.existsSync(stamp) && fs.readFileSync(stamp, "utf8") === expected;
}

export function checkArchive(bytes, expected = SHA256) {
  const found = createHash("sha256").update(bytes).digest("hex");
  if (found !== expected) throw new Error(`ERR_DEFAULT_SOUNDS_CHANGED: the archive has the checksum ${found}, not ${expected}`);
}

function main() {
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
  const target = path.join(root, "raw_web_assets", "sounds");
  if (isCurrent(target)) {
    console.log("[INFO] the default sounds are already there");
    return;
  }

  const work = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-sounds-"));
  try {
    execFileSync("gh", ["release", "download", ENTRY, "--pattern", ARCHIVE, "--dir", work], { cwd: root, stdio: "inherit" });
    checkArchive(fs.readFileSync(path.join(work, ARCHIVE)));
    execFileSync("tar", ["-xzf", ARCHIVE], { cwd: work, stdio: "inherit" });
    const unpacked = path.join(work, "default-sounds");
    const missing = missingFrom(unpacked);
    if (missing.length > 0) throw new Error(`ERR_DEFAULT_SOUNDS_INCOMPLETE: the archive has no ${missing.join(", ")}`);
    fs.mkdirSync(target, { recursive: true });
    fs.rmSync(path.join(target, STAMP), { force: true });
    for (const name of FILES) fs.copyFileSync(path.join(unpacked, name), path.join(target, name));
    fs.writeFileSync(path.join(target, STAMP), SHA256);
    console.log(`[SUCCESS] ${FILES.length - 1} default sounds are in ${path.relative(process.cwd(), target)}`);
  } finally {
    fs.rmSync(work, { recursive: true, force: true });
  }
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  try {
    main();
  } catch (error) {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  }
}
