// Shows what the next release will say, and moves the lines a branch adds to CHANGELOG.md into changelog.d/.
// usage: node scripts/changelog.mjs show                       the lines of CHANGELOG.md and changelog.d/ that are unreleased
//        node scripts/changelog.mjs move [<issue>] [<base>]    base is the branch this one was cut from, origin/main by default
// Without an issue number, "move" names the files after the branch.
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

import {
  CHANGELOG_FOLDER,
  CHANGELOG_HEADINGS,
  changelogFileLines,
  parseChangelogFileName,
  readChangelogFiles,
  validateChangelogFiles,
} from "./check-repo-governance.mjs";
import { unreleasedSection } from "./prepare-release.mjs";

const CHANGELOG = "CHANGELOG.md";

const refuse = (code, message) => {
  throw new Error(`${code}: ${message}`);
};

const readText = (file) => fs.readFileSync(file, "utf8").replace(/\r\n/g, "\n");

/** CHANGELOG.md as it would read now, without the older releases. */
export function show(root) {
  const files = readChangelogFiles(root);
  const findings = validateChangelogFiles(files);
  if (findings.length > 0) throw new Error(findings.map(({ code, message }) => `${code}: ${message}`).join("\n"));
  return `# Changelog\n\n## [Unreleased]\n\n${unreleasedSection(readText(path.join(root, CHANGELOG)), files)}\n`;
}

