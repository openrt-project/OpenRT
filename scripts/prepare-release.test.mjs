import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import { readChangelogFiles, validateChangelogFiles } from "./check-repo-governance.mjs";
import { checkNextVersion, combine, prepare, unreleasedSection } from "./prepare-release.mjs";

const files = (changelog, version) => ({
  changelog: `# Changelog\n\nAll changes.\n\n${changelog}`,
  project: `<Project><Version>${version}</Version></Project>`,
  versionTest: `Assert.That(GameVersion.Current, Is.EqualTo("${version}"));`,
});

describe("the version of a release", () => {
  it("is the next one of its stage", () => {
    for (const [version, latest] of [
      ["0.1.0-alpha.1", undefined],
      ["0.1.0-alpha.2", "0.1.0-alpha.1"],
      ["0.1.0-alpha.10", "0.1.0-alpha.9"],
      ["0.1.0-beta.1", "0.1.0-alpha.10"],
      ["0.1.0", "0.1.0-beta.3"],
      ["0.1.1", "0.1.0"],
      ["0.2.0-alpha.1", "0.1.1"],
    ]) assert.doesNotThrow(() => checkNextVersion(version, latest), version);
  });

  it("is refused when it skips a number, goes back or is no release", () => {
    for (const [version, latest] of [
      ["0.1.0-alpha.2", undefined],
      ["0.1.0-alpha.3", "0.1.0-alpha.1"],
      ["0.1.0-beta.2", "0.1.0-alpha.4"],
      ["0.1.0-alpha.1", "0.1.0-alpha.1"],
      ["0.1.0-alpha.5", "0.1.0-beta.1"],
      ["0.1.0-beta.1", "0.1.0"],
      ["0.1.0-alpha.1.dev", undefined],
      ["v0.1.0-alpha.1", undefined],
      ["0.1", undefined],
    ]) assert.throws(() => checkNextVersion(version, latest), /ERR_RELEASE_VERSION/, version);
  });
});

