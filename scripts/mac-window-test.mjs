// Opens the game on a Mac and fails when its window stays blank.
// usage: node scripts/mac-window-test.mjs <program> <output folder>
import { execFileSync, spawn } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { setTimeout as sleep } from "node:timers/promises";
import { fileURLToPath, pathToFileURL } from "node:url";

const LIMIT_MS = 90_000;
const PAUSE_MS = 2_000;
const CALL_MS = 20_000;

/** A blank window has one color, or some more where the system tints it. The game's first screen has thousands. */
export const BLANK_UP_TO_COLORS = 100;

/**
 * Counts the different colors of an uncompressed BMP picture, up to a limit. The title bar and the rounded corners are left
 * out, because the system draws them even when the game draws nothing.
 */
export function colorsInside(bmp, limit = 1000) {
  if (bmp.length < 54 || bmp.toString("latin1", 0, 2) !== "BM") throw new Error("ERR_MAC_TEST_PICTURE: not a BMP picture");
  const start = bmp.readUInt32LE(10);
  const width = bmp.readInt32LE(18);
  const signedHeight = bmp.readInt32LE(22);
  const height = Math.abs(signedHeight);
  const bytes = bmp.readUInt16LE(28) / 8;
  if (bytes !== 3 && bytes !== 4) throw new Error(`ERR_MAC_TEST_PICTURE: ${bytes * 8} bits per pixel`);
  const stride = Math.ceil((width * bytes) / 4) * 4;
  if (bmp.length < start + stride * height) throw new Error("ERR_MAC_TEST_PICTURE: the picture is cut off");

  const colors = new Set();
  const side = Math.ceil(width * 0.03);
  for (let y = Math.ceil(height * 0.12); y < height * 0.97; y++) {
    // Rows are stored from the bottom up unless the height is negative.
    const row = start + stride * (signedHeight < 0 ? y : height - 1 - y);
    for (let x = side; x < width - side; x++) {
      const at = row + x * bytes;
      colors.add((bmp[at] << 16) | (bmp[at + 1] << 8) | bmp[at + 2]);
      if (colors.size >= limit) return colors.size;
    }
  }
  return colors.size;
}

async function main(program, output) {
  if (process.platform !== "darwin") throw new Error("ERR_MAC_TEST_SYSTEM: this test needs a Mac");
  fs.mkdirSync(output, { recursive: true });
  const file = (name) => path.resolve(output, name);
  const data = file("data");
  const finder = path.join(process.env.RUNNER_TEMP || output, "mac-window-id");
  const source = path.join(path.dirname(fileURLToPath(import.meta.url)), "mac-window-id.swift");
  execFileSync("swiftc", ["-o", finder, source], { stdio: "inherit", timeout: 120_000 });

  const printed = fs.openSync(file("printed.txt"), "w");
  const game = spawn(path.resolve(program), [], {
    env: { ...process.env, OPENRT_DATA_DIR: data },
    stdio: ["ignore", printed, printed],
  });
  let ended = null;
  game.on("error", (error) => (ended = `it could not be started: ${error.message}`));
  game.on("exit", (code, signal) => (ended ??= `it ended by itself (${signal ?? `exit code ${code}`})`));

  let result = "no window appeared";
  let shown = false;
  for (const end = Date.now() + LIMIT_MS; Date.now() < end && !shown; ) {
    await sleep(PAUSE_MS);
    if (ended) break;
    try {
      const id = execFileSync(finder, [String(game.pid)], { encoding: "utf8", timeout: CALL_MS }).trim();
      if (!id) continue;
      execFileSync("screencapture", ["-x", "-o", "-l", id, file("window.png")], { timeout: CALL_MS });
      execFileSync("sips", ["-s", "format", "bmp", file("window.png"), "--out", file("window.bmp")], { stdio: "ignore", timeout: CALL_MS });
      const colors = colorsInside(fs.readFileSync(file("window.bmp")));
      shown = colors > BLANK_UP_TO_COLORS;
      result = shown ? `the window shows the game (${colors} or more colors)` : `the window is blank (${colors} colors)`;
    } catch (error) {
      // The window can go away between the calls; the next round finds out.
      result = `no picture of the window: ${error.message}`;
    }
  }
  // The calls above block Node, so a crash during the last picture is reported only after this pause.
  if (shown) await sleep(PAUSE_MS);
  if (ended) {
    shown = false;
    result = ended;
  }

  try {
    execFileSync("screencapture", ["-x", file("screen.png")], { timeout: CALL_MS });
  } catch (error) {
    console.log(`[WARN] ERR_MAC_TEST_SCREEN: ${error.message}`);
  }
  if (!ended) game.kill("SIGKILL");
  fs.closeSync(printed);
  fs.rmSync(file("window.bmp"), { force: true });

  console.log(`What the game printed:\n${fs.readFileSync(file("printed.txt"), "utf8")}`);
  if (!shown) throw new Error(`ERR_MAC_TEST_FAILED: ${result}`);
  console.log(`[SUCCESS] ${result}`);
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  if (process.argv.length !== 4) {
    console.error("usage: node scripts/mac-window-test.mjs <program> <output folder>");
    process.exit(64);
  }
  await main(process.argv[2], process.argv[3]).catch((error) => {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  });
}
