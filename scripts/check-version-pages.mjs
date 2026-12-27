// Checks the pages of docs/versions/, which list every version of a stored format or a rule (docs/versions/README.md).
// usage: node scripts/check-version-pages.mjs
// In a run on GitHub, GITHUB_EVENT_NAME is set and a draft version fails; BASE_SHA is what the entries are compared with. Without
// them, as on a contributor's computer, a draft is allowed and the comparison is with origin/main.
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";

import { isValidCalendarDate } from "./check-repo-governance.mjs";

export const PAGES_FOLDER = "docs/versions";

/** The points of an entry, in their order. Each is one line, such as "- Changed: ...". */
export const ENTRY_LINES = ["Changed", "Why", "Features", "Old data", "Examples", "Change"];

const PAGE_NAME_PATTERN = /^[a-z][a-z0-9-]*\.md$/;
const VERSION_PATTERN = /^(\d{4}-\d{2}-\d{2})(?:\.([2-9]|[1-9]\d+))?$/;
const DRAFT_PATTERN = /^draft(?:-[a-z0-9]+)*$/;
const FEATURE_PATTERN = /^[a-z][a-z0-9-]*(?:\.[a-z][a-z0-9-]*)+$/;
const CODE_LINE_PATTERN = /^In code: `([^`]+)`, `([A-Za-z_]\w*)`$/;
const RETIRED_LINE_PATTERN = /^No longer in code since (\S+)\.$/;
// What a constant holds that is a version: alone, or after the name of its thing.
const VERSION_VALUE_PATTERN = /^(?:([a-z][a-z0-9-]*) )?(\S+)$/;
const NO_COMMIT_PATTERN = /^0*$/;

const finding = (code, message) => ({ code, message });

// Text of a page goes into a message in this form only, so that a stray line break cannot start a workflow command in the log.
const quoted = (text) => JSON.stringify(text.length > 80 ? `${text.slice(0, 80)}...` : text);

/** The parts of a version such as 2027-02-03 or 2027-02-03.2, or null for any other text, a draft included. */
export function parseDatedVersion(text) {
  const [, date, revision] = text.match(VERSION_PATTERN) ?? [];
  if (date === undefined || !isValidCalendarDate(date)) return null;
  return { date, revision: Number(revision ?? 1) };
}

/** Negative when `a` is older than `b`, zero when they are equal. As text, 2027-02-03.10 would come before 2027-02-03.2. */
export function compareDatedVersions(a, b) {
  if (a.date !== b.date) return a.date < b.date ? -1 : 1;
  return a.revision - b.revision;
}

/** The version for a store that takes only a number, YYYYMMDDNN, or null when the two digits for the day are not enough. */
export function numberForm({ date, revision }) {
  return revision > 99 ? null : Number(`${date.replaceAll("-", "")}${String(revision).padStart(2, "0")}`);
}

/** The version a change gets today: the date in UTC, with a number when the page already has an entry of today. */
export function nextVersion(entries, now) {
  const today = now.toISOString().slice(0, 10);
  const last = Math.max(0, ...entries.filter(({ version }) => version?.date === today).map(({ version }) => version.revision));
  return last === 0 ? today : `${today}.${last + 1}`;
}

// A path of this repository with "/" between folders, so that a page cannot name something outside of it.
function isRepositoryPath(text) {
  return !/[\\:]/.test(text) && text.split("/").every((part) => part !== "" && part !== "." && part !== "..");
}

function readEntryLines(thing, entry, lines, at, broken) {
  const written = lines.filter(({ text }) => text.trim() !== "");
  const values = {};
  const labels = written.map(({ text }) => {
    const label = ENTRY_LINES.find((one) => text === `- ${one}:` || text.startsWith(`- ${one}: `));
    if (label) values[label] ??= text.slice(label.length + 3).trim();
    return label;
  });
  const odd = labels.findIndex((label, index) => index >= ENTRY_LINES.length || label !== ENTRY_LINES[index]);
  if (odd !== -1 || labels.length < ENTRY_LINES.length) {
    const found = odd === -1 ? "the entry ends" : `there is ${quoted(written[odd].text)}`;
    const wanted = ENTRY_LINES[odd === -1 ? labels.length : odd];
    const rule = `Every entry has these six lines in this order: ${ENTRY_LINES.map((label) => `"- ${label}: "`).join(", ")}.`;
    broken(odd === -1 ? at : written[odd].lineNo, `expected ${wanted ? `"- ${wanted}: "` : "nothing after the last line of the entry"}, but ${found}. ${rule}`);
    return;
  }
  const blank = ENTRY_LINES.findIndex((label) => values[label] === "" || /^<(?!https?:\/\/)[^<>]*>$/.test(values[label]));
  if (blank !== -1) {
    broken(written[blank].lineNo, `"- ${ENTRY_LINES[blank]}:" is empty or still holds a placeholder.`);
    return;
  }

  if (values.Features !== "none") {
    entry.features = values.Features.split(",").map((name) => name.trim());
    for (const name of entry.features.filter((one) => !FEATURE_PATTERN.test(one))) {
      broken(written[2].lineNo, `${quoted(name)} is not a valid feature name. Write "none", or lowercase names with a dot (such as notes.rolls) separated by commas.`);
    }
  }
  const folder = values.Examples.replace(/\/$/, "");
  if (!isRepositoryPath(folder) || !folder.endsWith(`/${entry.name}`)) {
    broken(
      written[4].lineNo,
      `"- Examples:" must be a path in this repository that ends in /${entry.name}/, such as OpenRT.Tests/Fixtures/Versions/${thing}/${entry.name}/, not ${quoted(values.Examples)}.`,
    );
  } else {
    entry.examples = folder;
  }
  if (!/^#[1-9]\d*(?:, #[1-9]\d*)*$/.test(values.Change)) {
    broken(written[5].lineNo, `"- Change: " names the issue or the pull request, such as "- Change: #12". It says ${quoted(values.Change)}.`);
  }
}

/**
 * Reads a page. An entry has the `name` from its heading, its `version` (null for a draft or a name with another form), its
 * `text`, `features` and `examples` (null when the line cannot be used). `code` is where the program holds the version, or null
 * when it holds none any more.
 */
export function parseVersionPage(name, content) {
  const filePath = `${PAGES_FOLDER}/${name}`;
  const thing = name.replace(/\.md$/, "");
  const findings = [];
  const broken = (lineNo, message) => findings.push(finding("ERR_GOV_VERSION_PAGE_INVALID", `${filePath}:${lineNo} ${message}`));
  const lines = content.replace(/\r\n/g, "\n").split("\n").map((text, index) => ({ text: text.trimEnd(), lineNo: index + 1 }));
  const starts = lines.flatMap(({ text }, index) => (text.startsWith("## ") ? [index] : []));

  const places = lines.slice(0, starts[0]).filter(({ text }) => /^(?:In code:|No longer in code)/.test(text));
  const [, file, constant] = places[0]?.text.match(CODE_LINE_PATTERN) ?? [];
  let code = null;
  const isRetired = places.length === 1 && isValidCalendarDate(places[0].text.match(RETIRED_LINE_PATTERN)?.[1] ?? "");
  if (isRetired) {
    // The entries stay for data that somebody still has.
  } else if (places.length !== 1 || file === undefined || !isRepositoryPath(file)) {
    broken(
      places.at(-1)?.lineNo ?? 1,
      "needs one line above the entries that says where the version is, such as: In code: `OpenRT/Formats/OrtmPackage.cs`, `Version` (or: No longer in code since 2027-05-01.)",
    );
  } else {
    code = { file, constant };
  }
  if (starts.length === 0) broken(1, 'has no entry. An entry starts with its version, such as "## 2027-02-03", or "## draft" on a branch.');

  const entries = starts.map((start, index) => {
    const body = lines.slice(start + 1, starts[index + 1]);
    const heading = lines[start].text;
    const entry = { name: heading.slice(3).trim(), lineNo: start + 1, isDraft: false, version: null, features: [], examples: null };
    entry.isDraft = DRAFT_PATTERN.test(entry.name);
    entry.version = parseDatedVersion(entry.name);
    entry.text = [heading, ...body.map(({ text }) => text)].join("\n").trimEnd();
    if (!entry.isDraft && !entry.version) {
      broken(
        start + 1,
        `${quoted(entry.name)} is not a valid version. Use a real UTC date such as 2027-02-03 (with .2 for a second version that day, never .1), or draft or draft-<topic> on a branch.`,
      );
    } else {
      readEntryLines(thing, entry, body, start + 1, broken);
    }
    return entry;
  });
  return { name, filePath, thing, code, entries, findings };
}

/** Returns findings when versions do not fall from top to bottom, lie in the future, or a draft stands below another entry. */
export function validateOrder({ filePath, entries }, now) {
  const findings = [];
  const wrong = (entry, message) => findings.push(finding("ERR_GOV_VERSION_PAGE_ORDER", `${filePath}:${entry.lineNo} ${message}`));
  const today = now.toISOString().slice(0, 10);
  let above = null;
  for (const [index, entry] of entries.entries()) {
    if (entry.isDraft && index > 0) wrong(entry, `${entry.name} stands below another entry. A page has one draft at most, at the top.`);
    if (!entry.version) continue;
    if (entry.version.date > today) wrong(entry, `${entry.name} is in the future. The date is in UTC, where today is ${today}.`);
    if (above && compareDatedVersions(entry.version, above.version) >= 0) {
      wrong(
        above,
        `${above.name} is not newer than ${entry.name} below it. The newest version stands at the top, and each stands there once. If ${entry.name} reached main first, give yours the next free version, ${nextVersion(entries, now)}.`,
      );
    }
    above = entry;
  }
  return findings;
}

const CONSTANT_PATTERN =
  /^[ \t]*(?:(?:public|internal|protected|private|new)[ \t]+)*const[ \t]+(?:string|int|uint|long|ulong)[ \t]+(\w+)\s*=\s*(?:"([^"\\\n]*)"|(-?\d[\d_]*))\s*;(?:[ \t]*\/\/[ \t]*(not a version of OpenRT)\b)?/gm;

/** The constants of a C# file whose value is a text or a number that is written out. */
function readConstants(source) {
  return [...source.matchAll(CONSTANT_PATTERN)].map(([, name, text, number, mark]) => ({
    name,
    value: text ?? Number(number.replaceAll("_", "")),
    isForeign: mark !== undefined,
  }));
}

/** The value of a C# constant that holds a text or a number, or null when the file does not have exactly one of that name. */
export function readConstant(source, constant) {
  const found = readConstants(source).filter(({ name }) => name === constant);
  return found.length === 1 ? found[0].value : null;
}

/** Returns findings when the newest version of a page is not the one in the program. */
export function validateCodeVersion({ filePath, thing, code, entries }, root) {
  const [newest] = entries;
  if (!code || !newest || (!newest.version && !newest.isDraft)) return [];
  const differs = (message) => [finding("ERR_GOV_VERSION_PAGE_CODE_MISMATCH", `${filePath}: ${message}`)];
  const file = path.join(root, code.file);
  const ifGone = 'If the thing left the program, the line is "No longer in code since <date>." instead.';
  if (!fs.statSync(file, { throwIfNoEntry: false })?.isFile()) return differs(`there is no file ${code.file}. Correct the line "In code:". ${ifGone}`);
  const expected = newest.isDraft ? -1 : numberForm(newest.version);
  const value = readConstant(fs.readFileSync(file, "utf8"), code.constant);
  if (value === null) {
    return differs(`${code.file} must define exactly one literal const named ${code.constant}, such as: public const string ${code.constant} = "${newest.name}"; or, as a number, ${expected}. ${ifGone}`);
  }
  if (typeof value === "number") {
    if (expected === null) return differs(`${newest.name} does not fit into a number, which has room for 99 versions a day.`);
    if (value === expected) return [];
    return differs(`the newest version is ${newest.name}, which is ${expected} as a number, but ${code.constant} in ${code.file} is ${value}.`);
  }
  if (value === newest.name || value === `${thing} ${newest.name}`) return [];
  return differs(`the newest version is ${newest.name}, but ${code.constant} in ${code.file} is ${quoted(value)}. Expected "${newest.name}" or "${thing} ${newest.name}".`);
}

/**
 * Returns findings for constants that hold a version no page has. A dated one may stand in any constant when a page lists it,
 * because code that reads old data names old versions. A draft is only ever the version of the constant that its page names.
 * Numbers are left out: -1 alone does not say that it is a version.
 */
export function validateConstants(file, source, pages) {
  return readConstants(source).flatMap(({ name, value, isForeign }) => {
    const [, thing, version] = String(value).match(VERSION_VALUE_PATTERN) ?? [];
    if (isForeign || typeof value !== "string" || version === undefined) return [];
    const isDraft = DRAFT_PATTERN.test(version);
    if (!isDraft && !parseDatedVersion(version)) return [];
    const isNamed = pages.some(({ code }) => code?.file === file && code.constant === name);
    const isListed = !isDraft && pages.some((page) => (thing === undefined || page.thing === thing) && page.entries.some((entry) => entry.name === version));
    if (isNamed || isListed) return [];
    const missing = isDraft ? 'which no page names in its "In code:" line. Name it' : "which no page lists. Add an entry";
    return [
      finding(
        "ERR_GOV_VERSION_PAGE_MISSING",
        `${file}: ${name} is ${quoted(value)}, ${missing} in ${PAGES_FOLDER}/${thing ?? "<thing>"}.md (see ${PAGES_FOLDER}/README.md). If it belongs to something else, write "// not a version of OpenRT" after it on its line.`,
      ),
    ];
  });
}

/** Returns findings for every version that is still a draft. */
export function validateNoDraft({ filePath, code, entries }, now) {
  const next = nextVersion(entries, now);
  return entries.filter(({ isDraft }) => isDraft).map(({ name, lineNo }) =>
    finding(
      "ERR_GOV_VERSION_PAGE_DRAFT",
      `${filePath}:${lineNo} the version is still "${name}". This is expected until the change is ready to merge. Then replace it with ${next} in this heading, in ${code?.constant ?? "the constant"} (${numberForm(parseDatedVersion(next))} where it is a number), in the "- Examples:" line, in the name of that folder and inside the examples, and run the checks again.`,
    ),
  );
}

/** Returns findings for a feature that is added twice, and for a constant or a folder of examples that two pages name. */
export function validateSharedNames(pages) {
  const known = new Map();
  const findings = [];
  const claim = (what, name, place) => {
    const key = `${what} ${name}`;
    if (known.has(key)) findings.push(finding("ERR_GOV_VERSION_PAGE_INVALID", `${place} names ${what} ${quoted(name)}, which ${known.get(key)} names already. Each belongs to one place only.`));
    else known.set(key, place);
  };
  for (const { filePath, code, entries } of pages) {
    if (code) claim("the constant", `${code.file}, ${code.constant}`, filePath);
    for (const { lineNo, features } of entries) for (const name of features) claim("the feature", name, `${filePath}:${lineNo}`);
    // Within a page only a version that stands there twice repeats its folder, and the order of the entries tells of that.
    for (const folder of new Set(entries.map(({ examples }) => examples).filter(Boolean))) claim("the examples", folder, filePath);
  }
  return findings;
}

/** Returns findings when entries of `before`, the page as main has it, are gone or changed, or something new stands below them. */
export function validateKeptEntries(before, now) {
  const kept = before.entries.filter(({ version }) => version);
  if (kept.length === 0) return [];
  const rewritten = (message) => finding("ERR_GOV_VERSION_PAGE_REWRITTEN", `${before.filePath}${message}`);
  const advice = "An entry on main is never edited: put it back as it was, and write a correction as a new version at the top.";
  if (!now) return [rewritten(` is gone or has another name, but main has it. ${advice}`)];

  const findings = kept.flatMap((entry) => {
    const same = now.entries.find(({ name }) => name === entry.name);
    if (!same) return [rewritten(`: ${entry.name} is gone. ${advice}`)];
    return same.text === entry.text ? [] : [rewritten(`:${same.lineNo} ${entry.name} differs from main. ${advice}`)];
  });
  const newest = now.entries.findIndex(({ name }) => name === kept[0].name);
  const names = new Set(before.entries.map(({ name }) => name));
  for (const { name, lineNo } of newest === -1 ? [] : now.entries.slice(newest + 1).filter((entry) => !names.has(entry.name))) {
    findings.push(rewritten(`:${lineNo} ${name} is new, but stands below ${kept[0].name}, which main has. A new version goes to the top and is newer.`));
  }
  return findings;
}

/** The pages of the working tree by name, without the README and hidden files, and findings for what cannot be a page. */
function readPages(root) {
  const folder = path.join(root, PAGES_FOLDER);
  const pages = [];
  const findings = [];
  if (!fs.existsSync(folder)) return { pages, findings };
  for (const entry of fs.readdirSync(folder, { withFileTypes: true }).sort((a, b) => (a.name < b.name ? -1 : 1))) {
    if (entry.name === "README.md" || entry.name.startsWith(".")) continue;
    if (entry.isFile() && PAGE_NAME_PATTERN.test(entry.name)) {
      pages.push(parseVersionPage(entry.name, fs.readFileSync(path.join(folder, entry.name), "utf8")));
    } else {
      findings.push(
        finding(
          "ERR_GOV_VERSION_PAGE_INVALID",
          `${quoted(`${PAGES_FOLDER}/${entry.name}`)} is not a valid page. A page is a file named with lowercase letters, digits and hyphens, starting with a letter and ending in .md, such as chart-id.md.`,
        ),
      );
    }
  }
  return { pages, findings };
}

// Files that a system puts into folders by itself.
const isSystemFile = (file) => [".DS_Store", "Thumbs.db"].includes(path.basename(file));

function holdsFile(folder) {
  if (!fs.statSync(folder, { throwIfNoEntry: false })?.isDirectory()) return false;
  return fs.readdirSync(folder, { recursive: true, withFileTypes: true }).some((entry) => entry.isFile() && !isSystemFile(entry.name));
}

const listOf = (output) => output.split("\0").filter(Boolean);

/**
 * Returns findings for entries whose folder of examples is missing or empty, or holds files that git would not commit, and for
 * a folder beside them that is named like a version but belongs to no entry, such as a draft that was copied and not renamed.
 */
function validateExamples(pages, root, git) {
  const named = pages.flatMap(({ filePath, entries }) =>
    entries.filter(({ examples }) => examples).map(({ examples, lineNo }) => ({ examples, place: `${filePath}:${lineNo}` })),
  );
  const missing = named.filter(({ examples }) => !holdsFile(path.join(root, examples)));
  const findings = missing.map(({ examples, place }) =>
    finding("ERR_GOV_VERSION_PAGE_EXAMPLES", `${place} names the examples ${examples}/, but there is no file in that folder. Add at least one example.`),
  );
  const folders = [...new Set(named.map(({ examples }) => examples))];
  // An entry with another fault may not have its folder in the list.
  const parents = pages.some((page) => page.findings.length > 0) ? [] : new Set(folders.map((folder) => path.posix.dirname(folder)));
  for (const parent of parents) {
    const names = fs.existsSync(path.join(root, parent)) ? fs.readdirSync(path.join(root, parent)) : [];
    for (const folder of names.filter((name) => DRAFT_PATTERN.test(name) || parseDatedVersion(name)).map((name) => `${parent}/${name}`)) {
      if (folders.includes(folder) || !holdsFile(path.join(root, folder))) continue;
      findings.push(finding("ERR_GOV_VERSION_PAGE_EXAMPLES", `${folder}/ holds examples, but no entry names it. If a draft left it behind, remove it. If its entry is gone, put the entry back.`));
    }
  }
  if (git && folders.length > 0) {
    for (const file of listOf(git("ls-files", "--others", "--ignored", "--exclude-standard", "-z", "--", ...folders)).filter((name) => !isSystemFile(name))) {
      findings.push(finding("ERR_GOV_VERSION_PAGE_EXAMPLES", `${quoted(file)} is an example that .gitignore keeps out of the repository. Add an exception for its folder there.`));
    }
  }
  return findings;
}

/** The C# files of the program. Tests are not among them: they make up versions that nothing has. */
function programFiles(root, git) {
  return listOf(git("ls-files", "--cached", "--others", "--exclude-standard", "-z"))
    .filter((file) => file.endsWith(".cs") && !/^[^/]*\.Tests\//.test(file))
    .filter((file) => fs.existsSync(path.join(root, file)));
}

/** The commit whose entries must stay as they are, or null when BASE_SHA is not set and git finds none that origin/main shares. */
function findBase(git, given) {
  const isGiven = !NO_COMMIT_PATTERN.test(given);
  try {
    // Where the branch left main. What main got since then is not missing from the branch.
    return git("merge-base", isGiven ? given : "origin/main", "HEAD").trim();
  } catch (error) {
    if (!isGiven) return null;
    throw new Error(`git cannot compare with ${quoted(given)}, so the entries on main cannot be checked. In a shallow clone, run git fetch --unshallow. git said: ${String(error.stderr || error.message).trim()}`);
  }
}

function validateAgainst(base, pages, git, root) {
  const names = listOf(git("ls-tree", "--name-only", "-z", base, "--", `${PAGES_FOLDER}/`))
    .map((file) => path.posix.basename(file))
    .filter((name) => PAGE_NAME_PATTERN.test(name));
  const before = names.map((name) => parseVersionPage(name, git("show", `${base}:${PAGES_FOLDER}/${name}`)));
  const findings = before.flatMap((page) => validateKeptEntries(page, pages.find(({ name }) => name === page.name)));

  for (const { name, filePath, code } of before.filter((page) => page.code)) {
    const page = pages.find((one) => one.name === name);
    // A thing with a new name has a new page, which names the constant from then on.
    const isNamed = pages.some((one) => one.code?.file === code.file && one.code.constant === code.constant);
    const isRetired = page && !page.code && page.findings.length === 0 && !isNamed;
    const file = path.join(root, code.file);
    if (!isRetired || !fs.existsSync(file) || !readConstants(fs.readFileSync(file, "utf8")).some((one) => one.name === code.constant)) continue;
    findings.push(
      finding("ERR_GOV_VERSION_PAGE_CODE_MISMATCH", `${filePath} says that this is no longer in code, but ${code.file} still has ${code.constant}. Remove the constant, or put the line "In code:" back.`),
    );
  }

  const folders = [...new Set(before.flatMap(({ entries }) => entries.filter(({ version, examples }) => version && examples).map(({ examples }) => examples)))];
  if (folders.length === 0) return findings;
  // The small "a" leaves out what was added: one more example for an old version changes none of those that are there.
  for (const file of listOf(git("diff", "--name-only", "--no-renames", "--diff-filter=a", "-z", base, "--", ...folders))) {
    findings.push(
      finding(
        "ERR_GOV_VERSION_PAGE_REWRITTEN",
        `${quoted(file)} is an example of a version on main, and it differs or is gone. Put it back as it was. If the program gives another result for it, that is a new version with examples of its own.`,
      ),
    );
  }
  return findings;
}

/**
 * Checks all pages. `compared` is false when there was nothing to compare the entries with. A run that GitHub starts refuses
 * every draft, in a draft pull request too: that one can be merged as soon as it is marked as ready, before a new run ends.
 */
export function checkVersionPages({ cwd = process.cwd(), env = process.env, now = new Date() } = {}) {
  const { pages, findings } = readPages(cwd);
  // Folder names are taken as they are written, not as patterns.
  const git = fs.existsSync(path.join(cwd, ".git"))
    ? (...args) => execFileSync("git", ["--literal-pathspecs", ...args], { cwd, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"], maxBuffer: 64 * 1024 * 1024 })
    : null;
  const mayBeDraft = (env.GITHUB_EVENT_NAME || "").trim() === "";

  for (const page of pages) {
    findings.push(...page.findings, ...validateOrder(page, now), ...validateCodeVersion(page, cwd));
    if (!mayBeDraft) findings.push(...validateNoDraft(page, now));
  }
  findings.push(...validateSharedNames(pages), ...validateExamples(pages, cwd, git));

  let base = null;
  if (git) {
    for (const file of programFiles(cwd, git)) {
      findings.push(...validateConstants(file, fs.readFileSync(path.join(cwd, file), "utf8"), pages));
    }
    try {
      base = findBase(git, (env.BASE_SHA || "").trim());
    } catch (error) {
      findings.push(finding("ERR_GOV_VERSION_PAGE_BASE_UNKNOWN", error.message));
    }
    if (base) findings.push(...validateAgainst(base, pages, git, cwd));
  }
  return { findings, compared: base !== null };
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const { findings, compared } = checkVersionPages();
  for (const { code, message } of findings) console.error(`[ERROR] ${code}: ${message}`);
  if (findings.length > 0) process.exit(1);
  if (!compared) console.log("[INFO] Old entries were not compared: git finds no origin/main that this branch comes from. Run git fetch origin, or git fetch --unshallow in a shallow clone.");
  console.log(`[SUCCESS] The pages of ${PAGES_FOLDER}/ passed.`);
}
