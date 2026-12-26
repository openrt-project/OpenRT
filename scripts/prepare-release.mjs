// Turns the files of a release pull request: the version, its test and CHANGELOG.md, which gets the lines of changelog.d/.
// It removes the files it took them from, and changes nothing on GitHub.
// usage: node scripts/prepare-release.mjs <version>
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

import {
  CHANGELOG_FOLDER,
  CHANGELOG_HEADINGS,
  changelogFileLines,
  compareVersions,
  parseChangelogFileName,
  parseVersion,
  readChangelogFiles,
  validateChangelogContent,
  validateChangelogFiles,
  validateProjectVersionAgreement,
} from "./check-repo-governance.mjs";
import { changelogSection } from "./release-notes.mjs";

const PROJECT = "OpenRT/OpenRT.csproj";
const VERSION_TEST = "OpenRT.Tests/Formats/FormatKeysTests.cs";
const CHANGELOG = "CHANGELOG.md";

const refuse = (message) => {
  throw new Error(`ERR_RELEASE_VERSION: ${message}`);
};

/** The versions that have a section in the changelog, newest first. */
export function releasedVersions(changelog) {
  return [...changelog.matchAll(/^## \[([^\]]+)\] - \d{4}-\d{2}-\d{2}\s*$/gm)].map(([, version]) => version);
}

/** Refuses a version that goes back, or an alpha or beta that skips a number. `latest` is the newest release, or undefined before the first one. */
export function checkNextVersion(version, latest) {
  const next = parseVersion(version);
  if (!next || next.isDevelopment) refuse(`"${version}" is no release; it looks like 0.1.0-alpha.1, 0.1.0-beta.1 or 0.1.0`);
  if (latest !== undefined && !(compareVersions(version, latest) > 0)) refuse(`${version} is not newer than ${latest}`);

  const [, full, stage, number] = version.match(/^(.+)-(alpha|beta)\.(\d+)$/) ?? [];
  if (!stage) return;
  const before = latest?.startsWith(`${full}-${stage}.`) ? Number(latest.slice(latest.lastIndexOf(".") + 1)) : 0;
  if (Number(number) !== before + 1) refuse(`the next ${stage} is ${full}-${stage}.${before + 1}, not ${version}`);
}

/** The entries of a section by heading. A line that goes on below a bullet stays with it. */
export function entriesOf(section) {
  const entries = new Map();
  let heading = null;
  for (const line of section.split("\n")) {
    if (line.startsWith("### ")) heading = line.slice(4).trim();
    else if (line.trim() && heading) {
      const lines = entries.get(heading) ?? [];
      const startsEntry = /^[-*+] /.test(line) || lines.length === 0;
      entries.set(heading, startsEntry ? [...lines, line] : [...lines.slice(0, -1), `${lines.at(-1)}\n${line}`]);
    }
  }
  return entries;
}

/** Joins sections, oldest first, into one that reads as if there had been no alphas and betas. */
export function combine(sections) {
  const all = sections.map(entriesOf);
  return CHANGELOG_HEADINGS.map((heading) => [heading, [...new Set(all.flatMap((entries) => entries.get(heading) ?? []))]])
    .filter(([, lines]) => lines.length > 0)
    .map(([heading, lines]) => `### ${heading}\n\n${lines.join("\n")}`)
    .join("\n\n");
}

/**
 * What is unreleased: the section of CHANGELOG.md, followed under each heading by the lines of the changelog folder. `files`
 * come from readChangelogFiles and have to be free of findings.
 */
export function unreleasedSection(changelog, files) {
  const section = changelogSection(changelog, "Unreleased") ?? "";
  if (files.length === 0) return section;
  const added = files.map(({ name, text }) =>
    `### ${parseChangelogFileName(name).heading}\n\n${changelogFileLines(text).map((line) => `- ${line}`).join("\n")}`);
  const opening = section.split(/^### /m)[0].trim();
  return [opening, combine([section, ...added])].filter(Boolean).join("\n\n");
}

const refuseFindings = (findings) => {
  if (findings.length > 0) throw new Error(findings.map(({ code, message }) => `${code}: ${message}`).join("\n"));
};

/** The three files as they belong into the release pull request. `files` are those of the changelog folder. */
export function prepare({ changelog, project, versionTest, files = [], version, date }) {
  // A heading or a file that cannot be read would be left out of the joined list without a word.
  refuseFindings([...validateChangelogContent(CHANGELOG, changelog).findings, ...validateChangelogFiles(files)]);
  const released = releasedVersions(changelog);
  checkNextVersion(version, released[0]);
  const current = project.match(/<Version>([^<]+)<\/Version>/)?.[1] ?? "";
  if (current.split("-")[0] !== version.split("-")[0]) refuse(`${PROJECT} plans ${current.split("-")[0]}, not ${version.split("-")[0]}`);

  const unreleased = unreleasedSection(changelog, files);
  const stages = version.includes("-") ? [] : released.filter((other) => other.startsWith(`${version}-`));
  if (!unreleased && stages.length === 0) refuse(`CHANGELOG.md and ${CHANGELOG_FOLDER}/ have nothing new for ${version}`);
  // Alphas and betas keep their sections, but this one is replaced, so its introduction moves along.
  const opening = unreleased.split(/^### /m)[0].trim();
  const text = stages.length === 0
    ? unreleased
    : [opening, combine([...stages.reverse().map((other) => changelogSection(changelog, other)), unreleased])].filter(Boolean).join("\n\n");

  const heading = `## [${version}] - ${date}`;
  const older = changelog.search(/^## \[(?!Unreleased\])/m);
  const intro = changelog.slice(0, changelog.search(/^## /m));
  const newChangelog = `${intro}${heading}\n\n${text}\n${older === -1 ? "" : `\n${changelog.slice(older)}`}`;

  const expectation = `Assert.That(GameVersion.Current, Is.EqualTo("${current}"));`;
  if (!versionTest.includes(expectation)) refuse(`${VERSION_TEST} does not expect the version of ${PROJECT}, ${current}`);

  const newProject = project.replace(`<Version>${current}</Version>`, `<Version>${version}</Version>`);
  const { findings, latestReleaseVersion, hasUnreleasedEntries } = validateChangelogContent(CHANGELOG, newChangelog);
  refuseFindings([...findings, ...validateProjectVersionAgreement(newProject, latestReleaseVersion, hasUnreleasedEntries)]);
  return {
    changelog: newChangelog,
    project: newProject,
    versionTest: versionTest.replace(expectation, expectation.replace(current, version)),
    combined: stages.length > 0,
  };
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const version = process.argv[2];
  if (!version || process.argv.length !== 3) {
    console.error("usage: node scripts/prepare-release.mjs <version>");
    process.exit(64);
  }
  const root = path.join(path.dirname(fileURLToPath(import.meta.url)), "..");
  const file = (name) => path.join(root, name);
  const read = (name) => fs.readFileSync(file(name), "utf8");
  try {
    const now = new Date();
    const date = [now.getFullYear(), now.getMonth() + 1, now.getDate()].map((part) => String(part).padStart(2, "0")).join("-");
    const files = readChangelogFiles(root);
    const result = prepare({ changelog: read(CHANGELOG), project: read(PROJECT), versionTest: read(VERSION_TEST), files, version, date });
    fs.writeFileSync(file(CHANGELOG), result.changelog);
    fs.writeFileSync(file(PROJECT), result.project);
    fs.writeFileSync(file(VERSION_TEST), result.versionTest);
    // Only now, with their lines written down.
    for (const { name } of files) fs.rmSync(file(path.join(CHANGELOG_FOLDER, name)));
    console.log(`[SUCCESS] ${CHANGELOG}, ${PROJECT} and ${VERSION_TEST} say ${version}.`);
    if (files.length > 0) console.log(`[INFO] ${files.length} file(s) of ${CHANGELOG_FOLDER}/ are gathered and removed; commit that too.`);
    console.log(result.combined
      ? "Next: write a short introduction and the highlights above the first heading of the new section, and tidy up its list."
      : "Next: read the new section once and make its lines fit together.");
    console.log(`Then open the pull request "chore(release): ${version}" from chore/release-${version.replaceAll(".", "-")}.`);
  } catch (error) {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  }
}
