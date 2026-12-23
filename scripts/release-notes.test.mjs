import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import { buildPage, changelogSection, changesFrom, DOWNLOADS, releasePage } from "./release-notes.mjs";

const CHANGELOG = `# Changelog

## [Unreleased]

### Added

- Something for later.

## [0.1.0-alpha.2] - 2026-12-30

### Fixed

- The second one.

## [0.1.0-alpha.1] - 2026-12-24

### Added

- The first one.
`;

describe("the page of a release", () => {
  it("has only its own part of the changelog", () => {
    assert.equal(changelogSection(CHANGELOG, "0.1.0-alpha.2"), "### Fixed\n\n- The second one.");
    assert.equal(changelogSection(CHANGELOG, "0.1.0-alpha.1"), "### Added\n\n- The first one.");
    assert.equal(changelogSection(CHANGELOG.replace(/\n/g, "\r\n"), "Unreleased"), "### Added\n\n- Something for later.");
    assert.equal(changelogSection(CHANGELOG, "0.1.0-alpha"), null);
  });

  it("starts with the stage and the downloads", () => {
    const page = releasePage({ version: "0.1.0-alpha.2", changelog: CHANGELOG, repository: "someone/game" });

    assert.match(page, /^This is an alpha: /);
    for (const { system, file } of DOWNLOADS) {
      assert.ok(page.includes(`| ${system} | [${file}](https://github.com/someone/game/releases/download/v0.1.0-alpha.2/${file}) |`), file);
    }
    assert.ok(page.indexOf(DOWNLOADS[0].file) < page.indexOf("The second one."));
    assert.ok(!page.includes("The first one."));
  });

  it("offers nothing that is not opened first", () => {
    const workflow = fs.readFileSync(path.join(path.dirname(fileURLToPath(import.meta.url)), "..", ".github", "workflows", "downloads.yml"), "utf8");
    // A matrix entry, or the start test itself.
    const opened = [...workflow.matchAll(/(?:file: |start-test\.mjs (?:dist\/)?)(OpenRT-[\w.-]+)/g)].map(([, file]) => file);

    assert.deepEqual(opened.sort(), DOWNLOADS.map(({ file }) => file).sort());
  });

  it("calls a full version neither alpha nor beta", () => {
    const changelog = CHANGELOG.replace("[0.1.0-alpha.2]", "[0.1.0]");

    assert.match(releasePage({ version: "0.1.0", changelog, repository: "someone/game" }), /^\| System \| Download \|/);
  });

  it("is not written for a version without changes", () => {
    assert.throws(() => releasePage({ version: "0.1.0-alpha.3", changelog: CHANGELOG, repository: "someone/game" }), /ERR_RELEASE_NOTES_MISSING/);
  });
});

describe("the page of a build of main", () => {
  const subjects = [
    "feat(ui): add the music screen (#55)",
    "fix(graphics): show the game on a mac (#53)",
    "docs(repo): agree on changes before the code (#51)",
    "ci(mac): add a window test started by hand (#52)",
    "perf: draw less in the background (#12)",
    "chore(repo): start the repository",
    "not in our form",
  ];

  it("lists what somebody who tries it can notice, in plain lines", () => {
    assert.deepEqual(changesFrom(subjects), [
      { heading: "New", lines: ["Add the music screen (#55)"] },
      { heading: "Fixed", lines: ["Show the game on a mac (#53)"] },
      { heading: "Faster", lines: ["Draw less in the background (#12)"] },
    ]);
  });

  it("names the last release, and does without one", () => {
    const after = buildPage({ subjects, since: "v0.1.0-alpha.1" });
    assert.match(after, /The latest release is 0\.1\.0-alpha\.1\./);
    assert.match(after, /## Changes since 0\.1\.0-alpha\.1\n\n### New\n\n- Add the music screen \(#55\)/);

    const first = buildPage({ subjects, since: null });
    assert.match(first, /## Changes so far\n/);
    assert.doesNotMatch(first, /latest release/);
  });

  it("says so when there is nothing to notice", () => {
    assert.match(buildPage({ subjects: ["docs: fix a word (#1)"], since: null }), /Nothing you would notice while playing\./);
  });
});
