import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import { checkNextVersion, combine, prepare } from "./prepare-release.mjs";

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
    if (!/^## \[Unreleased\]/m.test(changelog)) return;
    const project = read("OpenRT/OpenRT.csproj");
    const version = project.match(/<Version>([^<]+)\.dev</)[1].replace(/\d+$/, (number) => Number(number) + 1);

    assert.doesNotThrow(() => prepare({
      changelog, project, versionTest: read("OpenRT.Tests/Formats/FormatKeysTests.cs"), version, date: "2099-01-01",
    }));
  });
});

describe("one list from several", () => {
  it("names a line only once", () => {
    assert.equal(combine(["### Added\n\n- One.\n- Two.", "### Added\n\n- One.\n- Three."]), "### Added\n\n- One.\n- Two.\n- Three.");
  });
});
