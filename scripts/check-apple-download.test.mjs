import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { after, describe, it } from "node:test";

import { checkAppleApp, NEEDED } from "./check-apple-download.mjs";

const made = [];
after(() => made.forEach((folder) => fs.rmSync(folder, { recursive: true, force: true })));

function temporary() {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-apple-test-"));
  made.push(folder);
  return folder;
}

const isLibrary = (file) => file.endsWith(".dylib");

/** Writes an app with every needed file; `content` says what goes into each. */
function writeApp(content, files = NEEDED) {
  const app = path.join(temporary(), "OpenRT.app");
  for (const file of files) {
    const place = path.join(app, "Contents", file);
    fs.mkdirSync(path.dirname(place), { recursive: true });
    fs.writeFileSync(place, content(file));
    if (file === "MacOS/OpenRT") fs.chmodSync(place, 0o755);
  }
  return app;
}

const inApp = (app, file) => path.join(app, "Contents", file);

describe("the check of the Apple download, with stand-ins for the Mac's tools", () => {
  // A made-up program: the first bytes of a real one, then the kinds of processor it holds code for.
  const program = (kinds) => Buffer.concat([Buffer.from("cffaedfe", "hex"), Buffer.from(kinds)]);
  const content = (file) => (isLibrary(file) || file === "MacOS/OpenRT" ? program("x86_64 arm64") : Buffer.from(file));
  const hash = (file) => createHash("sha256").update(fs.readFileSync(file)).digest("hex");
  const everything = (folder) =>
    fs.readdirSync(folder, { recursive: true }).map((name) => path.join(folder, name)).filter((place) => fs.statSync(place).isFile());

  /** Answers like lipo and codesign: the seal is what every file held when the app was signed. */
  function signed(app) {
    const seal = new Map(everything(app).map((place) => [place, hash(place)]));
    const broken = (message) => Object.assign(new Error("Command failed"), { stderr: message });
    const whole = (place) => fs.existsSync(place) && seal.get(place) === hash(place);
    return (tool, args) => {
      const place = args.at(-1);
      if (tool === "lipo") {
        const bytes = fs.readFileSync(place);
        if (bytes.subarray(0, 4).toString("hex") !== "cffaedfe") throw broken(`fatal error: can't figure out the architecture type of: ${place}`);
        return `${bytes.subarray(4)} \n`;
      }
      assert.equal(tool, "codesign");
      assert.ok(args.includes("--strict") && args.includes("--all-architectures"), args.join(" "));
      const sealed = args.includes("--deep") ? [...seal.keys()] : [place];
      if (!sealed.every(whole)) throw broken(`${place}: a sealed resource is missing or invalid`);
      return "";
    };
  }

  const apple = () => writeApp(content);
  const intel = () => writeApp(content);

  it("passes a whole app, and looks at every program and library in it", () => {
    const app = apple();
    fs.writeFileSync(inApp(app, "MacOS/createdump"), program("arm64"));
    const looked = [];
    const run = signed(app);

    const programs = checkAppleApp(app, intel(), (tool, args) => {
      if (tool === "lipo") looked.push(path.basename(args.at(-1)));
      return run(tool, args);
    });

    assert.equal(programs, NEEDED.filter(isLibrary).length + 2);
    assert.ok(looked.includes("createdump") && looked.includes("OpenRT") && looked.includes("libbass.dylib"), looked.join(" "));
  });

  it("fails when the game is not marked as a program", { skip: process.platform === "win32" && "Windows has no such mark" }, () => {
    const app = apple();
    fs.chmodSync(inApp(app, "MacOS/OpenRT"), 0o644);

    assert.throws(() => checkAppleApp(app, intel(), signed(app)), /MacOS\/OpenRT is not marked as a program/);
  });

  it("fails when a library is for Intel processors only", () => {
    const app = apple();
    fs.writeFileSync(inApp(app, "MacOS/libsdl2.dylib"), program("x86_64"));

    assert.throws(() => checkAppleApp(app, intel(), signed(app)), /ERR_APPLE_DOWNLOAD[\s\S]*MacOS\/libsdl2\.dylib has no code for Apple processors, only for x86_64/);
  });

  it("fails when a needed library is missing from both downloads", () => {
    const files = NEEDED.filter((file) => file !== "MacOS/libbass_fx.dylib");
    const app = writeApp(content, files);

    assert.throws(() => checkAppleApp(app, writeApp(content, files), signed(app)), /MacOS\/libbass_fx\.dylib is missing/);
  });

  it("fails when a file of the Intel download is missing", () => {
    const app = apple();

    assert.throws(() => checkAppleApp(app, writeApp(content, [...NEEDED, "MacOS/libnew.dylib"]), signed(app)), /MacOS\/libnew\.dylib is missing/);
  });

  it("fails when a library was changed after the app was signed", () => {
    const app = apple();
    const run = signed(app);
    fs.appendFileSync(inApp(app, "MacOS/libSkiaSharp.dylib"), " ");

    assert.throws(() => checkAppleApp(app, intel(), run), /MacOS\/libSkiaSharp\.dylib: .*invalid[\s\S]*the signature of the app is broken/);
  });

  it("fails when a file that is no program was changed after the app was signed", () => {
    const app = apple();
    const run = signed(app);
    fs.appendFileSync(inApp(app, "Info.plist"), " ");

    assert.throws(() => checkAppleApp(app, intel(), run), /the signature of the app is broken/);
  });

  it("fails when a library is no program at all", () => {
    const app = apple();
    fs.writeFileSync(inApp(app, "MacOS/libe_sqlite3.dylib"), "half a file");

    assert.throws(() => checkAppleApp(app, intel(), signed(app)), /MacOS\/libe_sqlite3\.dylib: fatal error/);
  });
});

