import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import { buildPage, changelogSection, changesFrom, DOWNLOADS, downloadsFor, releasePage } from "./release-notes.mjs";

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

  it("says directly below the downloads that the Apple one was not opened", () => {
    const note = "**Mac with an Apple processor:** this download was built automatically and has not been opened on such a Mac before the release.";
    const page = { version: "0.1.0-alpha.2", changelog: CHANGELOG, repository: "someone/game" };

    const skipped = releasePage(page);
    assert.ok(skipped.includes(`/${DOWNLOADS.at(-1).file}) |\n\n${note}\n\n<details>`), skipped);
    assert.equal(skipped.split(note).length, 2, "once");

    const opened = releasePage({ ...page, appleOpened: true });
    assert.ok(!opened.includes("has not been opened"));
    assert.equal(opened, skipped.replace(`${note}\n\n`, ""));
  });

  it("offers the Mac downloads and the steps for a Mac only with the Mac jobs on", () => {
    const page = { version: "0.1.0-alpha.2", changelog: CHANGELOG, repository: "someone/game" };
    const without = downloadsFor(false).map(({ file }) => file);

    assert.deepEqual(without, ["OpenRT-win-x64.zip", "OpenRT-win-arm64.zip", "OpenRT-linux-x64.tar.gz", "OpenRT-linux-arm64.tar.gz"]);
    assert.deepEqual(downloadsFor(true), DOWNLOADS);

    const off = releasePage({ ...page, files: without });
    assert.doesNotMatch(off, /mac/i);
    assert.equal(off.match(/^\| (?!System|:---)/gm).length, 4);
    assert.match(off, /so Windows warns about it once\.\n\n- \*\*Windows:\*\* .*\n- \*\*Linux:\*\* .*\n\n<\/details>\n/);

    const on = releasePage({ ...page, files: downloadsFor(true).map(({ file }) => file) });
    assert.equal(on, releasePage(page));
    assert.match(on, /so Windows and Macs warn about it once\.\n\n- \*\*Windows:\*\* .*\n- \*\*Mac:\*\* .*\n- \*\*Linux:\*\* .*\n\n<\/details>\n/);
  });

  it("previews the page as the repository variable says", () => {
    const script = fileURLToPath(new URL("./release-notes.mjs", import.meta.url));
    const preview = (value) =>
      execFileSync(process.execPath, [script, "0.1.0-alpha.1"], { encoding: "utf8", env: { ...process.env, MAC_RUNNERS: value } });

    assert.doesNotMatch(preview(""), /OpenRT-mac-|\*\*Mac:\*\*/);
    assert.match(preview("true"), /OpenRT-mac-intel\.zip[\s\S]*\*\*Mac:\*\*/);
  });

  const workflowFile = (name) =>
    fs.readFileSync(path.join(path.dirname(fileURLToPath(import.meta.url)), "..", ".github", "workflows", name), "utf8")
      .replace(/\r\n/g, "\n");

  it("hands the release the result of opening the Apple download", () => {
    const downloads = workflowFile("downloads.yml");
    const job = downloads.match(/\n  open-mac-apple:\n([\s\S]*?)\n  [\w-]+:\n/)?.[1] ?? "";

    // A fork's code must not reach the machine that the variable names.
    const condition = "vars.MAC_RUNNERS == 'true' && vars.APPLE_MAC != '' && (github.event_name != 'pull_request' || github.event.pull_request.head.repo.full_name == github.repository)";
    assert.ok(job.includes(`\n    if: ${condition}\n    runs-on: \${{ vars.APPLE_MAC }}\n`), job);
    assert.ok(job.includes("start-test.mjs OpenRT-mac-apple.zip"));
    assert.ok(downloads.includes("value: ${{ jobs.open-mac-apple.result }}"));
    assert.ok(workflowFile("release.yml").includes("APPLE_MAC_RESULT: ${{ needs.downloads.outputs.apple-mac }}"));
  });

  it("hands the release the result of opening the Intel Mac download", () => {
    assert.ok(workflowFile("downloads.yml").includes("value: ${{ jobs.open-mac-intel.result }}"));
    assert.ok(workflowFile("release.yml").includes(" MAC_RESULT: ${{ needs.downloads.outputs.mac }}"));
  });

  it("offers nothing that no job opens", () => {
    const workflow = workflowFile("downloads.yml");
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

  it("leaves out the steps for a Mac while the Mac jobs are off", () => {
    assert.doesNotMatch(buildPage({ subjects: [], since: null, mac: false }), /mac/i);
    assert.match(buildPage({ subjects: [], since: null, mac: true }), /\*\*Mac:\*\*/);
  });

  it("says so when there is nothing to notice", () => {
    assert.match(buildPage({ subjects: ["docs: fix a word (#1)"], since: null }), /Nothing you would notice while playing\./);
  });
});
