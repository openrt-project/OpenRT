import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import {
  changelogFileLines,
  compareVersions,
  MAX_CHANGELOG_LINE_LENGTH,
  readChangelogFiles,
  REQUIRED_CHECKLIST_ITEMS,
  runGovernanceChecks,
  TEMPLATE_PLACEHOLDERS,
  validateBranchName,
  validateChangelogContent,
  validateChangelogFiles,
  validateCommitMessage,
  validateCommitTrailers,
  validateLineEnds,
  validatePrBody,
  validatePrTitle,
  validateProjectVersionAgreement,
  validateWorkflowPinning,
} from "./check-repo-governance.mjs";

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

// A hook or "git rebase --exec" starts its processes with variables that name its repository and override cwd. Cleared here,
// before any test starts git, they cannot lead a helper of these tests, or the checker they call, out of a temporary
// repository.
for (const name of execFileSync("git", ["rev-parse", "--local-env-vars"], { encoding: "utf8" }).split(/\s+/).filter(Boolean)) {
  delete process.env[name];
}

// Set for the run of this file that the last test starts, so that it does not start another one.
const NESTED_RUN = "OPENRT_NESTED_TEST_RUN";

const VALID_PR_BODY = `## What changes

A score upload that times out can be sent again.

## Why

The game retries after a timeout, and the second try was rejected.

Closes #12
Part of #3

## How it was checked

\`\`\`sh
## a comment in a code block, with <placeholder> and <!-- a comment -->
npm run test:governance
\`\`\`

<details><summary>Output</summary>All checks passed.</details>

## Checklist

- [x] Builds, tests pass, and new behavior has a test
- [x] Saved data of earlier versions does not crash the game, and no file of a player is deleted without telling them
- [x] \`changelog.d/\` has a line if players can notice it (not applicable: nothing to notice)
- [x] No private files, paths, keys or copyrighted songs
`;

const codes = (findings) => findings.map((finding) => finding.code);

/** Changes one part of the valid body and requires that exactly one finding names it. */
function assertOneFinding(from, to, expected, code = "ERR_GOV_PR_BODY_INVALID") {
  assert.ok(VALID_PR_BODY.includes(from), `the valid body has no "${from}"`);
  const findings = validatePrBody(VALID_PR_BODY.replace(from, () => to));
  assert.deepEqual(codes(findings), [code], JSON.stringify(findings));
  assert.match(findings[0].message, expected);
}

describe("validateBranchName", () => {
  it("accepts valid short-lived branch names", () => {
    for (const branch of [
      "feat/header-and-ruleset-ux",
      "fix/replay-export-sanitization",
      "chore/repo-governance",
      "spike/vulkan-batching-bench",
    ]) {
      assert.deepEqual(validateBranchName(branch), []);
    }
  });

  it("rejects personal prefixes, invalid casing, main, master, dev, and >56 char names", () => {
    const tooLong = `feat/${"a".repeat(52)}`;
    for (const bad of [
      "main",
      "master",
      "dev",
      "staging",
      "alice/test",
      "dev/foo",
      "feat/Bad_Name",
      tooLong,
      "",
    ]) {
      const findings = validateBranchName(bad);
      assert.equal(findings.length, 1);
      assert.equal(findings[0].code, "ERR_GOV_BRANCH_NAME_INVALID");
    }
  });
});

describe("validatePrTitle", () => {
  it("accepts valid Conventional Commit PR titles up to 50 chars", () => {
    const exact50 = `feat(ui): ${"a".repeat(40)}`;
    assert.equal(exact50.length, 50);
    for (const title of [
      "chore(repo): add governance checks and templates",
      "feat(gameplay/rulesets): add custom window scale",
      "fix: prevent duplicate replay export",
      exact50,
    ]) {
      assert.deepEqual(validatePrTitle(title), []);
    }
  });

  it("accepts the branch and title that release a pre-release version", () => {
    assert.deepEqual(validateBranchName("chore/release-0-1-0-alpha-1"), []);
    assert.deepEqual(validatePrTitle("chore(release): 0.1.0-alpha.1"), []);
    assert.deepEqual(validatePrTitle("chore(release): 0.1.0-beta.10"), []);
    assert.deepEqual(codes(validateBranchName("chore/release-0.1.0-alpha.1")), ["ERR_GOV_BRANCH_NAME_INVALID"]);
    assert.deepEqual(codes(validatePrTitle("chore(release): 0.1.0-alpha.1.")), ["ERR_GOV_PR_TITLE_INVALID"]);
    assert.deepEqual(codes(validatePrTitle("chore(release): 0.1.0-Alpha.1")), ["ERR_GOV_PR_TITLE_INVALID"]);
  });

  it("rejects non-conventional, trailing-period, and >50 char PR titles", () => {
    const over50 = `feat(ui): ${"a".repeat(41)}`;
    assert.equal(over50.length, 51);
    for (const bad of [
      "Update governance",
      "feat(ui): Add scoring popover",
      "feat(ui): add Popover",
      "docs(repo): update README",
      "fix(storage): handle missing file.",
      over50,
      "",
    ]) {
      const findings = validatePrTitle(bad);
      assert.equal(findings.length, 1);
      assert.equal(findings[0].code, "ERR_GOV_PR_TITLE_INVALID");
    }
  });
});