// The stand-ins above only show what the check does with the answers. These show that the Mac's tools give them. The
// workflow "Downloads" runs this file on a Mac before it trusts the check.
describe("the check of the Apple download, with the Mac's tools", { skip: process.platform !== "darwin" && "needs a Mac" }, () => {
  const tool = (name, args) => execFileSync(name, args, { encoding: "utf8", timeout: 120_000, stdio: ["ignore", "pipe", "pipe"] });
  const plist = fs.readFileSync(new URL("../OpenRT/Packaging/mac/Info.plist", import.meta.url), "utf8").replaceAll("@VERSION@", "1.0.0");

  /** Builds a tiny program or library for one kind of processor. */
  function compiled(kind, form) {
    const folder = temporary();
    const source = path.join(folder, "made-up.c");
    const result = path.join(folder, "made-up");
    fs.writeFileSync(source, 'const char *made_up = "made-up-marker";\nint main(void) { return 0; }\n');
    tool("clang", ["-arch", kind, ...form, "-o", result, source]);
    return fs.readFileSync(result);
  }

  let parts;
  function sign(app) {
    tool("codesign", ["--force", "--deep", "--sign", "-", app]);
    return app;
  }
  function build() {
    parts ??= {
      program: compiled("arm64", []),
      library: compiled("arm64", ["-dynamiclib"]),
      intelLibrary: compiled("x86_64", ["-dynamiclib"]),
    };
    return sign(writeApp((file) => (file === "MacOS/OpenRT" ? parts.program : isLibrary(file) ? parts.library : file === "Info.plist" ? plist : file)));
  }

  it("passes a whole app", () => {
    assert.equal(checkAppleApp(build(), build(), tool), NEEDED.filter(isLibrary).length + 1);
  });

  it("fails when a library is for Intel processors only, although the app is signed", () => {
    const app = build();
    fs.writeFileSync(inApp(app, "MacOS/libsdl2.dylib"), parts.intelLibrary);
    sign(app);

    assert.throws(() => checkAppleApp(app, build(), tool), /MacOS\/libsdl2\.dylib has no code for Apple processors, only for x86_64/);
  });

  it("fails when a library is missing", () => {
    const app = build();
    fs.rmSync(inApp(app, "MacOS/libbass.dylib"));

    assert.throws(() => checkAppleApp(app, build(), tool), /MacOS\/libbass\.dylib is missing/);
  });

  it("fails when the code of a library was changed after it was signed", () => {
    const app = build();
    const place = inApp(app, "MacOS/libcoreclr.dylib");
    const bytes = fs.readFileSync(place);
    const at = bytes.indexOf("made-up-marker");
    assert.ok(at > 0);
    bytes.write("MADE", at);
    fs.writeFileSync(place, bytes);

    assert.throws(() => checkAppleApp(app, build(), tool), /MacOS\/libcoreclr\.dylib: [\s\S]*the signature of the app is broken/);
  });

  it("fails when a file that is no program was changed after the app was signed", () => {
    const app = build();
    fs.appendFileSync(inApp(app, "Info.plist"), "\n");

    assert.throws(() => checkAppleApp(app, build(), tool), /ERR_APPLE_DOWNLOAD/);
  });
});
