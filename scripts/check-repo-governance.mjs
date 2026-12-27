import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";

export const BRANCH_PATTERN =
  /^(feat|fix|refactor|perf|docs|test|chore|ci|spike)\/[a-z0-9]+(-[a-z0-9]+)*$/;
export const MAX_BRANCH_LENGTH = 56;

export const CONVENTIONAL_SUBJECT_PATTERN =
  /^(feat|fix|refactor|style|docs|test|chore|perf|ci)(\([a-z0-9-]+(\/[a-z0-9-]+)?\))?: [a-z0-9][^A-Z\r\n]{2,48}$/;
export const MAX_SUBJECT_LENGTH = 50;

export const REQUIRED_PR_HEADINGS = [
  "## What changes",
  "## Why",
  "## How it was checked",
  "## Checklist",
];

// The boxes of .github/PULL_REQUEST_TEMPLATE.md; a test keeps the two the same.
export const REQUIRED_CHECKLIST_ITEMS = [
  "Builds, tests pass, and new behavior has a test",
  "Saved data of earlier versions does not crash the game, and no file of a player is deleted without telling them",
  "`changelog.d/` has a line if players can notice it",
  "No private files, paths, keys or copyrighted songs",
];

// A pull request that was opened from an older template still passes with the wording it has.
const OLDER_CHECKLIST_WORDINGS = new Map([
  ["`changelog.d/` has a line if players can notice it", "`CHANGELOG.md` has a line if players can notice it"],
]);

// The placeholders of the same template; a test keeps them the same.
export const TEMPLATE_PLACEHOLDERS = [
  "<What a player or developer notices, in one to five lines.>",
  "<The reason, and anything a reviewer should know about how it works.>",
  "#<issue>",
  "#<plan>",
  "<Commands with their results, the charts or modes tried. For anything on screen: before and after pictures or a clip.>",
];

// GitHub appends this to the subject of a squash commit.
const SQUASH_SUFFIX_PATTERN = / \(#\d+\)$/;

// The line under "## Why" that names issues. GitHub closes an issue per keyword, so "Closes #1, #2" is not
// accepted.
const ISSUE_LINE_PATTERN =
  /^\s*(?:[-*+]\s+)?(?:closes|fixes|part of) #[1-9]\d*(?:(?:,| and) (?:closes|fixes|part of) #[1-9]\d*)*\.?\s*$/i;

// GitHub links a pull request only to an issue it closes; "Part of #1" is plain text there.
const CLOSING_WORD_PATTERN = /\b(?:closes|fixes) #[1-9]/i;

// An issue line of the template whose number was never filled in.
const BLANK_ISSUE_LINE_PATTERN = /^\s*(?:[-*+]\s+)?(?:closes|fixes|part of) #\.?\s*$/i;

const ALLOWED_GFM_TAGS = new Set(
  "a b blockquote br code del details div em h1 h2 h3 h4 h5 h6 hr i img ins kbd li ol p picture pre s source span strong sub summary sup table tbody td th thead tr ul".split(
    " ",
  ),
);

// A person may be called Claude or write from a vendor's domain, so "Claude" names the tool only with
// a product name, as a bot account, or in a trailer that has no address.
const AI_TOOL_NAME = String.raw`(?:claude(?:[ -](?:code|ai|opus|sonnet|haiku|fable|instant|\d)|\[bot\])|anthropic|openai|chatgpt|codex|copilot|gemini|cursor(?:agent)?|google-labs-jules|windsurf|aider|devin-ai)`;

// A pattern must not be able to split the same run of blanks in several ways, nor cross lines with \s:
// either makes a long run of them take quadratic time.
const FORBIDDEN_TRAILER_PATTERNS = [
  // Only the name before the address is read, so an address at a vendor's domain stays allowed.
  new RegExp(
    String.raw`^[ \t]*(?:co-authored-by|signed-off-by):(?:[^<\n]*\b${AI_TOOL_NAME}(?![a-z])|[ \t]*claude[ \t\r]*$|[^\n]*\bno-?reply@)`,
    "im",
  ),
  /\bno-?reply@(?:[a-z0-9-]+\.)*(?:anthropic|openai|google|cursor|aider)\.(?:com|ai|chat)\b/i,
  // The optional bracket covers footers that link the tool name, such as "Generated with [Name](url)".
  /\b(?:generated|created|authored)\s+(?:by|with)\s+\[?(?:(?:ai|llm)\b|anthropic|openai|chatgpt|copilot|gemini|claude(?:[ \t]+(?:code|ai|opus|sonnet|haiku|fable|\d)|\]|[ \t\r]*(?:[.!][ \t\r]*)?$))/im,
];

/** The headings of Keep a Changelog, in the order in which a release lists them. */
export const CHANGELOG_HEADINGS = ["Added", "Changed", "Deprecated", "Removed", "Fixed", "Security"];
const KEEP_A_CHANGELOG_SECTIONS = new Set(CHANGELOG_HEADINGS);

/** Where a change puts its lines for players until the next release gathers them. */
export const CHANGELOG_FOLDER = "changelog.d";
export const MAX_CHANGELOG_LINE_LENGTH = 300;

// The number of the issue, then the kind: 12.fixed.md.
const CHANGELOG_FILE_PATTERN = new RegExp(
  String.raw`^([1-9]\d*)\.(${CHANGELOG_HEADINGS.join("|").toLowerCase()})\.md$`,
);

const RELEASE_HEADING_PATTERN = /^## \[([^\]]+)\] - (\d{4}-\d{2}-\d{2})$/;

// The only forms a version takes: the releases X.Y.Z, X.Y.Z-alpha.N and X.Y.Z-beta.N, a pre-release
// with ".dev" for the builds after it, and X.Y.Z-alpha.0.dev before the first alpha.
const VERSION_PATTERN =
  /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-(alpha|beta)\.(0|[1-9]\d*)(\.dev)?)?$/;
