// Unpacks a finished download on its own system, opens the game and fails when its window stays blank.
// usage: node scripts/start-test.mjs <download> <output folder>
// Linux needs Xvfb, a screen that exists only in memory, and a graphics driver such as Mesa's.
import { execFileSync, spawn } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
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
  if (bmp.length < 54 || bmp.toString("latin1", 0, 2) !== "BM") throw new Error("ERR_START_TEST_PICTURE: not a BMP picture");
  const start = bmp.readUInt32LE(10);
  const width = bmp.readInt32LE(18);
  const signedHeight = bmp.readInt32LE(22);
  const height = Math.abs(signedHeight);
  const bytes = bmp.readUInt16LE(28) / 8;
  if (bytes !== 3 && bytes !== 4) throw new Error(`ERR_START_TEST_PICTURE: ${bytes * 8} bits per pixel`);
  const stride = Math.ceil((width * bytes) / 4) * 4;
  if (bmp.length < start + stride * height) throw new Error("ERR_START_TEST_PICTURE: the picture is cut off");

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

/** Turns the picture that Xvfb keeps of its screen (the XWD format, 32 bits per pixel) into a BMP picture. */
export function bmpFromScreen(xwd) {
  const field = (index) => xwd.readUInt32BE(index * 4);
  const [headerSize, version, width, height] = [field(0), field(1), field(4), field(5)];
  const [bitsPerPixel, bytesPerLine, colorEntries] = [field(11), field(12), field(19)];
  // The entries of the color table are 12 bytes long.
  const start = headerSize + colorEntries * 12;
  if (version !== 7 || bitsPerPixel !== 32 || xwd.length < start + bytesPerLine * height) {
    throw new Error("ERR_START_TEST_PICTURE: not a picture of a 24-bit screen");
  }
  const bmp = Buffer.alloc(54 + width * height * 4);
  bmp.write("BM", 0, "latin1");
  bmp.writeUInt32LE(bmp.length, 2);
  bmp.writeUInt32LE(54, 10);
  bmp.writeUInt32LE(40, 14);
  bmp.writeInt32LE(width, 18);
  bmp.writeInt32LE(-height, 22);
  bmp.writeUInt16LE(1, 26);
  bmp.writeUInt16LE(32, 28);
  for (let y = 0; y < height; y++) xwd.copy(bmp, 54 + y * width * 4, start + y * bytesPerLine, start + y * bytesPerLine + width * 4);
  return bmp;
}

const call = (tool, args, options = {}) => execFileSync(tool, args, { encoding: "utf8", timeout: CALL_MS, ...options });
const unpacking = { stdio: "inherit", timeout: 120_000 };
const script = (name) => path.join(path.dirname(fileURLToPath(import.meta.url)), name);

/**
 * What differs between the systems: how a player unpacks the download, where the program is, how to take a picture of its
 * window, and what to check once the game has run. `picture` answers with the path of a BMP file, or null while there is no window.
 */