describe("validatePrBody", () => {
  it("accepts a filled template", () => {
    assert.deepEqual(validatePrBody(VALID_PR_BODY), []);
    assert.deepEqual(validatePrBody(VALID_PR_BODY.replace(/\n/g, "\r\n")), []);
  });

  it("rejects an empty body", () => {
    assert.match(validatePrBody("  \n")[0].message, /empty/);
  });

  it("rejects the unfilled template", () => {
    const template = fs.readFileSync(
      path.join(repoRoot, ".github", "PULL_REQUEST_TEMPLATE.md"),
      "utf8",
    );
    const boxes = [...template.matchAll(/^- \[ \] (.+)$/gm)].map(([, label]) => label.trim());
    assert.deepEqual(boxes, REQUIRED_CHECKLIST_ITEMS);
    assert.deepEqual(template.match(/#?<[^<>]+>/g), TEMPLATE_PLACEHOLDERS);

    const messages = validatePrBody(template)
      .map((finding) => finding.message)
      .join("\n");
    for (const expected of [
      ...TEMPLATE_PLACEHOLDERS.map((placeholder) => placeholder.replace(/^#/, "")),
      ...boxes.map((label) => `not ticked: "${label}"`),
    ]) {
      assert.ok(messages.includes(expected), expected);
    }
    assert.match(messages, /"Closes #12"/);
  });

  it("requires each of the four headings", () => {
    for (const heading of ["## What changes", "## How it was checked"]) {
      assertOneFinding(heading, "Notes", new RegExp(`"${heading}" is missing`));
    }
    for (const heading of ["## Why", "## Checklist"]) {
      const findings = validatePrBody(VALID_PR_BODY.replace(`${heading}\n`, "Notes\n"));
      assert.ok(
        findings.some((finding) => finding.message.includes(`"${heading}" is missing`)),
        heading,
      );
    }
  });

  it("requires text under each heading", () => {
    assertOneFinding(
      "A score upload that times out can be sent again.",
      "",
      /under "## What changes"/,
    );
    assertOneFinding(
      "The game retries after a timeout, and the second try was rejected.",
      "",
      /under "## Why"/,
    );
    const unchecked = VALID_PR_BODY.replace(/(## How it was checked)[\s\S]*(## Checklist)/, "$1\n\n$2");
    const findings = validatePrBody(unchecked);
    assert.equal(findings.length, 1);
    assert.match(findings[0].message, /under "## How it was checked"/);
  });

  it("requires an issue line under Why", () => {
    const links = "Closes #12\nPart of #3";
    for (const line of [
      "Fixes #7",
      "Fixes #7.",
      "Part of #3\nCloses #12",
      "Closes #12, part of #3",
      "- Closes #12",
      "Closes #12, closes #13",
      "Closes #12 and fixes #13",
    ]) {
      assert.deepEqual(validatePrBody(VALID_PR_BODY.replace(links, line)), [], line);
    }
    for (const line of [
      "",
      "Related to #12",
      "This closes #12",
      "Closes #12 for good.",
      "Closes #12, #13",
      "None",
      "- None.",
      "Closes #0",
      "```\nCloses #12\n```",
    ]) {
      assertOneFinding(links, line, /"Closes #12"/);
    }
  });

  it("asks for an issue that the pull request closes, except on a release branch", () => {
    const body = VALID_PR_BODY.replace("Closes #12\nPart of #3", "Part of #3");
    const [finding, ...rest] = validatePrBody(body);
    assert.deepEqual(rest, []);
    assert.equal(finding.rule, "closing-issue");
    assert.match(finding.message, /sub-issue/);
    assert.deepEqual(validatePrBody(body, { mustClose: false }), []);

    const env = { GITHUB_EVENT_NAME: "pull_request", PR_TITLE: "fix(ui): keep the focus", PR_BODY: body };
    const rules = (base) =>
      runGovernanceChecks({ env: { ...env, PR_HEAD_REF: "fix/focus", PR_BASE_REF: base } }).map((found) => found.rule);
    assert.deepEqual(rules("main"), ["closing-issue"]);
    assert.deepEqual(rules("release/0.1"), []);
  });

  it("does not count a listed issue line as the reason", () => {
    assertOneFinding(
      "The game retries after a timeout, and the second try was rejected.\n\nCloses #12",
      "- Closes #12",
      /under "## Why"/,
    );
  });

  it("reads one line of code as text, not as the start of a block", () => {
    const inline = "```npm test```";
    const checked = VALID_PR_BODY.replace(/(## How it was checked)[\s\S]*(## Checklist)/, `$1\n\n${inline}\n\n$2`);
    assert.deepEqual(validatePrBody(checked), []);

    const hidden = VALID_PR_BODY.replace("- [x] Saved data", `${inline}\n- [ ] Saved data`);
    assert.match(validatePrBody(hidden)[0].message, /not ticked: "Saved data/);
  });

  it("closes a code block only with a bare marker", () => {
    const body = VALID_PR_BODY.replace("npm run test:governance\n", "``` sh\n## Checklist\n");
    assert.deepEqual(validatePrBody(body), []);
  });

  it("requires every checklist box to be ticked", () => {
    for (const box of ["- [ ]", "- []", "* [ ]"]) {
      assertOneFinding("- [x] No private", `${box} No private`, /not ticked: "No private/);
    }
    assertOneFinding("- [x] `changelog.d/`", "- [ ] `changelog.d/`", /not ticked/);
    assertOneFinding("## Checklist\n", "## Checklist\n\n1. [ ] One more\n", /not ticked: "One more/);
  });

  it("requires every box of the template", () => {
    assertOneFinding(
      "- [x] No private files, paths, keys or copyrighted songs\n",
      "",
      /missing the box "No private/,
    );
    const replaced = VALID_PR_BODY.replace(/^- \[x\] .*$/gm, "- [x] ok");
    assert.deepEqual(
      validatePrBody(replaced).map((finding) => finding.rule),
      REQUIRED_CHECKLIST_ITEMS.map(() => "missing-box"),
    );
  });

  it("still accepts the changelog box of the older template, ticked", () => {
    const older = VALID_PR_BODY.replace("`changelog.d/` has", "`CHANGELOG.md` has");
    assert.deepEqual(validatePrBody(older), []);
    assert.match(validatePrBody(older.replace("- [x] `CHANGELOG.md`", "- [ ] `CHANGELOG.md`"))[0].message, /not ticked/);
  });

  it("rejects an issue line without a number", () => {
    for (const line of ["Part of #", "- Closes #."]) {
      assertOneFinding("Part of #3", line, /has no issue number/);
    }
  });

  it("rejects a leftover HTML comment", () => {
    assertOneFinding("Closes #12", "Closes #12\n<!-- issue -->", /HTML comment/);
  });

  it("rejects a leftover placeholder", () => {
    assertOneFinding("Part of #3", "Part of #<plan>", /"<plan>"/);
  });

  it("rejects a placeholder wrapped over two lines", () => {
    assertOneFinding("sent again.", "sent again.\n<Say more\nhere.>", /"<Say more here\.>"/);
    for (const placeholder of TEMPLATE_PLACEHOLDERS.filter((text) => text.includes(" "))) {
      assertOneFinding("sent again.", `sent again. ${placeholder.replace(" ", "\n")}`, /placeholder/);
    }
  });

  it("rejects a template placeholder put in backticks", () => {
    for (const placeholder of TEMPLATE_PLACEHOLDERS) {
      for (const fence of ["`", "``", "```"]) {
        assertOneFinding("sent again.", `sent again. ${fence}${placeholder}${fence}`, /placeholder/);
      }
    }
    assertOneFinding("Part of #3", "Part of #3 `Part of #<plan>`", /"<plan>"/);
    assertOneFinding("sent again.", "sent again. `#<issue>`", /"<issue>"/);
    assertOneFinding("Part of #3", "Part of #3\nPart of #`<plan>`", /"<plan>"/);
    for (const placeholder of TEMPLATE_PLACEHOLDERS.filter((text) => text.includes(" "))) {
      assertOneFinding("sent again.", `sent again. \`${placeholder.replace(" ", "\n")}\``, /placeholder/);
    }
  });

  it("accepts a link and code in angle brackets", () => {
    for (const text of [
      "`Option<ScoreId>`, see <https://example.com/note>.",
      "`git revert <sha>` and `<br>` and `<!-- -->`.",
      "a < b\nand c > d",
      "<img\nsrc=\"https://example.com/a.png\">",
      "a `stray tick.\n\nThen `<sha> here` closed.",
    ]) {
      const body = VALID_PR_BODY.replace("sent again.", () => `sent again: ${text}`);
      assert.deepEqual(validatePrBody(body), [], text);
    }
  });

  it("rejects attribution lines", () => {
    for (const trailer of [
      "Co-Authored-By: Claude <noreply@anthropic.com>",
      "Sent from <noreply@anthropic.com>",
      "Generated with AI tools",
      "Generated with [Claude Code](https://example.com)",
      "Generated by Claude",
      "Created by Copilot",
    ]) {
      const findings = validatePrBody(`${VALID_PR_BODY}\n${trailer}\n`);
      assert.deepEqual(codes(findings), ["ERR_GOV_PR_TRAILER_FORBIDDEN"], trailer);
    }
  });

  it("accepts people and addresses that are not an AI tool", () => {
    for (const line of [
      "Mail is sent from noreply@example.com.",
      "The idea was authored by Claude Martin.",
      "Co-Authored-By: Claude Martin <claude@example.com>",
    ]) {
      assert.deepEqual(validatePrBody(`${VALID_PR_BODY}\n${line}\n`), [], line);
    }
  });

  it("accepts the repository template once it is filled in", () => {
    const template = fs.readFileSync(path.join(repoRoot, ".github", "PULL_REQUEST_TEMPLATE.md"), "utf8");
    const filled = template
      .replace(/^Part of #<[^>\n]+>\n/m, "")
      .replace(/#<[^>\n]+>/g, "#12")
      .replace(/<[^>\n]+>/g, "Filled in.")
      .replaceAll("- [ ]", "- [x]");
    assert.deepEqual(validatePrBody(filled), []);
  });

  it("reads past headings that are quoted in a code block", () => {
    for (const block of [
      "```md\n## [Unreleased]\n## Why\n```",
      "~~~md\n## Why\n~~~",
      "````md\n```\n## Why\n```\n````",
    ]) {
      for (const heading of ["## What changes", "## Why"]) {
        const body = VALID_PR_BODY.replace(`${heading}\n`, () => `${heading}\n\n${block}\n`);
        assert.deepEqual(validatePrBody(body), [], `${heading} ${block}`);
      }
    }
  });

  it("does not let an unclosed code block hide what is left to fill in", () => {
    const findings = validatePrBody(VALID_PR_BODY.replace("sent again.", "sent again.\n~~~"));
    assert.deepEqual(
      findings.map((finding) => finding.rule),
      ["missing-heading", "missing-heading", "missing-heading"],
    );
  });

  it("does not count checklist boxes inside a code block", () => {
    const [first] = REQUIRED_CHECKLIST_ITEMS;
    assertOneFinding(`- [x] ${first}`, `\`\`\`md\n- [x] ${first}\n\`\`\``, /missing the box "Builds/);
    assert.deepEqual(validatePrBody(`${VALID_PR_BODY}\`\`\`md\n- [ ] An example\n\`\`\`\n`), []);
  });

  it("ends a placeholder at a blank line, and lets a code span wrap", () => {
    for (const text of ["Faster when a<n holds.\n\nSo a -> n.", "A `List<Note>\nfield` holds them."]) {
      assert.deepEqual(validatePrBody(VALID_PR_BODY.replace("sent again.", () => text)), [], text);
    }
  });

  it("does not count an issue line without a number as the reason", () => {
    const body = VALID_PR_BODY.replace(
      "The game retries after a timeout, and the second try was rejected.\n\nCloses #12\nPart of #3",
      "Closes #12\nPart of #",
    );
    assert.deepEqual(
      validatePrBody(body).map((finding) => finding.rule),
      ["blank-issue-number", "no-reason"],
    );
  });

  it("reads a long run of blank lines in the checklist quickly", () => {
    const started = performance.now();
    assert.deepEqual(validatePrBody(`${VALID_PR_BODY}${"\n".repeat(100_000)}`), []);
    assert.ok(performance.now() - started < 2_000);
  });
});

describe("commit message and trailers", () => {
  it("validates Conventional Commit subjects with 50-char boundary", () => {
    const exact50 = `feat(gameplay): ${"a".repeat(34)}`;
    const over50 = `feat(gameplay): ${"a".repeat(35)}`;
    assert.equal(exact50.length, 50);
    assert.equal(over50.length, 51);
    assert.deepEqual(validateCommitMessage("docs(repo): add canonical guide", "abc1234"), []);
    assert.deepEqual(validateCommitMessage(exact50, "abc1234"), []);

    for (const badSubject of [
      "WIP: stuff.",
      over50,
      "feat(ui): Add popover",
      "feat(ui): add Popover",
      "docs(repo): update README",
      "fix(storage): handle missing file.",
    ]) {
      const bad = validateCommitMessage(badSubject, "abc1234");
      assert.equal(bad.length, 1);
      assert.equal(bad[0].code, "ERR_GOV_COMMIT_MESSAGE_INVALID");
    }
  });

  it("enforces 50-char Conventional Commits via commitlint CLI", () => {
    const commitlintCli = path.join(repoRoot, "node_modules", "@commitlint", "cli", "cli.js");
    const runCommitlint = (message) =>
      spawnSync(process.execPath, [commitlintCli, "--cwd", ".", "--config", "commitlint.config.mjs"], {
        cwd: repoRoot,
        input: `${message}\n`,
        encoding: "utf8",
      });

    const exact50 = `feat(gameplay): ${"a".repeat(34)}`;
    for (const valid of [
      "feat(ui): add scoring system popover",
      "fix(storage/replay): sanitize export path",
      exact50,
    ]) {
      const res = runCommitlint(valid);
      assert.equal(
        res.status,
        0,
        `expected commitlint pass for "${valid}": ${res.stdout}${res.stderr}`,
      );
    }

    const over50 = `feat(gameplay): ${"a".repeat(35)}`;
    for (const invalid of [
      over50,
      "feat(ui): add popover.",
      "feat(ui): Add popover",
      "feat(UI): add popover",
      "build(repo): update deps",
    ]) {
      const res = runCommitlint(invalid);
      assert.notEqual(res.status, 0, `expected commitlint fail for "${invalid}"`);
    }
  });

  it("leaves the squash merge number out of the count on main only", () => {
    const squashed = `feat(gameplay): ${"a".repeat(34)} (#123)`;
    assert.deepEqual(validateCommitMessage(squashed, "abc1234", { onMain: true }), []);
    assert.equal(validateCommitMessage(squashed, "abc1234").length, 1);
    const long = `feat(gameplay): ${"a".repeat(35)} (#123)`;
    const findings = validateCommitMessage(long, "abc1234", { onMain: true });
    assert.equal(findings.length, 1);
    assert.doesNotMatch(findings[0].message, /rebase|force/);
  });

  it("runs commitlint on pull requests only, not on squash commits on main", () => {
    const workflow = fs.readFileSync(new URL("../.github/workflows/rules.yml", import.meta.url), "utf8");
    const step = workflow.split("- name: ").find((part) => part.startsWith("lint commit messages"));
    assert.match(step, /^\s+if: github\.event_name == 'pull_request'$/m);
  });

  it("starts a release after ci.yml only, though other checks share its name", () => {
    const read = (file) => fs.readFileSync(new URL(`../.github/workflows/${file}`, import.meta.url), "utf8");
    const checks = ["ci.yml", "mac.yml", "rules.yml"].map(read);
    const release = read("release.yml");
    const nameOf = (workflow) => workflow.match(/^name: (.+)$/m)[1];

    assert.deepEqual([...new Set(checks.map(nameOf))], ["Checks"]);
    assert.match(release, /workflows: \[ "Checks",/);
    assert.match(release, /startsWith\(github\.event\.workflow_run\.path, '\.github\/workflows\/ci\.yml'\)/);
    assert.doesNotMatch(release, /workflows\/(mac|rules)\.yml/);
    // One group for two workflows of one name would let a run of one cancel a run of the other.
    const groupOf = (workflow) => workflow.match(/^ {2}group: (\S+?)-\$\{\{/m)[1];
    assert.equal(new Set(checks.map(groupOf)).size, checks.length);
  });

  it("starts no Mac unless the repository variable MAC_RUNNERS says so", () => {
    const folder = new URL("../.github/workflows/", import.meta.url);
    const found = [];
    for (const file of fs.readdirSync(folder).sort()) {
      const text = fs.readFileSync(new URL(file, folder), "utf8").replace(/\r\n/g, "\n").replace(/^ *#.*\n/gm, "");
      const jobs = (text.split(/^jobs:\n/m)[1] ?? "").split(/^(?= {2}[\w-]+:$)/m);
      // A job that calls a workflow takes no machine of its own. publish-ffmpeg.test.mjs looks at the one that hands a Mac on.
      for (const job of jobs.filter((job) => /\bmacos-|vars\.APPLE_MAC\b/.test(job) && !/^ {4}uses: /m.test(job))) {
        const name = `${file} ${job.match(/^ {2}([\w-]+):/)[1]}`;
        found.push(name);
        const condition = job.match(/^ {4}if: (.*)$/m)?.[1] ?? "";
        assert.match(condition, /^vars\.MAC_RUNNERS == 'true'( && |$)/, name);
        // An "or" outside parentheses would let the job run without the variable.
        let outside = condition;
        while (/\([^()]*\)/.test(outside)) outside = outside.replace(/\([^()]*\)/g, "");
        assert.doesNotMatch(outside, /\|\|/, name);
      }
    }
    assert.deepEqual(found, ["downloads.yml mac", "downloads.yml open-mac-intel", "downloads.yml open-mac-apple", "mac.yml test"]);
  });

  it("rejects attribution trailers of AI tools", () => {
    for (const trailer of [
      "Co-Authored-By: Claude <noreply@anthropic.com>",
      "Co-Authored-By: Claude Sonnet 5 <assistant@example.com>",
      "Co-Authored-By: Claude Code <assistant@example.com>",
      "Co-Authored-By: claude[bot] <1+claude[bot]@users.noreply.github.com>",
      "Co-Authored-By: Claude",
      "Co-Authored-By: Copilot <1+Copilot@users.noreply.github.com>",
      "Co-Authored-By: Cursor Agent <agent@example.com>",
      "Co-Authored-By: cursor[bot] <tool@example.com>",
      "Co-Authored-By: Cursor <agent@example.com>",
      "Co-Authored-By: google-labs-jules[bot] <tool@example.com>",
      "Co-Authored-By: devin-ai-integration[bot] <tool@example.com>",
      "Co-Authored-By: gemini-code-assist[bot] <tool@example.com>",
      "Co-Authored-By: aider (model) <tool@example.com>",
      "Co-Authored-By: ChatGPT <tool@example.com>",
      "Co-Authored-By: Codex <tool@example.com>",
      "Co-Authored-By: Someone <noreply@example.com>",
      "Signed-off-by: Copilot <tool@example.com>",
      "Sent by <noreply@openai.com>",
      "Generated by AI assistant",
    ]) {
      assert.deepEqual(
        codes(validateCommitTrailers(`feat(ui): add popover\n\n${trailer}`)),
        ["ERR_GOV_COMMIT_TRAILER_FORBIDDEN"],
        trailer,
      );
    }
  });

  it("accepts people and tools that are not AI", () => {
    for (const trailer of [
      "Co-Authored-By: Claude Martin <claude@example.com>",
      "Co-Authored-By: Claude <claude@example.com>",
      "Co-Authored-By: Sam Example <sam@google.com>",
      "Co-Authored-By: Sam Example <sam@anthropic.com>",
      "Co-Authored-By: Sam Example <1+sam@users.noreply.github.com>",
      "Co-Authored-By: Alex Abbott <abbott@example.com>",
      "Co-Authored-By: Geminiano Example <geminiano@example.com>",
      "Co-Authored-By: Raider Example <raider@example.com>",
      "Co-Authored-By: Cursory Example <cursory@example.com>",
      "Co-Authored-By: Devin Example <devin@example.com>",
      "Co-Authored-By: dependabot[bot] <1+dependabot[bot]@users.noreply.github.com>",
      "The server sends mail from noreply@example.com.",
    ]) {
      assert.deepEqual(validateCommitTrailers(`feat(ui): add popover\n\n${trailer}`), [], trailer);
    }
  });

  it("asks for no rewrite of main", () => {
    const message = "feat(ui): add popover\n\nCo-Authored-By: Copilot <tool@example.com>";
    assert.match(validateCommitTrailers(message)[0].message, /Remove the line/);
    const [onMain] = validateCommitTrailers(message, "abc1234", { onMain: true });
    assert.match(onMain.message, /already on main/);
    assert.doesNotMatch(onMain.message, /Remove the line/);
  });

  // The limit is generous for a slow machine: a pattern that takes quadratic time needs minutes.
  for (const [name, text] of [
    ["empty lines", "\n".repeat(200_000)],
    ["blanks after a tool's name", `generated by claude${" ".repeat(200_000)}x`],
  ]) {
    it(`reads many ${name} in little time`, () => {
      const started = performance.now();
      assert.deepEqual(validateCommitTrailers(`feat(ui): add popover\n\n${text}`), []);
      assert.ok(performance.now() - started < 10_000);
    });
  }
});

describe("validateWorkflowPinning", () => {
  it("accepts SHA-pinned actions, local actions, digest-pinned images, and ignores run blocks", () => {
    const yaml = `
jobs:
  check:
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
      - uses: ./.github/actions/local-check
      - run: |
          echo "uses: actions/checkout@v4"
          echo "image: mcr.microsoft.com/dotnet/sdk:10.0"
`;
    assert.deepEqual(validateWorkflowPinning(".github/workflows/test.yml", yaml), []);
  });

  it("rejects unpinned actions and unpinned container images", () => {
    const badAction = "- uses: actions/checkout@v4\n";
    assert.equal(
      validateWorkflowPinning(".github/workflows/ci.yml", badAction)[0].code,
      "ERR_WORKFLOW_UNPINNED_ACTION",
    );
    const badImage = "        image: mcr.microsoft.com/dotnet/sdk:10.0\n";
    assert.equal(
      validateWorkflowPinning(".github/workflows/ci.yml", badImage)[0].code,
      "ERR_WORKFLOW_UNPINNED_ACTION",
    );
  });

  it("reads the actions of the repository beside its workflows", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-actions-"));
    try {
      const folder = path.join(tmpDir, ".github", "actions", "x");
      fs.mkdirSync(folder, { recursive: true });
      fs.writeFileSync(path.join(folder, "action.yml"), "runs:\n  using: composite\n  steps:\n    - uses: actions/checkout@v4\n");

      const findings = runGovernanceChecks({ cwd: tmpDir, env: { PR_HEAD_REF: "feat/sample-change" } });

      assert.deepEqual(findings.map((finding) => finding.code), ["ERR_WORKFLOW_UNPINNED_ACTION"]);
      assert.match(findings[0].message, /^\.github\/actions\/x\/action\.yml:4 /);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});

// Text that is no version here, whether it stands in a heading or in <Version>.
const NOT_VERSIONS = [
  "0.1.0-rc.1",
  "0.1.0-dev",
  "0.1.0.dev",
  "0.1.0-alpha",
  "0.1.0-beta",
  "0.1.0-alpha-dev",
  "0.1.0-alpha.1-dev",
  "0.1.0-alpha.",
  "0.1.0-alpha.01",
  "0.1.0-alpha.0",
  "0.1.0-beta.0",
  "0.1.0-beta.0.dev",
  "0.1.0-Alpha.1",
  "0.1.0-alpha.1.1",
  "0.1-alpha.1",
  "01.0.0",
  "v0.1.0",
  "0.1.0+build",
];

describe("compareVersions", () => {
  it("orders releases and development builds by SemVer precedence", () => {
    const oldestFirst = [
      "0.1.0-alpha.0.dev",
      "0.1.0-alpha.1",
      "0.1.0-alpha.1.dev",
      "0.1.0-alpha.2",
      "0.1.0-alpha.2.dev",
      "0.1.0-alpha.10",
      "0.1.0-beta.1",
      "0.1.0-beta.1.dev",
      "0.1.0-beta.2",
      "0.1.0",
      "0.1.1-alpha.0.dev",
      "0.1.1",
      "0.2.0-alpha.0.dev",
      "0.2.0",
      "0.10.0",
      "1.0.0",
    ];
    for (const [i, a] of oldestFirst.entries()) {
      for (const [j, b] of oldestFirst.entries()) {
        assert.equal(Math.sign(compareVersions(a, b)), Math.sign(i - j), `${a} against ${b}`);
      }
    }
  });

  it("does not compare any other form", () => {
    for (const version of [...NOT_VERSIONS, ""]) {
      assert.ok(Number.isNaN(compareVersions(version, "0.1.0")), version);
      assert.ok(Number.isNaN(compareVersions("0.1.0", version)), version);
    }
  });
});

describe("validateChangelogContent and validateProjectVersionAgreement", () => {
  const project = (version) =>
    `<Project><PropertyGroup><Version>${version}</Version></PropertyGroup></Project>`;
  const dated = (version) => `## [${version}] - 2026-12-21\n\n### Added\n\n- Profile overlay.\n`;
  const changelog = (...sections) => `# Changelog\n\n${sections.join("\n")}`;
  const unreleased = "## [Unreleased]\n\n### Added\n\n- Icon rail.\n";
  const released = dated("0.1.0-alpha.1");
  const check = (text) => validateChangelogContent("CHANGELOG.md", text);
  const agreementFindings = (version, text) => {
    const result = check(text);
    assert.deepEqual(result.findings, []);
    return validateProjectVersionAgreement(
      project(version),
      result.latestReleaseVersion,
      result.hasUnreleasedEntries,
    );
  };
  const agreement = (version, text) => codes(agreementFindings(version, text));
  const mismatch = ["ERR_GOV_VERSION_CHANGELOG_MISMATCH"];

  it("accepts releases, alphas and betas as headings", () => {
    for (const version of ["0.1.0-alpha.1", "0.1.0-alpha.10", "0.1.0-beta.1", "0.1.0", "0.1.1"]) {
      const result = check(changelog(dated(version)));
      assert.deepEqual(result.findings, [], version);
      assert.equal(result.latestReleaseVersion, version);
    }
  });

  it("rejects a heading for a development build or any other form", () => {
    for (const version of [...NOT_VERSIONS, "0.1.0-alpha.0.dev", "0.1.0-alpha.1.dev"]) {
      const result = check(changelog(dated(version)));
      assert.deepEqual(codes(result.findings), ["ERR_GOV_CHANGELOG_FORMAT_INVALID"], version);
      assert.match(result.findings[0].message, /## \[0\.1\.0-alpha\.1\]/);
      assert.equal(result.latestReleaseVersion, null, version);
    }
  });

  it("rejects releases that are not listed newest first, each once", () => {
    const ordered = ["0.1.1", "0.1.0", "0.1.0-beta.1", "0.1.0-alpha.10", "0.1.0-alpha.2", "0.1.0-alpha.1"];
    assert.deepEqual(check(changelog(unreleased, ...ordered.map(dated))).findings, []);
    for (const [above, below] of [
      ["0.1.0-alpha.1", "0.1.0-alpha.2"],
      ["0.1.0-alpha.2", "0.1.0-alpha.10"],
      ["0.1.0-beta.1", "0.1.0"],
      ["0.1.0-alpha.1", "0.1.0-alpha.1"],
    ]) {
      const { findings } = check(changelog(dated(above), dated(below)));
      assert.deepEqual(codes(findings), ["ERR_GOV_CHANGELOG_FORMAT_INVALID"], `${above} above ${below}`);
      assert.match(findings[0].message, /newest first/);
    }
  });

  it('says that a second or misplaced "## [Unreleased]" belongs at the top', () => {
    for (const text of [changelog(unreleased, unreleased, released), changelog(released, unreleased)]) {
      const { findings } = check(text);
      assert.deepEqual(codes(findings), ["ERR_GOV_CHANGELOG_FORMAT_INVALID"], text);
      assert.match(findings[0].message, /belongs at the top/);
      assert.doesNotMatch(findings[0].message, /VERSION/);
    }
  });

  it("rejects bad dates, non-standard sections, SHAs and source paths", () => {
    for (const text of [
      "## [0.1.0-alpha.1] - 2026-02-30\n\n### Added\n\n- Item.\n",
      "## [0.1.0-alpha.1] - 2026-12-21\n\n### Internal\n\n- Item.\n",
      "## [0.1.0-alpha.1] - 2026-12-21\n\n### Fixed\n\n- Resolved bug in b837f2a.\n",
      "## [0.1.0-alpha.1] - 2026-12-21\n\n### Fixed\n\n- Updated OpenRT/Game.cs.\n",
    ]) {
      assert.deepEqual(codes(check(changelog(text)).findings), ["ERR_GOV_CHANGELOG_FORMAT_INVALID"], text);
    }
  });

  it("needs X.Y.Z-alpha.0.dev while there is no release", () => {
    for (const text of [changelog(unreleased), changelog("## [Unreleased]\n")]) {
      for (const version of ["0.1.0-alpha.0.dev", "0.2.0-alpha.0.dev"]) {
        assert.deepEqual(agreement(version, text), [], version);
      }
      for (const version of [...NOT_VERSIONS, "0.1.0", "0.1.0-alpha.1", "0.1.0-alpha.1.dev", "01.0.0-alpha.0.dev"]) {
        assert.deepEqual(agreement(version, text), mismatch, version);
      }
      assert.match(agreementFindings("0.1.0", text)[0].message, /for example 0\.1\.0-alpha\.0\.dev/);
    }
  });

  it("needs a newer development version while the changelog has unreleased entries", () => {
    const afterAlpha = changelog(unreleased, released);
    for (const version of ["0.1.0-alpha.1.dev", "0.1.0-alpha.2.dev", "0.1.0-beta.1.dev", "0.2.0-alpha.0.dev"]) {
      assert.deepEqual(agreement(version, afterAlpha), [], version);
    }
    for (const version of [...NOT_VERSIONS, "0.1.0-alpha.1", "0.1.0-alpha.2", "0.1.0", "0.1.0-alpha.0.dev"]) {
      assert.deepEqual(agreement(version, afterAlpha), mismatch, version);
    }
    assert.match(agreementFindings("0.1.0-alpha.1", afterAlpha)[0].message, /for example 0\.1\.0-alpha\.1\.dev;/);

    const afterRelease = changelog(unreleased, dated("0.1.0"));
    for (const version of ["0.1.1-alpha.0.dev", "0.2.0-alpha.0.dev"]) {
      assert.deepEqual(agreement(version, afterRelease), [], version);
    }
    for (const version of ["0.1.0.dev", "0.1.0-alpha.1.dev", "0.1.0-beta.1.dev", "0.2.0"]) {
      assert.deepEqual(agreement(version, afterRelease), mismatch, version);
    }
    const [{ message }] = agreementFindings("0.1.0", afterRelease);
    assert.match(message, /0\.2\.0-alpha\.0\.dev, or 0\.1\.1-alpha\.0\.dev/);

    const afterBeta = changelog(unreleased, dated("0.1.0-beta.1"), released);
    assert.deepEqual(agreement("0.1.0-beta.1.dev", afterBeta), []);
    assert.deepEqual(agreement("0.1.0-alpha.2.dev", afterBeta), mismatch);
  });

  it("needs the released version while nothing is unreleased", () => {
    for (const text of [changelog(released), changelog("## [Unreleased]\n", released)]) {
      assert.deepEqual(agreement("0.1.0-alpha.1", text), []);
      for (const version of ["0.1.0-alpha.1.dev", "0.1.0-alpha.2", "0.1.0"]) {
        assert.deepEqual(agreement(version, text), mismatch, version);
      }
      assert.match(agreementFindings("0.1.0", text)[0].message, /<Version>0\.1\.0-alpha\.1<\/Version>/);
    }
  });

  it("applies the unreleased rule when the whole repository is checked", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-version-"));
    try {
      fs.mkdirSync(path.join(tmpDir, "OpenRT"));
      const codesFor = (version, unreleased) => {
        fs.writeFileSync(path.join(tmpDir, "CHANGELOG.md"), `# Changelog\n\n## [Unreleased]\n\n${unreleased}\n\n${released}`);
        fs.writeFileSync(path.join(tmpDir, "OpenRT", "OpenRT.csproj"), project(version));
        return runGovernanceChecks({ cwd: tmpDir, env: { PR_HEAD_REF: "feat/icon-rail" } }).map((finding) => finding.code);
      };
      for (const bullet of ["- Icon.", "* Icon.", "+ Icon.", "-  Icon.", " - Icon."]) {
        assert.deepEqual(codesFor("0.1.0-alpha.1.dev", bullet), [], bullet);
        assert.deepEqual(codesFor("0.1.0-alpha.1", bullet), mismatch, bullet);
      }
      assert.deepEqual(codesFor("0.1.0-alpha.1", "### Added"), []);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("gives no advice on <Version> while a changelog heading is wrong", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-heading-"));
    try {
      fs.mkdirSync(path.join(tmpDir, "OpenRT"));
      const mistyped = dated("0.1.0-alpha2");
      for (const [version, text] of [
        ["0.1.0-alpha.1", changelog(dated("0.1.0-alpha1"))],
        ["0.1.0-alpha.2", changelog(mistyped, released)],
      ]) {
        fs.writeFileSync(path.join(tmpDir, "CHANGELOG.md"), text);
        fs.writeFileSync(path.join(tmpDir, "OpenRT", "OpenRT.csproj"), project(version));
        const findings = runGovernanceChecks({ cwd: tmpDir, env: { PR_HEAD_REF: "chore/release-0-1-0-alpha-2" } });
        assert.deepEqual(codes(findings), ["ERR_GOV_CHANGELOG_FORMAT_INVALID"], text);
      }
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});

describe("the files of changelog.d", () => {
  const check = (name, text = "One thing is better.\n") => validateChangelogFiles([{ name, text }]);
  const oneFinding = (findings, expected) => {
    assert.deepEqual(codes(findings), ["ERR_GOV_CHANGELOG_FILE_INVALID"], JSON.stringify(findings));
    assert.match(findings[0].message, expected);
  };

  it("are named after an issue or a plain name, and a kind", () => {
    for (const name of ["1.added.md", "12.changed.md", "12.deprecated.md", "12.removed.md", "12.fixed.md", "12.security.md"]) {
      assert.deepEqual(check(name), [], name);
    }
    for (const name of [
      "12.fix.md", "12.Fixed.md", "12.fixed", "12.fixed.txt", "fixed.md", "012.fixed.md", "#12.fixed.md", "issue-12.fixed.md",
      "crash.fixed.md", "+crash.fixed.md", "12.fixed.1.md", "12.fixed.md\n",
    ]) oneFinding(check(name), /such as changelog\.d\/12\.fixed\.md.*added, changed, deprecated, removed, fixed, security/);
    oneFinding(check("12.fixed.md", null), /is no plain file/);
  });

  it("cannot put a line break of a name or a line into the message", () => {
    for (const findings of [check("12\n::error::.md"), check("12.fixed.md", "One\r::error::two, see scripts/a.mjs\n")]) {
      oneFinding(findings, /::error::/);
      assert.doesNotMatch(findings[0].message, /[\r\n]/);
    }
  });

  it("need text", () => {
    for (const text of ["", "\n\n", "  \n", "- \n", "\uFEFF"]) oneFinding(check("12.fixed.md", text), /has no text/);
  });

  it("have one change on each line", () => {
    assert.deepEqual(check("12.fixed.md", "\uFEFFOne.\r\n- Two.\r\n\r\n* Three.\r\n"), []);
    assert.deepEqual(changelogFileLines("\uFEFFOne.\r\n- Two.  \r\n\r\n* Three."), ["One.", "Two.", "Three."]);
    oneFinding(check("12.fixed.md", "A sentence that\n  goes on.\n"), /starts with a space/);
    oneFinding(check("12.fixed.md", "### Fixed\nOne.\n"), /is a heading/);
    oneFinding(check("12.fixed.md", "Fixed in scripts/release-notes.mjs.\n"), /names a commit or a source file/);
  });

  it("have lines that are not too long", () => {
    assert.deepEqual(check("12.fixed.md", "a".repeat(MAX_CHANGELOG_LINE_LENGTH)), []);
    oneFinding(check("12.fixed.md", "a".repeat(MAX_CHANGELOG_LINE_LENGTH + 1)), /has 301 characters, and 300 is the most/);
  });

  const inFolder = (files, run) => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-lines-"));
    try {
      for (const [name, text] of Object.entries(files)) {
        fs.mkdirSync(path.dirname(path.join(root, name)), { recursive: true });
        fs.writeFileSync(path.join(root, name), text);
      }
      return run(root);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  };

  it("are read by issue number and then by kind, without the README and hidden files", () => {
    const names = ["100.fixed.md", "9.fixed.md", "12.added.md", "9.added.md", "README.md", ".gitkeep"];
    inFolder(Object.fromEntries(names.map((name) => [`changelog.d/${name}`, "One.\n"])), (root) => {
      assert.deepEqual(readChangelogFiles(root).map(({ name }) => name), ["9.added.md", "9.fixed.md", "12.added.md", "100.fixed.md"]);
    });
    inFolder({ "changelog.d/1.fixed.md/inner": "Two.\n" }, (root) => assert.deepEqual(readChangelogFiles(root), [{ name: "1.fixed.md", text: null }]));
    inFolder({}, (root) => assert.deepEqual(readChangelogFiles(root), []));
  });

  const needsPrivilege = process.platform === "win32" && "Windows makes links to files only with a privilege";
  it("are never read through a link", { skip: needsPrivilege }, () => {
    inFolder({ "elsewhere.md": "One.\n", "changelog.d/README.md": "About this folder.\n" }, (root) => {
      fs.symlinkSync(path.join(root, "elsewhere.md"), path.join(root, "changelog.d/2.fixed.md"), "file");
      fs.symlinkSync(path.join(root, "nowhere"), path.join(root, "changelog.d/3.fixed.md"), "file");
      assert.deepEqual(readChangelogFiles(root).map(({ text }) => text), [null, null]);
    });
  });

  it("count as unreleased, and a broken one is reported by the check of the repository", () => {
    const released = "# Changelog\n\n## [0.1.0-alpha.1] - 2026-12-21\n\n### Added\n\n- The first one.\n";
    const found = (version, files) =>
      inFolder(
        { "CHANGELOG.md": released, "OpenRT/OpenRT.csproj": `<Project><Version>${version}</Version></Project>`, ...files },
        (root) => codes(runGovernanceChecks({ cwd: root, env: { PR_HEAD_REF: "feat/icon-rail" } })),
      );
    const line = { "changelog.d/12.added.md": "An icon rail.\n" };

    assert.deepEqual(found("0.1.0-alpha.1.dev", line), []);
    assert.deepEqual(found("0.1.0-alpha.1", line), ["ERR_GOV_VERSION_CHANGELOG_MISMATCH"]);
    assert.deepEqual(found("0.1.0-alpha.1", { "changelog.d/README.md": "About this folder.\n" }), []);
    assert.deepEqual(found("0.1.0-alpha.1.dev", { "changelog.d/12.add.md": "A rail.\n" }), ["ERR_GOV_CHANGELOG_FILE_INVALID"]);
  });
});

describe("runGovernanceChecks integration", () => {
  it("passes for valid PRs into main and skips pushes directly on main", () => {
    const validPr = runGovernanceChecks({
      cwd: process.cwd(),
      env: {
        GITHUB_EVENT_NAME: "pull_request",
        PR_HEAD_REF: "chore/repo-governance",
        PR_TITLE: "chore(repo): add governance checks and templates",
        PR_BODY: VALID_PR_BODY,
      },
    });
    assert.deepEqual(validPr, []);

    const pushMain = runGovernanceChecks({
      cwd: process.cwd(),
      env: {
        GITHUB_EVENT_NAME: "push",
        GITHUB_REF_NAME: "main",
      },
    });
    assert.deepEqual(pushMain, []);
  });

  it("accepts a squash commit pushed to main, and not the same subject in a pull request", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-squash-"));
    try {
      const git = (args) => execFileSync("git", args, { cwd: tmpDir, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
      git(["init", "-b", "main"]);
      git(["config", "user.name", "Test Engineer"]);
      git(["config", "user.email", "engineer@example.com"]);
      git(["commit", "--allow-empty", "-m", "chore(repo): seed the repository"]);
      const base = git(["rev-parse", "HEAD"]).trim();
      git(["commit", "--allow-empty", "-m", `feat(gameplay): ${"a".repeat(34)} (#12)`]);
      const range = { BASE_SHA: base, HEAD_SHA: "HEAD" };
      const pushed = { ...range, GITHUB_EVENT_NAME: "push", GITHUB_REF_NAME: "main" };
      assert.deepEqual(runGovernanceChecks({ cwd: tmpDir, env: pushed }), []);
      assert.deepEqual(
        runGovernanceChecks({ cwd: tmpDir, env: { ...range, PR_HEAD_REF: "feat/sample-change" } }).map((f) => f.code),
        ["ERR_GOV_COMMIT_MESSAGE_INVALID"],
      );
      git(["commit", "--allow-empty", "-m", "feat(ui): add popover", "-m", "Co-Authored-By: Claude <noreply@anthropic.com>"]);
      const [trailer, ...rest] = runGovernanceChecks({ cwd: tmpDir, env: { ...pushed, BASE_SHA: "HEAD~1" } });
      assert.deepEqual(rest, []);
      assert.match(trailer.message, /leave the history as it is/);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("accepts a release branch as the current branch and rejects lookalikes", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-release-"));
    try {
      const git = (args) => execFileSync("git", args, { cwd: tmpDir, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
      git(["init", "-b", "release/0.1"]);
      git(["config", "user.name", "Test Engineer"]);
      git(["config", "user.email", "engineer@example.com"]);
      git(["commit", "--allow-empty", "-m", "chore(repo): seed the repository"]);
      assert.deepEqual(runGovernanceChecks({ cwd: tmpDir, env: {} }), []);
      for (const branch of ["release/0.1.1", "release/0.1.0-alpha.1", "release/next"]) {
        git(["branch", "-m", branch]);
        assert.deepEqual(
          runGovernanceChecks({ cwd: tmpDir, env: {} }).map((finding) => finding.code),
          ["ERR_GOV_BRANCH_NAME_INVALID"],
          branch,
        );
      }
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("audits commit ranges in an isolated git repository for subjects and trailers", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-test-"));
    try {
      const git = (args) =>
        execFileSync("git", args, { cwd: tmpDir, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
      git(["init", "-b", "main"]);
      git(["config", "user.name", "Test Engineer"]);
      git(["config", "user.email", "engineer@example.com"]);

      fs.writeFileSync(
        path.join(tmpDir, "CHANGELOG.md"),
        "# Changelog\n\n## [0.1.0-alpha.1] - 2026-12-21\n\n### Added\n\n- Initial entry.\n",
      );
      fs.mkdirSync(path.join(tmpDir, "OpenRT"), { recursive: true });
      fs.writeFileSync(
        path.join(tmpDir, "OpenRT", "OpenRT.csproj"),
        "<Project><PropertyGroup><Version>0.1.0-alpha.1</Version></PropertyGroup></Project>\n",
      );
      git(["add", "CHANGELOG.md", "OpenRT/OpenRT.csproj"]);
      git(["commit", "-m", "chore(repo): seed initial governance files"]);
      const baseSha = git(["rev-parse", "HEAD"]).trim();

      git(["checkout", "-b", "feat/sample-change"]);
      fs.writeFileSync(path.join(tmpDir, "a.txt"), "a\n");
      git(["add", "a.txt"]);
      git(["commit", "-m", "Bad subject.\n\nCo-Authored-By: Claude <noreply@anthropic.com>"]);

      const findings = runGovernanceChecks({
        cwd: tmpDir,
        env: { BASE_SHA: baseSha, HEAD_SHA: "HEAD", PR_HEAD_REF: "feat/sample-change" },
      });
      const codes = new Set(findings.map((f) => f.code));
      assert.ok(codes.has("ERR_GOV_COMMIT_MESSAGE_INVALID"));
      assert.ok(codes.has("ERR_GOV_COMMIT_TRAILER_FORBIDDEN"));

      for (const fallbackBase of [
        "0000000000000000000000000000000000000000",
        "deadbeefdeadbeefdeadbeefdeadbeefdeadbeef",
      ]) {
        const fallbackFindings = runGovernanceChecks({
          cwd: tmpDir,
          env: { BASE_SHA: fallbackBase, HEAD_SHA: "HEAD", PR_HEAD_REF: "feat/sample-change" },
        });
        const fallbackCodes = new Set(fallbackFindings.map((f) => f.code));
        assert.ok(fallbackCodes.has("ERR_GOV_COMMIT_MESSAGE_INVALID"));
        assert.ok(fallbackCodes.has("ERR_GOV_COMMIT_TRAILER_FORBIDDEN"));
      }
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});

describe("the temporary repositories of these tests", () => {
  it("leave the surrounding repository unchanged when git starts the run", { skip: Boolean(process.env[NESTED_RUN]) }, () => {
    const outer = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-outer-"));
    try {
      const git = (args) => execFileSync("git", args, { cwd: outer, stdio: "pipe" });
      git(["init", "-b", "main"]);
      // Names the tests do not use, so that a test that writes its own here changes the file.
      git(["config", "user.name", "Surrounding Repository"]);
      git(["config", "user.email", "surrounding@example.com"]);
      fs.writeFileSync(path.join(outer, "kept.txt"), "kept\n");
      git(["add", "kept.txt"]);
      git(["commit", "-m", "chore(repo): seed the repository"]);

      const gitDir = path.join(outer, ".git");
      const state = () => {
        const branches = fs.readdirSync(path.join(gitDir, "refs", "heads"), { recursive: true })
          .map((name) => path.join("refs", "heads", name));
        const files = ["config", "HEAD", "index", ...branches].filter((name) => fs.statSync(path.join(gitDir, name)).isFile());
        // The index is binary; as base64 it stays readable in a failure message.
        return Object.fromEntries(
          files.map((name) => [name, fs.readFileSync(path.join(gitDir, name), name === "index" ? "base64" : "utf8")]),
        );
      };
      const before = state();

      const env = { ...process.env, [NESTED_RUN]: "1", GIT_DIR: gitDir, GIT_INDEX_FILE: path.join(gitDir, "index") };
      // With this variable the run would report to the runner of this one instead of having a result of its own.
      delete env.NODE_TEST_CONTEXT;
      const run = spawnSync(process.execPath, [fileURLToPath(import.meta.url)], { env, encoding: "utf8" });

      assert.deepEqual(state(), before, "the surrounding repository changed");
      assert.equal(run.status, 0, run.stdout);
    } finally {
      fs.rmSync(outer, { recursive: true, force: true });
    }
  });
});

describe("line ends", () => {
  // As git ls-files --eol -z prints it.
  const entry = (stored, attributes, file) => `i/${stored}`.padEnd(8) + "w/lf    " + `attr/${attributes}`.padEnd(23) + `\t${file}\0`;
  const codes = (listing) => validateLineEnds(listing).map((found) => found.code);

  it("accept LF, empty files, named binary files and files whose bytes are kept", () => {
    const listing =
      entry("lf", "text=auto eol=lf", "a.cs") +
      entry("none", "text=auto eol=lf", "empty.txt") +
      entry("lf", "text eol=crlf", "run.bat") +
      entry("-text", "-text", "picture.png") +
      entry("crlf", "-text", "tests/kept song.bms");
    assert.deepEqual(validateLineEnds(listing), []);
    assert.deepEqual(validateLineEnds(""), []);
  });

  it("refuse a text file that is stored with CRLF", () => {
    assert.deepEqual(codes(entry("crlf", "text=auto eol=lf", "a.cs")), ["ERR_GOV_LINE_ENDS_NOT_LF"]);
    assert.deepEqual(codes(entry("mixed", "text=auto eol=lf", "b.cs")), ["ERR_GOV_LINE_ENDS_NOT_LF"]);
    assert.deepEqual(codes(entry("crlf", "", "no rule.cs")), ["ERR_GOV_LINE_ENDS_NOT_LF"]);
  });

  it("refuse a binary file of a kind that is not named", () => {
    const [found] = validateLineEnds(entry("-text", "text=auto eol=lf", "sounds/hit.flac"));
    assert.equal(found.code, "ERR_GOV_BINARY_KIND_NOT_NAMED");
    assert.match(found.message, /"\*\.flac binary"/);
  });

  it("are read from the files git stores, whatever the settings of the computer", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-lines-"));
    try {
      const git = (args) => execFileSync("git", ["-c", "core.autocrlf=false", ...args], { cwd: tmpDir, stdio: "pipe" });
      git(["init", "-b", "main"]);
      fs.writeFileSync(path.join(tmpDir, "stored before.txt"), "a\r\nb\r\n");
      git(["add", "stored before.txt"]);
      fs.copyFileSync(path.join(repoRoot, ".gitattributes"), path.join(tmpDir, ".gitattributes"));
      fs.writeFileSync(path.join(tmpDir, "stored after.txt"), "a\r\nb\r\n");
      git(["add", ".gitattributes", "stored after.txt"]);

      const found = runGovernanceChecks({ cwd: tmpDir, env: {} });
      assert.deepEqual(found.map((one) => one.code), ["ERR_GOV_LINE_ENDS_NOT_LF"]);
      assert.match(found[0].message, /"stored before\.txt"/);

      git(["add", "--renormalize", "--", "stored before.txt"]);
      assert.deepEqual(runGovernanceChecks({ cwd: tmpDir, env: {} }), []);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("are not checked in a copy without .git, and a failure of git is named", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-gov-lines-"));
    try {
      assert.deepEqual(runGovernanceChecks({ cwd: tmpDir, env: {} }), []);
      execFileSync("git", ["init", "-b", "main"], { cwd: tmpDir, stdio: "pipe" });
      fs.writeFileSync(path.join(tmpDir, ".git", "index"), "broken");
      assert.deepEqual(
        runGovernanceChecks({ cwd: tmpDir, env: {} }).map((one) => one.code),
        ["ERR_GOV_STORED_FILES_UNREADABLE"],
      );
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("have a rule for every file of this repository", { skip: !fs.existsSync(path.join(repoRoot, ".git")) && "not a git repository" }, () => {
    const listing = execFileSync("git", ["ls-files", "--eol", "-z"], { cwd: repoRoot, encoding: "utf8" });
    const without = listing.split("\0").filter((line) => line && !/attr\/(?:-text|[^\t]*\beol=(?:lf|crlf)\b)/.test(line));
    assert.deepEqual(without, []);
  });
});
