import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import { downloadsAmong } from "./delete-run-downloads.mjs";

describe("tidying up after a run", () => {
  it("takes the downloads and leaves the pictures and logs", () => {
    const stored = [
      { id: 1, name: "download-macs", expired: false },
      { id: 2, name: "start-test-Windows", expired: false },
      { id: 3, name: "download-windows-linux", expired: true },
    ];

    assert.deepEqual(downloadsAmong(stored).map(({ id }) => id), [1]);
  });

  it("knows every download that the workflow stores", () => {
    const workflow = fs.readFileSync(path.join(path.dirname(fileURLToPath(import.meta.url)), "..", ".github", "workflows", "downloads.yml"), "utf8");
    const stored = [...workflow.matchAll(/upload-artifact@[\s\S]*?name: (\S+)[\s\S]*?path: ([\s\S]*?)\n\s+(?:compression-level|retention-days)/g)];
    const withBuilds = stored.filter(([, , files]) => files.includes("dist/")).map(([, name]) => ({ name, expired: false }));

    assert.equal(withBuilds.length, 2);
    assert.deepEqual(downloadsAmong(withBuilds), withBuilds);
  });
});