const SYSTEMS = {
  darwin(work, file) {
    const checkSeal = () => call("codesign", ["--verify", "--deep", "--strict", "--verbose=2", path.join(work, "OpenRT.app")], { stdio: "inherit" });
    const finder = path.join(work, "mac-window-id");
    call("swiftc", ["-o", finder, script("mac-window-id.swift")], { stdio: "inherit", timeout: 120_000 });
    return {
      unpack(download) {
        // ditto also restores the seals of files that are not programs. An app whose seal did not survive the zip counts as damaged.
        call("ditto", ["-x", "-k", download, work], unpacking);
        checkSeal();
        // An app that is opened by a click starts in the root folder.
        return { program: path.join(work, "OpenRT.app", "Contents", "MacOS", "OpenRT"), cwd: "/" };
      },
      picture(pid) {
        const id = call(finder, [String(pid)]).trim();
        if (!id) return null;
        call("screencapture", ["-x", "-o", "-l", id, file("window.png")]);
        call("sips", ["-s", "format", "bmp", file("window.png"), "--out", file("window.bmp")], { stdio: "ignore" });
        return file("window.bmp");
      },
      // A game that writes into its own app breaks the seal, and the next start fails.
      afterwards: checkSeal,
    };
  },

  win32(work, file) {
    return {
      unpack(download) {
        call(path.join(process.env.SystemRoot, "System32", "tar.exe"), ["-xf", download, "-C", work], unpacking);
        return { program: path.join(work, "OpenRT.exe"), cwd: work };
      },
      picture(pid) {
        fs.rmSync(file("window.bmp"), { force: true });
        call("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script("window-picture.ps1"), String(pid), file("window.bmp")]);
        return fs.existsSync(file("window.bmp")) ? file("window.bmp") : null;
      },
    };
  },

  linux(work, file) {
    // Without a window manager the window stays 1280x720, 100 pixels from the corner, so the screen is larger than that. A new
    // player's game asks for fullscreen, which only a window manager grants: it draws for the whole screen into that window,
    // and the picture shows the part that fits.
    const screen = spawn("Xvfb", [":77", "-screen", "0", "1480x920x24", "-fbdir", work], { stdio: "ignore" });
    screen.on("error", (error) => console.error(`[ERROR] ERR_START_TEST_SCREEN: ${error.message}`));
    return {
      unpack(download) {
        call("tar", ["-xzf", download, "-C", work], unpacking);
        const folder = path.join(work, path.basename(download, ".tar.gz"));
        return { program: path.join(folder, "OpenRT"), cwd: folder, env: { DISPLAY: ":77" } };
      },
      picture() {
        fs.writeFileSync(file("window.bmp"), bmpFromScreen(fs.readFileSync(path.join(work, "Xvfb_screen0"))));
        return file("window.bmp");
      },
      close: () => screen.kill(),
    };
  },
};

async function main(download, output) {
  const system = SYSTEMS[process.platform];
  if (!system) throw new Error(`ERR_START_TEST_SYSTEM: there is no download for ${process.platform}`);
  fs.mkdirSync(output, { recursive: true });
  const file = (name) => path.resolve(output, name);
  const work = fs.mkdtempSync(path.join(process.env.RUNNER_TEMP || os.tmpdir(), "openrt-"));
  const { unpack, picture, afterwards, close } = system(work, file);
  const printed = fs.openSync(file("printed.txt"), "w");
  let game = null;
  let ended = null;
  let over = null;
  let shown = false;
  let result = "no window appeared";
  try {
    const { program, cwd, env } = unpack(path.resolve(download));
    game = spawn(program, [], {
      cwd,
      env: { ...process.env, ...env, OPENRT_DATA_DIR: file("data") },
      stdio: ["ignore", printed, printed],
    });
    game.on("error", (error) => (ended = `it could not be started: ${error.message}`));
    game.on("exit", (code, signal) => (ended ??= `it ended by itself (${signal ?? `exit code ${code}`})`));
    over = new Promise((done) => game.once("close", done).once("error", done));

    for (const end = Date.now() + LIMIT_MS; Date.now() < end && !shown; ) {
      await sleep(PAUSE_MS);
      if (ended) break;
      try {
        const taken = picture(game.pid);
        if (!taken) continue;
        const colors = colorsInside(fs.readFileSync(taken));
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
  } finally {
    if (game && !ended) game.kill("SIGKILL");
    // Windows keeps the files of a program locked until it has ended.
    await over;
    close?.();
    fs.closeSync(printed);
  }

  console.log(`What the game printed:\n${fs.readFileSync(file("printed.txt"), "utf8")}`);
  try {
    if (!shown) throw new Error(`ERR_START_TEST_FAILED: ${result}`);
    afterwards?.();
  } finally {
    try {
      fs.rmSync(work, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
    } catch (error) {
      console.log(`[WARN] ERR_START_TEST_CLEANUP: ${error.message}`);
    }
  }
  console.log(`[SUCCESS] ${result}`);
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  if (process.argv.length !== 4) {
    console.error("usage: node scripts/start-test.mjs <download> <output folder>");
    process.exit(64);
  }
  await main(process.argv[2], process.argv[3]).catch((error) => {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  });
}