/** The bullets of a changelog, each with its release, its heading and the lines it takes up. */
function bulletsOf(lines) {
  const bullets = [];
  let release = null;
  let heading = null;
  let open = null;
  lines.forEach((line, index) => {
    if (line.startsWith("#")) {
      if (line.startsWith("## ")) [release, heading] = [line.match(/^## \[([^\]]+)\]/)?.[1] ?? null, null];
      if (line.startsWith("### ")) heading = line.slice(4).trim();
      open = null;
    } else if (!line.trim()) {
      open = null;
    } else if (/^[-*+] /.test(line)) {
      open = release && CHANGELOG_HEADINGS.includes(heading) ? { release, heading, start: index, length: 1, text: line.slice(2).trim() } : null;
      if (open) bullets.push(open);
    } else if (open) {
      // A sentence that goes on below its bullet is one line in a file.
      open.length += 1;
      open.text += ` ${line.trim()}`;
    }
  });
  return bullets;
}

/**
 * The bullets that only `now` has. Where the branch also took bullets away under the same heading, as many of the new ones
 * stay in CHANGELOG.md: that is a rewording of a line, and it has to stay where the line stood.
 */
function addedBullets(before, now) {
  const place = ({ release, heading }) => `${release}\n${heading}`;
  const key = (bullet) => `${place(bullet)}\n${bullet.text}`;
  const standing = new Map();
  for (const bullet of before) standing.set(key(bullet), [...(standing.get(key(bullet)) ?? []), bullet]);
  const fresh = now.filter((bullet) => !standing.get(key(bullet))?.pop());
  const gone = new Map();
  for (const bullet of [...standing.values()].flat()) gone.set(place(bullet), (gone.get(place(bullet)) ?? 0) + 1);

  // A release that the branch itself adds is not the business of this command.
  const releases = new Set(["Unreleased", ...before.map(({ release }) => release)]);
  const moved = [];
  let reworded = 0;
  for (const bullet of fresh.filter(({ release }) => releases.has(release))) {
    const taken = gone.get(place(bullet)) ?? 0;
    if (taken > 0) {
      gone.set(place(bullet), taken - 1);
      reworded += 1;
    } else {
      moved.push(bullet);
    }
  }
  return { moved, reworded };
}

/** Drops the headings that have nothing under them and that `before` does not have. */
function withoutNewEmptyHeadings(lines, before) {
  const result = [...lines];
  for (const level of [3, 2]) {
    const mark = `${"#".repeat(level)} `;
    for (let index = result.length - 1; index >= 0; index -= 1) {
      if (!result[index].startsWith(mark) || before.includes(result[index])) continue;
      const next = result.slice(index + 1).findIndex((line) => line.trim() !== "");
      const following = next === -1 ? null : result[index + 1 + next];
      const isEmpty = following === null || (/^#{2,3} /.test(following) && following.indexOf(" ") <= level);
      if (isEmpty) result.splice(index, next === -1 ? result.length - index : next + 1);
    }
  }
  return result;
}

const slugOf = (branch) => branch.slice(branch.lastIndexOf("/") + 1).toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-|-$/g, "");

/**
 * Writes the lines that the branch adds to CHANGELOG.md, committed or not, as files of the changelog folder, and takes them
 * out of CHANGELOG.md. A line that a file there already has is not written twice. It commits nothing.
 */
export function move({ root, issue, base = "origin/main" }) {
  if (issue !== undefined && !/^[1-9]\d*$/.test(issue)) refuse("ERR_CHANGELOG_MOVE_ISSUE", `"${issue}" is not an issue number such as 12`);
  const git = (...args) => execFileSync("git", args, { cwd: root, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
  let before;
  try {
    before = git("show", `${git("merge-base", base, "HEAD").trim()}:${CHANGELOG}`).replace(/\r\n/g, "\n");
  } catch (error) {
    refuse("ERR_CHANGELOG_MOVE_BASE", `git cannot compare with "${base}": ${String(error.stderr || error.message).trim()}. Run git fetch origin, or name the branch this one was cut from.`);
  }
  const lines = readText(path.join(root, CHANGELOG)).split("\n");
  const { moved, reworded } = addedBullets(bulletsOf(before.split("\n")), bulletsOf(lines));
  if (moved.length === 0) return { written: [], reworded, findings: [] };

  const id = issue ?? `+${slugOf(git("rev-parse", "--abbrev-ref", "HEAD").trim())}`;
  if (!parseChangelogFileName(`${id}.fixed.md`)) refuse("ERR_CHANGELOG_MOVE_ISSUE", "this branch has no name to call a file after; give the issue number");
  const known = new Set(readChangelogFiles(root).flatMap(({ text }) => changelogFileLines(text ?? "")));
  const written = [];
  fs.mkdirSync(path.join(root, CHANGELOG_FOLDER), { recursive: true });
  for (const heading of CHANGELOG_HEADINGS) {
    const added = [...new Set(moved.filter((bullet) => bullet.heading === heading).map(({ text }) => text))].filter((text) => !known.has(text));
    if (added.length === 0) continue;
    const name = `${id}.${heading.toLowerCase()}.md`;
    const file = path.join(root, CHANGELOG_FOLDER, name);
    const already = fs.existsSync(file) ? changelogFileLines(readText(file)) : [];
    fs.writeFileSync(file, `${[...already, ...added].join("\n")}\n`);
    written.push(`${CHANGELOG_FOLDER}/${name}`);
  }

  const taken = new Set(moved.flatMap(({ start, length }) => Array.from({ length }, (_, offset) => start + offset)));
  const rest = withoutNewEmptyHeadings(lines.filter((_, index) => !taken.has(index)), before.split("\n")).join("\n");
  // With nothing else changed, the file is that of the base again, blank lines included.
  const squeezed = (text) => text.replace(/\n{2,}/g, "\n");
  fs.writeFileSync(path.join(root, CHANGELOG), squeezed(rest) === squeezed(before) ? before : rest);
  return { written, reworded, findings: validateChangelogFiles(readChangelogFiles(root)) };
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const [what, issue, base, ...more] = process.argv.slice(2);
  if (!((what === "show" && issue === undefined) || (what === "move" && more.length === 0))) {
    console.error("usage: node scripts/changelog.mjs show | move [<issue>] [<base>]");
    process.exit(64);
  }
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
  try {
    if (what === "show") {
      process.stdout.write(show(root));
    } else {
      const { written, reworded, findings } = move({ root, issue, base });
      if (reworded > 0) console.log(`[INFO] ${reworded} line(s) stay in ${CHANGELOG}: the branch rewords lines that stand there.`);
      for (const { code, message } of findings) console.log(`[WARN] ${code}: ${message}`);
      if (written.length > 0) {
        console.log(`[SUCCESS] wrote ${written.join(", ")}.`);
        console.log(`Next: git add ${CHANGELOG} ${written.join(" ")} && git commit -m "docs(repo): move changelog lines into files"`);
      } else {
        console.log(`[SUCCESS] nothing to move: ${CHANGELOG} gets no new line from this branch that a file does not have.`);
      }
    }
  } catch (error) {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  }
}
