import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import { checkArchive, FILES, isCurrent, missingFrom, SHA256, STAMP } from "./get-default-sounds.mjs";

describe("the default sounds of a release", () => {
  it("are refused when the archive is not the expected one", () => {
    const archive = Buffer.from("made up");
    const itsOwn = createHash("sha256").update(archive).digest("hex");

    assert.doesNotThrow(() => checkArchive(archive, itsOwn));
    assert.throws(() => checkArchive(Buffer.from("made up!"), itsOwn), /ERR_DEFAULT_SOUNDS_CHANGED/);
    assert.throws(() => checkArchive(archive), /ERR_DEFAULT_SOUNDS_CHANGED/);
  });

  it("are all named when some of them are missing", () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-sounds-test-"));
    try {
      assert.deepEqual(missingFrom(folder), FILES);
      for (const name of FILES.slice(1)) fs.writeFileSync(path.join(folder, name), "");
      assert.deepEqual(missingFrom(folder), [FILES[0]]);
    } finally {
      fs.rmSync(folder, { recursive: true, force: true });
    }
  });

  it("are fetched again when they came from another archive", () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-sounds-test-"));
    try {
      for (const name of FILES) fs.writeFileSync(path.join(folder, name), "");
      assert.equal(isCurrent(folder), false, "nothing says where they came from");
      fs.writeFileSync(path.join(folder, STAMP), "0".repeat(64));
      assert.equal(isCurrent(folder), false, "an older archive");
      fs.writeFileSync(path.join(folder, STAMP), SHA256);
      assert.equal(isCurrent(folder), true);
      fs.rmSync(path.join(folder, FILES[2]));
      assert.equal(isCurrent(folder), false, "one is missing");
    } finally {
      fs.rmSync(folder, { recursive: true, force: true });
    }
  });

  it("are the files that the project puts into a release", () => {
    const project = fs.readFileSync(path.join(path.dirname(fileURLToPath(import.meta.url)), "..", "OpenRT", "OpenRT.csproj"), "utf8");
    const shipped = project.match(/<None Include="(\$\(DefaultSounds\)[^"]+)"/)?.[1] ?? "";
    assert.deepEqual(shipped.split(";").map((item) => item.replace("$(DefaultSounds)", "")).sort(), [...FILES].sort());
  });
});
