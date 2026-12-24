// Writes the text of a Releases page: a release takes it from CHANGELOG.md, a build of main from its merged pull requests.
// usage: node scripts/release-notes.mjs <version>          a release that CHANGELOG.md has a section for
//        node scripts/release-notes.mjs build [<since>]    a build of the current commit; since is a tag or commit
// The page offers Mac downloads only with MAC_RUNNERS=true, the value of the repository variable that switches the Mac jobs on.
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

/** All that a release can offer, in the order players see it. The names never change, so links to them keep working. */
export const DOWNLOADS = [
  { system: "Windows", file: "OpenRT-win-x64.zip" },
  { system: "Windows on ARM", file: "OpenRT-win-arm64.zip" },
  { system: "Linux", file: "OpenRT-linux-x64.tar.gz" },
  { system: "Linux on ARM", file: "OpenRT-linux-arm64.tar.gz" },
  { system: "Mac with an Apple processor", file: "OpenRT-mac-apple.zip" },
  { system: "Mac with an Intel processor", file: "OpenRT-mac-intel.zip" },
];

const isForMac = (file) => file.startsWith("OpenRT-mac-");

/** The downloads of a release, with those for Macs or without them. */
export const downloadsFor = (mac) => DOWNLOADS.filter(({ file }) => mac || !isForMac(file));

const APPLE_NOT_OPENED =
  "**Mac with an Apple processor:** this download was built automatically and has not been opened on such a Mac before the release.";

/** How to get past the warnings of the systems; the steps for a Mac are there only when the page offers a Mac download. */
const firstStart = (mac) =>
  [
    `<details>
<summary>How to open it the first time</summary>

OpenRT is not signed yet, so ${mac ? "Windows and Macs warn" : "Windows warns"} about it once.
`,
    "- **Windows:** unpack the whole folder and open `OpenRT.exe`. If a blue window appears, choose **More info**, then **Run anyway**.",
    mac && "- **Mac:** open `OpenRT` once and close the warning. Then go to **System Settings > Privacy & Security**, choose **Open Anyway** and enter your password.",
    "- **Linux:** unpack the folder and open `OpenRT`. It needs a system from 2022 or later, such as Ubuntu 22.04, Debian 12 or Fedora 36.",
    "\n</details>",
  ].filter(Boolean).join("\n");

const STAGES = {
  alpha: "This is an alpha: things can still change or break.",
  beta: "This is a beta: its features are complete and being polished.",
};

/** The text under the heading of one release in CHANGELOG.md, or null when it has none. */
export function changelogSection(changelog, version) {
  const lines = changelog.replace(/\r\n/g, "\n").split("\n");
  const start = lines.findIndex((line) => line.startsWith(`## [${version}] - `) || line.trim() === `## [${version}]`);
  if (start === -1) return null;
  const length = lines.slice(start + 1).findIndex((line) => line.startsWith("## "));
  return lines.slice(start + 1, length === -1 ? undefined : start + 1 + length).join("\n").trim();
}

function downloadTable(files, link) {
  const rows = DOWNLOADS.filter(({ file }) => files.includes(file));
  return ["| System | Download |", "| :--- | :--- |", ...rows.map(({ system, file }) => `| ${system} | [${file}](${link(file)}) |`)].join("\n");
}

/**
 * The page of an alpha, a beta or a full version. `repository` is the owner and name on GitHub, `files` are the downloads of
 * the release. A page that offers the Apple download says that it was not opened unless `appleOpened` is true.
 */
export function releasePage({ version, changelog, repository, appleOpened = false, files = DOWNLOADS.map(({ file }) => file) }) {
  const changes = changelogSection(changelog, version);
  if (!changes) throw new Error(`ERR_RELEASE_NOTES_MISSING: CHANGELOG.md says nothing about ${version}`);
  const stage = STAGES[version.match(/-(alpha|beta)\./)?.[1]];
  return [
    stage,
    downloadTable(files, (file) => `https://github.com/${repository}/releases/download/v${version}/${file}`),
    !appleOpened && files.includes("OpenRT-mac-apple.zip") && APPLE_NOT_OPENED,
    firstStart(files.some(isForMac)),
    changes,
  ].filter(Boolean).join("\n\n") + "\n";
}

const GROUPS = [
  { type: "feat", heading: "New" },
  { type: "fix", heading: "Fixed" },
  { type: "perf", heading: "Faster" },
];

/**
 * Sorts the subjects of merged pull requests, such as "feat(ui): add the music screen (#55)", into plain lines. Documents,
 * tests, tools and rework inside the game are left out, because nobody who tries the build can notice them.
 */
export function changesFrom(subjects) {
  return GROUPS.map(({ type, heading }) => ({
    heading,
    lines: subjects
      .map((subject) => subject.match(/^([a-z]+)(?:\([^)]*\))?!?: (.+)$/))
      .filter((match) => match?.[1] === type)
      .map(([, , text]) => text[0].toUpperCase() + text.slice(1)),
  })).filter(({ lines }) => lines.length > 0);
}

/** The page of a build of main. `since` is the last release, or null before the first one. */
export function buildPage({ subjects, since, mac = true }) {
  const groups = changesFrom(subjects);
  const changes = groups.map(({ heading, lines }) => `### ${heading}\n\n${lines.map((line) => `- ${line}`).join("\n")}`);
  return [
    `This is a build for testing, not a release.${since ? ` The latest release is ${since.replace(/^v/, "")}.` : ""}`,
    `## ${since ? `Changes since ${since.replace(/^v/, "")}` : "Changes so far"}`,
    ...(changes.length > 0 ? changes : ["Nothing you would notice while playing."]),
    firstStart(mac),
  ].join("\n\n") + "\n";
}

export function mergedSubjects(root, since) {
  const range = since ? [`${since}..HEAD`] : ["HEAD"];
  return execFileSync("git", ["log", "--first-parent", "--format=%s", ...range], { cwd: root, encoding: "utf8" }).split("\n").filter(Boolean);
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const [what, since] = process.argv.slice(2);
  if (!what) {
    console.error("usage: node scripts/release-notes.mjs <version> | build [<since>]");
    process.exit(64);
  }
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
  const mac = process.env.MAC_RUNNERS === "true";
  try {
    const page = what === "build"
      ? buildPage({ subjects: mergedSubjects(root, since), since: since ?? null, mac })
      : releasePage({
          version: what,
          changelog: fs.readFileSync(path.join(root, "CHANGELOG.md"), "utf8"),
          repository: process.env.GITHUB_REPOSITORY ?? "openrt-project/OpenRT",
          files: downloadsFor(mac).map(({ file }) => file),
        });
    process.stdout.write(page);
  } catch (error) {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  }
}