const FIRST_DEVELOPMENT_SUFFIX = "-alpha.0.dev";

const ZERO_SHA = "0000000000000000000000000000000000000000";
const PROTECTED_BRANCHES = new Set(["main"]);
const RELEASE_BRANCH_PATTERN = /^release\/\d+\.\d+$/;

/** Validates short-lived branch naming against repository rules. */
export function validateBranchName(branchName) {
  if (typeof branchName !== "string" || branchName.length === 0) {
    return [
      {
        code: "ERR_GOV_BRANCH_NAME_INVALID",
        message: "Branch name is empty.",
      },
    ];
  }
  if (branchName.length > MAX_BRANCH_LENGTH || !BRANCH_PATTERN.test(branchName)) {
    return [
      {
        code: "ERR_GOV_BRANCH_NAME_INVALID",
        message: `Branch "${branchName}" must match ${BRANCH_PATTERN} and be <= ${MAX_BRANCH_LENGTH} characters.`,
      },
    ];
  }
  return [];
}

/** Validates pull request titles against Conventional Commit rules. */
export function validatePrTitle(title) {
  const trimmed = typeof title === "string" ? title.trim() : "";
  if (
    trimmed.length === 0 ||
    trimmed.length > MAX_SUBJECT_LENGTH ||
    trimmed.endsWith(".") ||
    !CONVENTIONAL_SUBJECT_PATTERN.test(trimmed)
  ) {
    return [
      {
        code: "ERR_GOV_PR_TITLE_INVALID",
        message: `PR title "${trimmed}" must match Conventional Commits (<= ${MAX_SUBJECT_LENGTH} chars, no trailing period).`,
      },
    ];
  }
  return [];
}

function finding(code, message) {
  return { code, message };
}

function hasForbiddenTrailer(text) {
  return FORBIDDEN_TRAILER_PATTERNS.some((pattern) => pattern.test(text));
}

/**
 * Validates a commit subject line. With `onMain` set, the " (#N)" that a squash merge appends
 * does not count, and the message asks for nothing that would rewrite main.
 */
export function validateCommitMessage(subject, sha = "HEAD", { onMain = false } = {}) {
  let trimmed = typeof subject === "string" ? subject.trim() : "";
  if (onMain) {
    trimmed = trimmed.replace(SQUASH_SUFFIX_PATTERN, "");
  }
  if (
    trimmed.length === 0 ||
    trimmed.length > MAX_SUBJECT_LENGTH ||
    trimmed.endsWith(".") ||
    !CONVENTIONAL_SUBJECT_PATTERN.test(trimmed)
  ) {
    const remedy = onMain
      ? "It is already on main: leave the history as it is and use this form from the next merge on."
      : 'Reword it with "git rebase -i origin/main" (or your pull request\'s target branch), then push with "git push --force-with-lease".';
    return [
      {
        code: "ERR_GOV_COMMIT_MESSAGE_INVALID",
        message: `Commit ${sha} subject "${trimmed}" must match Conventional Commits (<= ${MAX_SUBJECT_LENGTH} chars, no trailing period). ${remedy}`,
      },
    ];
  }
  return [];
}

/**
 * Returns findings for a commit message that credits an AI tool or a vendor noreply address. With
 * `onMain` set, the message asks for nothing that would rewrite main.
 */
export function validateCommitTrailers(fullMessage, sha = "HEAD", { onMain = false } = {}) {
  if (!hasForbiddenTrailer(typeof fullMessage === "string" ? fullMessage : "")) {
    return [];
  }
  const remedy = onMain
    ? "It is already on main: leave the history as it is and delete such lines when you merge."
    : "Remove the line from the commit message.";
  return [
    finding(
      "ERR_GOV_COMMIT_TRAILER_FORBIDDEN",
      `Commit ${sha} has an attribution line for an AI tool or a vendor noreply address. ${remedy}`,
    ),
  ];
}