describe("the files of a release pull request", () => {
  it("all say the new version, and older releases stay as they are", () => {
    const older = "## [0.1.0-alpha.1] - 2026-12-24\n\n### Added\n\n- The first one.\n";
    const result = prepare({
      ...files(`## [Unreleased]\n\n### Fixed\n\n- A crash.\n\n${older}`, "0.1.0-alpha.1.dev"), version: "0.1.0-alpha.2", date: "2026-12-30",
    });

    assert.equal(result.changelog, `# Changelog\n\nAll changes.\n\n## [0.1.0-alpha.2] - 2026-12-30\n\n### Fixed\n\n- A crash.\n\n${older}`);
    assert.match(result.project, /<Version>0\.1\.0-alpha\.2<\/Version>/);
    assert.match(result.versionTest, /Is\.EqualTo\("0\.1\.0-alpha\.2"\)/);
    assert.equal(result.combined, false);
  });

  it("join the alphas and betas of a full version into one list, oldest first", () => {
    const result = prepare({
      ...files([
        "## [Unreleased]\n\n### Fixed\n\n- A late fix.\n",
        "## [0.1.0-beta.1] - 2027-02-01\n\n### Added\n\n- A map editor.\n\n### Fixed\n\n- An early fix.\n",
        "## [0.1.0-alpha.1] - 2026-12-24\n\n### Added\n\n- A Music screen\n  with a queue.\n",
        "## [0.0.9] - 2026-01-01\n\n### Added\n\n- Something from another version.\n",
      ].join("\n"), "0.1.0-beta.1.dev"), version: "0.1.0", date: "2027-03-01",
    });

    const section = result.changelog.slice(result.changelog.indexOf("## [0.1.0] - 2027-03-01"), result.changelog.indexOf("## [0.1.0-beta.1]"));
    assert.equal(section, "## [0.1.0] - 2027-03-01\n\n### Added\n\n- A Music screen\n  with a queue.\n- A map editor.\n\n### Fixed\n\n- An early fix.\n- A late fix.\n\n");
    assert.ok(result.changelog.includes("## [0.1.0-alpha.1] - 2026-12-24"), "the alphas keep their sections");
    assert.equal(result.combined, true);
  });

  it("are made for a full version that changes nothing after its last beta", () => {
    const beta = files("## [0.1.0-beta.1] - 2027-02-01\n\n### Added\n\n- A map editor.\n", "0.1.0-beta.1");

    assert.match(prepare({ ...beta, version: "0.1.0", date: "2027-03-01" }).changelog, /## \[0\.1\.0\] - 2027-03-01\n\n### Added\n\n- A map editor\.\n\n## \[0\.1\.0-beta\.1\]/);
    assert.throws(() => prepare({ ...beta, version: "0.1.0-beta.2", date: "2027-03-01" }), /nothing new/);
  });

  it("keep the introduction, wrapped lines and text without a bullet of a full version", () => {
    const { changelog } = prepare({
      ...files([
        "## [Unreleased]\n\nThe first full version.\n\n### Fixed\n\n- A late fix.\n",
        "## [0.1.0-alpha.1] - 2026-12-24\n\n### Added\n\nSongs come from many games.\n- A Music screen\nwith a queue.\n",
      ].join("\n"), "0.1.0-alpha.1.dev"), version: "0.1.0", date: "2027-03-01",
    });

    assert.match(changelog, /## \[0\.1\.0\] - 2027-03-01\n\nThe first full version\.\n\n### Added\n\nSongs come from many games\.\n- A Music screen\nwith a queue\.\n\n### Fixed\n\n- A late fix\.\n/);
  });

  it("get the lines of changelog.d under their headings, after the ones in CHANGELOG.md", () => {
    const older = "## [0.1.0-alpha.1] - 2026-12-24\n\n### Added\n\n- The first one.\n";
    const result = prepare({
      ...files(`## [Unreleased]\n\n### Fixed\n\n- An old line.\n\n### Added\n\n- A line in both.\n\n${older}`, "0.1.0-alpha.1.dev"),
      files: [
        { name: "7.fixed.md", text: "A crash.\nA freeze.\n" },
        { name: "8.added.md", text: "- A line in both.\n- A screen.\n" },
        { name: "9.removed.md", text: "A button.\n" },
      ],
      version: "0.1.0-alpha.2", date: "2026-12-30",
    });

    assert.equal(result.changelog, `# Changelog\n\nAll changes.\n\n## [0.1.0-alpha.2] - 2026-12-30\n\n### Added\n\n- A line in both.\n- A screen.\n\n### Removed\n\n- A button.\n\n### Fixed\n\n- An old line.\n- A crash.\n- A freeze.\n\n${older}`);
  });

  it("are made from changelog.d alone, after a release has left no Unreleased heading", () => {
    const released = files("## [0.1.0-alpha.1] - 2026-12-24\n\n### Added\n\n- The first one.\n", "0.1.0-alpha.1.dev");
    const line = [{ name: "7.fixed.md", text: "A crash.\n" }];

    assert.match(
      prepare({ ...released, files: line, version: "0.1.0-alpha.2", date: "2026-12-30" }).changelog,
      /All changes\.\n\n## \[0\.1\.0-alpha\.2\] - 2026-12-30\n\n### Fixed\n\n- A crash\.\n\n## \[0\.1\.0-alpha\.1\]/,
    );
    const full = prepare({ ...released, files: line, version: "0.1.0", date: "2027-03-01" }).changelog;
    assert.match(full, /## \[0\.1\.0\] - 2027-03-01\n\n### Added\n\n- The first one\.\n\n### Fixed\n\n- A crash\.\n\n/);
  });

  it("are not made while a file or a heading would be left out", () => {
    const alpha = { ...files("## [Unreleased]\n\n### Added\n\n- One.\n", "0.1.0-alpha.0.dev"), version: "0.1.0-alpha.1", date: "2026-12-24" };

    assert.throws(() => prepare({ ...alpha, files: [{ name: "7.fix.md", text: "Two.\n" }] }), /ERR_GOV_CHANGELOG_FILE_INVALID/);
    const typo = { ...alpha, changelog: alpha.changelog.replace("- One.", "- One.\n\n### Fix\n\n- Two."), files: [{ name: "7.fixed.md", text: "Three.\n" }] };
    assert.throws(() => prepare(typo), /"### Fix" is not a standard/);
  });

  it("remove the files they took lines from, and keep the README", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-release-lines-"));
    try {
      for (const folder of ["scripts", "changelog.d", "OpenRT", "OpenRT.Tests/Formats"]) fs.mkdirSync(path.join(root, folder), { recursive: true });
      for (const script of ["prepare-release.mjs", "check-repo-governance.mjs", "release-notes.mjs"]) {
        fs.copyFileSync(path.join(path.dirname(fileURLToPath(import.meta.url)), script), path.join(root, "scripts", script));
      }
      const made = files("", "0.1.0-alpha.0.dev");
      fs.writeFileSync(path.join(root, "CHANGELOG.md"), `${made.changelog}## [Unreleased]\n`);
      fs.writeFileSync(path.join(root, "OpenRT/OpenRT.csproj"), made.project);
      fs.writeFileSync(path.join(root, "OpenRT.Tests/Formats/FormatKeysTests.cs"), made.versionTest);
      fs.writeFileSync(path.join(root, "changelog.d/README.md"), "About this folder.\n");
      fs.writeFileSync(path.join(root, "changelog.d/7.added.md"), "A screen.\n");

      execFileSync(process.execPath, [path.join(root, "scripts/prepare-release.mjs"), "0.1.0-alpha.1"], { stdio: "pipe" });

      assert.match(fs.readFileSync(path.join(root, "CHANGELOG.md"), "utf8"), /### Added\n\n- A screen\.\n/);
      assert.deepEqual(fs.readdirSync(path.join(root, "changelog.d")), ["README.md"]);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  });

  it("are not made for another version than the project plans", () => {
    const alpha = files("## [Unreleased]\n\n### Fixed\n\n- One.\n\n## [0.1.0-alpha.3] - 2026-12-30\n\n### Added\n\n- Two.\n", "0.1.0-alpha.3.dev");

    assert.throws(() => prepare({ ...alpha, version: "0.1.1", date: "2027-01-01" }), /plans 0\.1\.0, not 0\.1\.1/);
  });

  it("are left alone when the version test expects something else", () => {
    const odd = files("## [Unreleased]\n\n### Added\n\n- One.\n", "0.1.0-alpha.0.dev");

    assert.throws(() => prepare({ ...odd, versionTest: "nothing", version: "0.1.0-alpha.1", date: "2026-12-24" }), /does not expect the version/);
  });

  it("can be made from the ones in this repository", () => {
    const read = (name) => fs.readFileSync(path.join(path.dirname(fileURLToPath(import.meta.url)), "..", name), "utf8");
    const changelog = read("CHANGELOG.md");
    const lines = readChangelogFiles(path.join(path.dirname(fileURLToPath(import.meta.url)), ".."));
    const project = read("OpenRT/OpenRT.csproj");
    const planned = project.match(/<Version>([^<]+)\.dev</)?.[1];
    // The repository check says what is wrong with a file or the version. A failure here comes first and would hide it.
    if (!planned || validateChangelogFiles(lines).length > 0 || !unreleasedSection(changelog, lines)) return;
    const version = planned.replace(/\d+$/, (number) => Number(number) + 1);

    assert.doesNotThrow(() => prepare({
      changelog, project, versionTest: read("OpenRT.Tests/Formats/FormatKeysTests.cs"), files: lines, version, date: "2099-01-01",
    }));
  });
});

describe("one list from several", () => {
  it("names a line only once", () => {
    assert.equal(combine(["### Added\n\n- One.\n- Two.", "### Added\n\n- One.\n- Three."]), "### Added\n\n- One.\n- Two.\n- Three.");
  });
});