// Marks each line as prose, fenced code, or a fence marker, so that headings, checkboxes and
// placeholders quoted in a code block are not read as part of the template.
function scanMarkdown(markdown) {
  let fence = null;
  return markdown
    .replace(/\r\n/g, "\n")
    .split("\n")
    .map((text) => {
      const [, marker, rest] = text.match(/^\s*(`{3,}|~{3,})(.*)$/) ?? [];
      // Backticks after a backtick marker make it inline code; only a bare marker closes a fence.
      const inlineCode = marker?.startsWith("`") && rest.includes("`");
      if (marker && !fence && !inlineCode) {
        fence = marker;
        return { text, kind: "fence" };
      }
      if (marker && fence && marker.startsWith(fence) && rest.trim() === "") {
        fence = null;
        return { text, kind: "fence" };
      }
      return { text, kind: fence ? "code" : "prose" };
    });
}

function splitSections(lines) {
  const sections = new Map();
  let current = null;
  for (const line of lines) {
    if (line.kind === "prose" && /^##\s/.test(line.text)) {
      current = line.text.trim();
      sections.set(current, sections.get(current) ?? []);
    } else if (current) {
      sections.get(current).push(line);
    }
  }
  return sections;
}

function visibleText(lines) {
  return lines
    .filter((line) => line.kind !== "fence")
    .map((line) => line.text)
    .join("\n")
    .replace(/<!--[\s\S]*?-->/g, "")
    .trim();
}

// Drops inline code. A span ends within its paragraph, so a stray backtick hides nothing further down.
function withoutCodeSpans(prose) {
  return prose
    .split(/\n[ \t]*\n/)
    .map((paragraph) => paragraph.replace(/(?<!`)(`+)(?!`)[\s\S]*?(?<!`)\1(?!`)/g, ""))
    .join("\n\n");
}

// A template placeholder counts wherever it stands outside a code block, in backticks or wrapped too.
// Any other "<...>" in backticks is code.
function findPlaceholders(prose, proseWithoutSpans) {
  const placeholders = new Set();
  const unspanned = prose.replace(/`/g, "").replace(/\s+/g, " ");
  for (const known of TEMPLATE_PLACEHOLDERS) {
    if (unspanned.includes(known)) {
      placeholders.add(known.slice(known.indexOf("<")));
    }
  }
  for (const [, inner] of proseWithoutSpans.matchAll(/<([^<>\n]+(?:\n[^<>\n]+)*)>/g)) {
    // Web and mail addresses in angle brackets are links.
    if (!/^[a-z]/i.test(inner) || /^(?:https?:\/\/|[^\s@]+@[^\s@]+$)/i.test(inner)) {
      continue;
    }
    const tag = inner.match(/^([a-z][a-z0-9]*)(?:\s[^>]*)?\/?$/i)?.[1];
    if (!tag || !ALLOWED_GFM_TAGS.has(tag.toLowerCase())) {
      placeholders.add(`<${inner.replace(/\s+/g, " ")}>`);
    }
  }
  return [...placeholders];
}

/**
 * Returns findings for a pull request body that does not fill in the template. `mustClose` is false for a pull
 * request into a release branch, because GitHub closes issues only from `main`.
 */
export function validatePrBody(body, { mustClose = true } = {}) {
  const findings = [];
  const reject = (rule, message, code = "ERR_GOV_PR_BODY_INVALID") =>
    findings.push({ code, rule, message });
  if (typeof body !== "string" || body.trim().length === 0) {
    reject("empty-body", "The pull request body is empty. Fill in .github/PULL_REQUEST_TEMPLATE.md.");
    return findings;
  }

  const lines = scanMarkdown(body);
  const sections = splitSections(lines);

  for (const heading of REQUIRED_PR_HEADINGS) {
    const section = sections.get(heading);
    if (!section) {
      reject(
        "missing-heading",
        `The heading "${heading}" is missing. Add it back as the template has it. If it is there, close the code block above it.`,
      );
    } else if (visibleText(section).length === 0) {
      reject("empty-section", `Nothing is written under "${heading}". Fill it in.`);
    }
  }

  const why = sections.get("## Why");
  if (why) {
    // An issue line inside code does not link anything on GitHub, so it does not count.
    const prose = why.filter((line) => line.kind === "prose").map((line) => line.text);
    const issueLines = prose.filter((line) => ISSUE_LINE_PATTERN.test(line));
    if (issueLines.length === 0) {
      reject(
        "issue-line",
        'Under "## Why", name the issue on its own line: "Closes #12" or "Fixes #12". Every pull request needs one, so open it first if there is none. For several issues, repeat the word: "Closes #12, closes #13".',
      );
    } else if (mustClose && !issueLines.some((line) => CLOSING_WORD_PATTERN.test(line))) {
      reject(
        "closing-issue",
        'Under "## Why", "Part of" alone links nothing on GitHub. Open an issue for this step and add "Closes #<its number>" above that line; a maintainer makes it a sub-issue of the bigger one.',
      );
    }
    for (const line of prose.filter((text) => BLANK_ISSUE_LINE_PATTERN.test(text))) {
      reject(
        "blank-issue-number",
        `"${line.trim()}" under "## Why" has no issue number. Add the number, or delete the line.`,
      );
    }
    const written = visibleText(why)
      .split("\n")
      .filter((line) => line.trim().length > 0);
    const isIssueLine = (line) =>
      ISSUE_LINE_PATTERN.test(line) || BLANK_ISSUE_LINE_PATTERN.test(line);
    if (written.length > 0 && written.every(isIssueLine)) {
      reject("no-reason", 'Nothing is written under "## Why" but the issue. Say why the change is needed.');
    }
  }

  const checklist = sections.get("## Checklist");
  if (checklist) {
    const boxes = checklist
      .filter((line) => line.kind === "prose")
      .map((line) => line.text.match(/^[ \t]*(?:[-*+]|\d{1,9}[.)])[ \t]+\[([ xX]?)\][ \t]*(.*)$/))
      .filter(Boolean)
      .map(([, mark, text]) => ({ isTicked: mark.toLowerCase() === "x", text: text.trim() }));
    for (const item of REQUIRED_CHECKLIST_ITEMS) {
      const wordings = [item, OLDER_CHECKLIST_WORDINGS.get(item)].filter(Boolean);
      if (!boxes.some((box) => wordings.some((wording) => box.text.startsWith(wording)))) {
        reject("missing-box", `"## Checklist" is missing the box "${item}". Add it back as the template has it.`);
      }
    }
    for (const { text } of boxes.filter((box) => !box.isTicked)) {
      reject(
        "unticked-box",
        `This box is not ticked: "${text}". Tick it with [x]. If it does not apply, tick it and add "(not applicable: reason)" after the text.`,
      );
    }
  }

  // Code lines are blanked, not removed, so that paragraphs keep their borders.
  const prose = lines.map((line) => (line.kind === "prose" ? line.text : "")).join("\n");
  const proseWithoutSpans = withoutCodeSpans(prose);
  if (proseWithoutSpans.includes("<!--")) {
    reject("html-comment", 'An HTML comment ("<!--") is left in the body. Delete it.');
  }
  for (const placeholder of findPlaceholders(prose, proseWithoutSpans)) {
    reject(
      "placeholder",
      `The placeholder "${placeholder}" is left in the body. Replace it with your own text or delete the line. If it is code, put it in backticks or a code block.`,
    );
  }
  if (hasForbiddenTrailer(proseWithoutSpans)) {
    reject(
      "trailer",
      "The body has an attribution line for an AI tool or a vendor noreply address. Remove the line.",
      "ERR_GOV_PR_TRAILER_FORBIDDEN",
    );
  }

  return findings;
}

function stripYamlComment(raw) {
  let quote = null;
  for (let i = 0; i < raw.length; i += 1) {
    const ch = raw[i];
    if (quote) {
      if (ch === quote) quote = null;
      continue;
    }
    if (ch === '"' || ch === "'") {
      quote = ch;
    } else if (ch === "#" && (i === 0 || /\s/.test(raw[i - 1]))) {
      return raw.slice(0, i).trim();
    }
  }
  return raw.trim();
}

function unquoteYamlScalar(raw) {
  const cleaned = stripYamlComment(raw);
  if (
    (cleaned.startsWith('"') && cleaned.endsWith('"')) ||
    (cleaned.startsWith("'") && cleaned.endsWith("'"))
  ) {
    return cleaned.slice(1, -1).trim();
  }
  return cleaned;
}

/** Verifies every GitHub Action uses a 40-hex SHA and container images use @sha256. */
export function validateWorkflowPinning(filePath, content) {
  const findings = [];
  const lines = content.replace(/\r\n/g, "\n").split("\n");
  let blockIndent = null;

  for (let idx = 0; idx < lines.length; idx += 1) {
    const line = lines[idx];
    const lineNo = idx + 1;
    const indent = line.match(/^(\s*)/)[1].length;

    if (blockIndent !== null) {
      if (line.trim().length > 0 && indent <= blockIndent) {
        blockIndent = null;
      } else {
        continue;
      }
    }

    if (/^\s*(?:-\s*)?run:\s*[|>][+-]?\s*(?:#.*)?$/.test(line)) {
      blockIndent = indent;
      continue;
    }

    const usesMatch = line.match(/^\s*(?:-\s*)?uses:\s*(.+)$/);
    if (usesMatch) {
      const target = unquoteYamlScalar(usesMatch[1]);
      if (!target.startsWith("./") && !/@[0-9a-f]{40}$/.test(target)) {
        findings.push({
          code: "ERR_WORKFLOW_UNPINNED_ACTION",
          message: `${filePath}:${lineNo} action "${target}" must be pinned to a 40-hex commit SHA.`,
        });
      }
    }

    const imageMatch = line.match(/^\s*(?:-\s*)?image:\s*(.+)$/);
    if (imageMatch) {
      const target = unquoteYamlScalar(imageMatch[1]);
      if (!/@sha256:[0-9a-f]{64}$/.test(target)) {
        findings.push({
          code: "ERR_WORKFLOW_UNPINNED_ACTION",
          message: `${filePath}:${lineNo} container image "${target}" must be pinned with @sha256:<64-hex>.`,
        });
      }
    }
  }
  return findings;
}

/** Whether a text is a date that exists, written YYYY-MM-DD. */
export function isValidCalendarDate(dateString) {
  const match = dateString.match(/^(\d{4})-(\d{2})-(\d{2})$/);
  if (!match) return false;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const parsed = new Date(Date.UTC(year, month - 1, day));
  return (
    parsed.getUTCFullYear() === year &&
    parsed.getUTCMonth() === month - 1 &&
    parsed.getUTCDate() === day
  );
}

function hasCommitShaOrSourcePath(line) {
  if (/^\s*\[[^\]]+\]:\s+https?:\/\//.test(line)) {
    return false;
  }
  if (/\b(?:OpenRT|OpenRT\.Tests|scripts|\.github)\/[^\s)`]+/.test(line)) {
    return true;
  }
  if (
    /\b[A-Za-z0-9_.-]+\/[A-Za-z0-9_./-]+\.(?:cs|csproj|slnx|mjs|cjs|js|yml|yaml|sql|json)\b/.test(
      line,
    )
  ) {
    return true;
  }
  if (/\b[A-Za-z0-9_-]+\.(?:cs|csproj|mjs|cjs)\b/.test(line)) {
    return true;
  }
  if (/\bcommit\s+[0-9a-f]{7,40}\b/i.test(line)) {
    return true;
  }
  for (const match of line.matchAll(/(?:^|[\s(`#])([0-9a-f]{7,40})(?=$|[\s)`.,;:])/g)) {
    const token = match[1];
    if (/[0-9]/.test(token) && /[a-f]/.test(token)) {
      return true;
    }
  }
  return false;
}

/** The parts of a version as numbers in SemVer 2.0.0 precedence order, or null for any other text. */
export function parseVersion(version) {
  const match = version.match(VERSION_PATTERN);
  if (!match) return null;
  const [, major, minor, patch, stage, number, dev] = match;
  // Number 0 is no release: "alpha.0.dev" only names the builds before alpha.1.
  if (number === "0" && !(stage === "alpha" && dev)) return null;
  // A full release is newer than its betas, and a beta newer than its alphas.
  const rank = stage === undefined ? 2 : stage === "beta" ? 1 : 0;
  return {
    isDevelopment: dev !== undefined,
    order: [major, minor, patch, rank, number ?? 0, dev ? 1 : 0].map(Number),
  };
}

/**
 * Compares two versions by SemVer 2.0.0 precedence: negative when `a` is older than `b`, zero when
 * they are equal, positive when it is newer, and NaN when either is not a form this repository uses.
 */
export function compareVersions(a, b) {
  const first = parseVersion(a);
  const second = parseVersion(b);
  if (!first || !second) return Number.NaN;
  const differs = first.order.findIndex((part, idx) => part !== second.order[idx]);
  return differs === -1 ? 0 : first.order[differs] - second.order[differs];
}

/** Validates Keep a Changelog 1.1.0 + SemVer 2.0.0 structure and release prose. */
export function validateChangelogContent(filePath, content) {
  const findings = [];
  const lines = content.replace(/\r\n/g, "\n").split("\n");
  let seenFirstH2 = false;
  let inReleasedSection = false;
  let latestReleaseVersion = null;
  let releaseAbove = null;
  let inUnreleasedSection = false;
  let hasUnreleasedEntries = false;

  for (let idx = 0; idx < lines.length; idx += 1) {
    const line = lines[idx];
    const lineNo = idx + 1;

    if (line.startsWith("## ")) {
      const trimmed = line.trim();
      if (!seenFirstH2) {
        seenFirstH2 = true;
        if (trimmed === "## [Unreleased]") {
          inUnreleasedSection = true;
          continue;
        }
      }
      const match = trimmed.match(RELEASE_HEADING_PATTERN);
      const version = match?.[1];
      const parsed = version === undefined ? null : parseVersion(version);
      if (trimmed === "## [Unreleased]") {
        findings.push({
          code: "ERR_GOV_CHANGELOG_FORMAT_INVALID",
          message: `${filePath}:${lineNo} "## [Unreleased]" belongs at the top: keep one such heading, above every release.`,
        });
      } else if (!parsed || parsed.isDevelopment || !isValidCalendarDate(match[2])) {
        findings.push({
          code: "ERR_GOV_CHANGELOG_FORMAT_INVALID",
          message: `${filePath}:${lineNo} release heading "${trimmed}" must be "## [VERSION] - YYYY-MM-DD" with a valid calendar date and VERSION as X.Y.Z, X.Y.Z-alpha.N or X.Y.Z-beta.N (N from 1), for example "## [0.1.0-alpha.1] - 2026-12-22".`,
        });
      } else {
        if (releaseAbove !== null && compareVersions(version, releaseAbove) >= 0) {
          findings.push({
            code: "ERR_GOV_CHANGELOG_FORMAT_INVALID",
            message: `${filePath}:${lineNo} release [${version}] is not older than [${releaseAbove}] above it. List each release once, newest first, for example [0.1.0-alpha.2] above [0.1.0-alpha.1].`,
          });
        }
        releaseAbove = version;
        latestReleaseVersion ??= version;
      }
      inUnreleasedSection = false;
      inReleasedSection = true;
      continue;
    }

    if (line.startsWith("### ")) {
      const section = line.slice(4).trim();
      if (!KEEP_A_CHANGELOG_SECTIONS.has(section)) {
        findings.push({
          code: "ERR_GOV_CHANGELOG_FORMAT_INVALID",
          message: `${filePath}:${lineNo} section "### ${section}" is not a standard Keep a Changelog section.`,
        });
      }
      continue;
    }

    if (inUnreleasedSection && /^\s*[-*+]\s+\S/.test(line)) {
      hasUnreleasedEntries = true;
    }

    if (inReleasedSection && hasCommitShaOrSourcePath(line)) {
      findings.push({
        code: "ERR_GOV_CHANGELOG_FORMAT_INVALID",
        message: `${filePath}:${lineNo} released entry must not contain commit SHAs or source file paths.`,
      });
    }
  }

  if (!seenFirstH2) {
    findings.push({
      code: "ERR_GOV_CHANGELOG_FORMAT_INVALID",
      message: `${filePath} must contain at least one release or "## [Unreleased]" heading.`,
    });
  }
  return { findings, latestReleaseVersion, hasUnreleasedEntries };
}

/** What the name of a file in the changelog folder says, or null when it has another form. */
export function parseChangelogFileName(name) {
  const [, id, kind] = name.match(CHANGELOG_FILE_PATTERN) ?? [];
  if (id === undefined) return null;
  return { id, heading: CHANGELOG_HEADINGS.find((heading) => heading.toLowerCase() === kind) };
}

/** The changes a file of the changelog folder names, one per line. A bullet in front of a line is allowed. */
export function changelogFileLines(text) {
  return text
    .replace(/^\uFEFF/, "")
    .split(/\r?\n/)
    .map((line) => line.trimEnd().replace(/^[-*+](?:[ \t]+|$)/, ""))
    .filter((line) => line !== "");
}

/**
 * The files of the changelog folder, by issue number and then by kind, so that a release always lists them alike. Its README
 * and hidden files are not among them. `text` is null for what is no plain file, such as a folder or a symbolic link.
 */
export function readChangelogFiles(root) {
  const folder = path.join(root, CHANGELOG_FOLDER);
  if (!fs.existsSync(folder)) return [];
  return fs
    .readdirSync(folder, { withFileTypes: true })
    .filter((entry) => entry.name !== "README.md" && !entry.name.startsWith("."))
    .map((entry) => ({ name: entry.name, text: entry.isFile() ? fs.readFileSync(path.join(folder, entry.name), "utf8") : null }))
    .sort((a, b) => a.name.localeCompare(b.name, "en", { numeric: true }));
}

/** Returns findings for files of the changelog folder that a release could not list as they are. */
export function validateChangelogFiles(files) {
  return files.flatMap(({ name, text }) => {
    // Escaped, here and for the text of a line, so that a line break cannot start a workflow command in the log.
    const filePath = `${CHANGELOG_FOLDER}/${JSON.stringify(name).slice(1, -1)}`;
    const broken = (message) => finding("ERR_GOV_CHANGELOG_FILE_INVALID", message);
    if (!parseChangelogFileName(name)) {
      const kinds = CHANGELOG_HEADINGS.join(", ").toLowerCase();
      return [
        broken(
          `${filePath} has a name a release cannot read. Name the file after the issue and the kind, such as ${CHANGELOG_FOLDER}/12.fixed.md. The kind is one of ${kinds}.`,
        ),
      ];
    }
    if (text === null) return [broken(`${filePath} is no plain file. A folder or a link cannot hold the lines; write a file.`)];
    const lines = changelogFileLines(text);
    if (lines.length === 0) {
      return [broken(`${filePath} has no text. Write one sentence that says what players notice, or delete the file.`)];
    }
    return lines.flatMap((line) => {
      const start = JSON.stringify(line.trim().slice(0, 40));
      if (/^\s/.test(line)) {
        return [broken(`${filePath}: the line ${start} starts with a space. Each line is one change, so keep its sentence on one line.`)];
      }
      if (line.startsWith("#")) {
        return [broken(`${filePath}: ${start} is a heading. The name of the file says the kind, so write only the sentences.`)];
      }
      if (line.length > MAX_CHANGELOG_LINE_LENGTH) {
        return [
          broken(
            `${filePath}: the line ${start} has ${line.length} characters, and ${MAX_CHANGELOG_LINE_LENGTH} is the most. Say it shorter, or write a second line for a second change.`,
          ),
        ];
      }
      if (hasCommitShaOrSourcePath(line)) {
        return [broken(`${filePath}: the line ${start} names a commit or a source file. Say what players notice instead.`)];
      }
      return [];
    });
  });
}

// The development version a message offers as an example after `release`.
function developmentVersionExample(release) {
  if (release.includes("-")) return `${release}.dev`;
  const [major, minor, patch] = release.split(".").map(Number);
  return `${major}.${minor + 1}.0${FIRST_DEVELOPMENT_SUFFIX}, or ${major}.${minor}.${patch + 1}${FIRST_DEVELOPMENT_SUFFIX} when only fixes are planned`;
}

/**
 * Verifies that OpenRT.csproj <Version> agrees with CHANGELOG.md and the changelog folder: X.Y.Z-alpha.0.dev
 * while there is no release, a newer ".dev" version while something is unreleased, and the latest release
 * otherwise.
 */
export function validateProjectVersionAgreement(csprojText, latestReleaseVersion, hasUnreleasedEntries = false) {
  const match =
    typeof csprojText === "string"
      ? csprojText.match(/<Version>\s*([^<\s]+)\s*<\/Version>/)
      : null;
  if (!match) {
    return [
      {
        code: "ERR_GOV_VERSION_CHANGELOG_MISMATCH",
        message: "OpenRT/OpenRT.csproj is missing a <Version> element.",
      },
    ];
  }
  const projectVersion = match[1].trim();
  const mismatch = (message) => [finding("ERR_GOV_VERSION_CHANGELOG_MISMATCH", message)];
  const parsed = parseVersion(projectVersion);
  if (latestReleaseVersion === null) {
    if (parsed && projectVersion.endsWith(FIRST_DEVELOPMENT_SUFFIX)) return [];
    return mismatch(
      `CHANGELOG.md has no release yet, so set <Version> in OpenRT/OpenRT.csproj to the first planned version with "${FIRST_DEVELOPMENT_SUFFIX}", for example 0.1.0${FIRST_DEVELOPMENT_SUFFIX}; it is "${projectVersion}".`,
    );
  }
  if (hasUnreleasedEntries) {
    if (parsed?.isDevelopment && compareVersions(projectVersion, latestReleaseVersion) > 0) return [];
    return mismatch(
      `CHANGELOG.md or ${CHANGELOG_FOLDER}/ has unreleased entries, so set <Version> in OpenRT/OpenRT.csproj to a ".dev" version newer than ${latestReleaseVersion}, for example ${developmentVersionExample(latestReleaseVersion)}; it is "${projectVersion}".`,
    );
  }
  if (latestReleaseVersion !== projectVersion) {
    return mismatch(
      `Nothing is unreleased in CHANGELOG.md or ${CHANGELOG_FOLDER}/, so set <Version> in OpenRT/OpenRT.csproj to its latest release, <Version>${latestReleaseVersion}</Version>; it is "${projectVersion}".`,
    );
  }
  return [];
}

/**
 * Checks how git stores the tracked files, from the output of `git ls-files --eol -z`. Git converts a file only
 * when it is added, so one that was stored with CRLF before stays that way without a word.
 */
export function validateLineEnds(listing) {
  return listing.split("\0").filter(Boolean).flatMap((entry) => {
    const [, stored, attributes, file] = /^i\/(\S*)\s+w\/\S*\s+attr\/([^\t]*)\t(.*)$/s.exec(entry) ?? [];
    if (file === undefined || attributes.startsWith("-text")) return [];
    if (stored === "crlf" || stored === "mixed") {
      return [
        finding(
          "ERR_GOV_LINE_ENDS_NOT_LF",
          `"${file}" is stored with ${stored === "crlf" ? "CRLF" : "both LF and CRLF"} line ends. Run git add --renormalize -- "${file}" and commit it. If its exact bytes matter, name it in .gitattributes with -text.`,
        ),
      ];
    }
    if (stored === "-text") {
      return [
        finding(
          "ERR_GOV_BINARY_KIND_NOT_NAMED",
          `Git takes "${file}" for a binary file, but .gitattributes does not name its kind. Add a line such as "*${path.extname(file) || path.basename(file)} binary", or save the file as UTF-8 if it is text.`,
        ),
      ];
    }
    return [];
  });
}

function runGit(cwd, args) {
  return execFileSync("git", args, {
    cwd,
    encoding: "utf8",
    stdio: ["ignore", "pipe", "pipe"],
  });
}

function isCommitReachable(cwd, sha) {
  try {
    runGit(cwd, ["cat-file", "-e", `${sha}^{commit}`]);
    return true;
  } catch {
    return false;
  }
}

function auditCommitRange(cwd, baseSha, headSha, options) {
  const findings = [];
  if (!headSha) {
    return findings;
  }
  let rawList;
  if (baseSha && baseSha !== ZERO_SHA && baseSha !== headSha && isCommitReachable(cwd, baseSha)) {
    rawList = runGit(cwd, ["rev-list", "--no-merges", `${baseSha}..${headSha}`]).trim();
  } else {
    rawList = runGit(cwd, ["rev-list", "--no-merges", "--no-walk", headSha]).trim();
  }
  if (!rawList) {
    return findings;
  }
  const shas = rawList.split("\n").filter(Boolean);
  for (const sha of shas) {
    const shortSha = sha.slice(0, 7);
    const subject = runGit(cwd, ["show", "-s", "--format=%s", sha]).trim();
    const fullMessage = runGit(cwd, ["show", "-s", "--format=%B", sha]);
    findings.push(...validateCommitMessage(subject, shortSha, options));
    findings.push(...validateCommitTrailers(fullMessage, shortSha, options));
  }
  return findings;
}

/** Runs the repository governance check suite and returns all findings. */
export function runGovernanceChecks({ cwd = process.cwd(), env = process.env } = {}) {
  const findings = [];
  const eventName = (env.GITHUB_EVENT_NAME || "").trim();
  const refName = (env.GITHUB_REF_NAME || "").trim();
  const prHeadRef = (env.PR_HEAD_REF || "").trim();

  if (prHeadRef) {
    if (!(eventName === "push" && PROTECTED_BRANCHES.has(prHeadRef))) {
      findings.push(...validateBranchName(prHeadRef));
    }
  } else if (!(eventName === "push" && PROTECTED_BRANCHES.has(refName))) {
    try {
      const currentBranch = runGit(cwd, ["rev-parse", "--abbrev-ref", "HEAD"]).trim();
      if (
        currentBranch &&
        currentBranch !== "HEAD" &&
        !PROTECTED_BRANCHES.has(currentBranch) &&
        !RELEASE_BRANCH_PATTERN.test(currentBranch)
      ) {
        findings.push(...validateBranchName(currentBranch));
      }
    } catch {
      // Non-git working directories skip implicit branch discovery.
    }
  }

  if (eventName === "pull_request" || (env.PR_TITLE || "").trim().length > 0) {
    findings.push(...validatePrTitle(env.PR_TITLE || ""));
  }
  if (eventName === "pull_request" || (env.PR_BODY || "").trim().length > 0) {
    const mustClose = !RELEASE_BRANCH_PATTERN.test((env.PR_BASE_REF || "").trim());
    findings.push(...validatePrBody(env.PR_BODY || "", { mustClose }));
  }

  const onMain = eventName === "push" && refName === "main";
  findings.push(
    ...auditCommitRange(cwd, (env.BASE_SHA || "").trim(), (env.HEAD_SHA || "").trim(), { onMain }),
  );

  // A copy of the files without .git has no stored files to check.
  if (fs.existsSync(path.join(cwd, ".git"))) {
    try {
      findings.push(...validateLineEnds(runGit(cwd, ["ls-files", "--eol", "-z"])));
    } catch (error) {
      findings.push(
        finding(
          "ERR_GOV_STORED_FILES_UNREADABLE",
          `git could not list the stored files, so their line ends were not checked. git said: ${String(error.stderr || error.message).trim()}`,
        ),
      );
    }
  }

  for (const folder of ["workflows", "actions"]) {
    const root = path.join(cwd, ".github", folder);
    if (!fs.existsSync(root)) continue;
    for (const entry of fs.readdirSync(root, { recursive: true }).sort()) {
      if (!entry.endsWith(".yml") && !entry.endsWith(".yaml")) continue;
      const relPath = path.posix.join(".github", folder, ...entry.split(path.sep));
      findings.push(...validateWorkflowPinning(relPath, fs.readFileSync(path.join(root, entry), "utf8")));
    }
  }

  const changelogFiles = readChangelogFiles(cwd);
  findings.push(...validateChangelogFiles(changelogFiles));

  const changelogPath = path.join(cwd, "CHANGELOG.md");
  if (fs.existsSync(changelogPath)) {
    const result = validateChangelogContent("CHANGELOG.md", fs.readFileSync(changelogPath, "utf8"));
    findings.push(...result.findings);
    const csprojPath = path.join(cwd, "OpenRT", "OpenRT.csproj");
    // A heading the check cannot read hides a release, so advice on <Version> would name the wrong one.
    if (result.findings.length === 0 && fs.existsSync(csprojPath)) {
      findings.push(
        ...validateProjectVersionAgreement(
          fs.readFileSync(csprojPath, "utf8"),
          result.latestReleaseVersion,
          result.hasUnreleasedEntries || changelogFiles.length > 0,
        ),
      );
    }
  }

  return findings;
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const findings = runGovernanceChecks();
  if (findings.length > 0) {
    for (const finding of findings) {
      console.error(`[ERROR] ${finding.code}: ${finding.message}`);
    }
    process.exit(1);
  }
  console.log("[SUCCESS] Repository governance checks passed.");
}
