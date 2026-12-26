import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "node:test";

import { move, show } from "./changelog.mjs";

// A hook or "git rebase --exec" starts its processes with variables that name its repository and override cwd. Cleared here,
// before any test starts git, they cannot lead these tests out of a temporary repository.
for (const name of execFileSync("git", ["rev-parse", "--local-env-vars"], { encoding: "utf8" }).split(/\s+/).filter(Boolean)) {
  delete process.env[name];
}

const RELEASE = "## [0.1.0-alpha.1] - 2026-12-23\n\n### Added\n\n- The first one.\n";
const BASE = `# Changelog\n\n## [Unreleased]\n\n### Added\n\n- A rail.\n\n### Fixed\n\n- A note stays gray.\n\n${RELEASE}`;

/** A repository with `base` on main and a branch that was cut from it. */
function inBranch(run, base = BASE) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-changelog-"));
  const git = (...args) => execFileSync("git", args, { cwd: root, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
  const read = (name) => fs.readFileSync(path.join(root, name), "utf8");
  const write = (name, text) => {
    fs.mkdirSync(path.dirname(path.join(root, name)), { recursive: true });
    fs.writeFileSync(path.join(root, name), text);
  };
  try {
    git("init", "-b", "main");
    git("config", "user.name", "Test Engineer");
    git("config", "user.email", "engineer@example.com");
    write("CHANGELOG.md", base);
    git("add", "CHANGELOG.md");
    git("commit", "-m", "chore(repo): seed the repository");
    git("checkout", "-b", "feat/more-songs");
    const commit = (text) => {
      write("CHANGELOG.md", text);
      git("commit", "-m", "docs(repo): add a line", "--", "CHANGELOG.md");
    };
    run({ root, git, read, write, commit, run: (options) => move({ root, base: "main", ...options }) });
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
}

describe("moving a branch over to changelog.d", () => {
  it("writes the lines it adds as files and leaves CHANGELOG.md as main has it", () => {
    inBranch(({ read, commit, write, run }) => {
      commit(BASE.replace("- A rail.\n", "- A rail.\n- A screen.\n"));
      // Not committed yet, and one sentence on two lines.
      write("CHANGELOG.md", read("CHANGELOG.md").replace("- A note stays gray.\n", "- A note stays gray.\n- A crash\n  on start.\n"));

      const result = run({ issue: "12" });

      assert.deepEqual(result, { written: ["changelog.d/12.added.md", "changelog.d/12.fixed.md"], reworded: 0, findings: [] });
      assert.equal(read("changelog.d/12.added.md"), "A screen.\n");
      assert.equal(read("changelog.d/12.fixed.md"), "A crash on start.\n");
      assert.equal(read("CHANGELOG.md"), BASE);
      assert.deepEqual(run({ issue: "12" }).written, [], "a second run has nothing left to move");
      assert.equal(read("changelog.d/12.added.md"), "A screen.\n");
    });
  });

  it("keeps a reworded line where it stood, and moves what is new beside it", () => {
    inBranch(({ read, commit, run }) => {
      commit(BASE.replace("- A note stays gray.\n", "- A let-go note stays gray.\n- A missed head shows as held.\n"));

      const result = run({ issue: "12" });

      assert.equal(result.reworded, 1);
      assert.equal(read("CHANGELOG.md"), BASE.replace("- A note stays gray.", "- A let-go note stays gray."));
      assert.equal(read("changelog.d/12.fixed.md"), "A missed head shows as held.\n");
    });
  });

  it("removes the headings the branch added for its lines", () => {
    const released = `# Changelog\n\n${RELEASE}`;
    inBranch(({ read, commit, run }) => {
      commit(released.replace("## [0.1.0-alpha.1]", "## [Unreleased]\n\n### Fixed\n\n- A crash.\n\n## [0.1.0-alpha.1]"));

      assert.deepEqual(run({ issue: "12" }).written, ["changelog.d/12.fixed.md"]);
      assert.equal(read("CHANGELOG.md"), released);
    }, released);
  });

  it("takes a line that a rebase left under a release", () => {
    inBranch(({ read, commit, run }) => {
      commit(BASE.replace("- The first one.\n", "- The first one.\n- A late line.\n"));

      assert.deepEqual(run({ issue: "12" }).written, ["changelog.d/12.added.md"]);
      assert.equal(read("CHANGELOG.md"), BASE);
    });
  });

  it("names the files after the branch without an issue number", () => {
    inBranch(({ read, commit, run }) => {
      commit(BASE.replace("- A rail.\n", "- A rail.\n- A screen.\n"));

      assert.deepEqual(run({}).written, ["changelog.d/+more-songs.added.md"]);
      assert.equal(read("changelog.d/+more-songs.added.md"), "A screen.\n");
    });
  });

  it("does not write a line twice that a file already has", () => {
    inBranch(({ read, commit, write, run }) => {
      write("changelog.d/11.added.md", "A screen.\n");
      write("changelog.d/12.added.md", "A list.\n");
      commit(BASE.replace("- A rail.\n", "- A rail.\n- A screen.\n- A map.\n"));

      assert.deepEqual(run({ issue: "12" }).written, ["changelog.d/12.added.md"]);
      assert.equal(read("changelog.d/12.added.md"), "A list.\nA map.\n");
      assert.equal(read("CHANGELOG.md"), BASE);
    });
  });

  it("refuses an issue number or a base it cannot use, and changes nothing", () => {
    inBranch(({ root, read, commit, run }) => {
      const text = BASE.replace("- A rail.\n", "- A rail.\n- A screen.\n");
      commit(text);

      assert.throws(() => run({ issue: "#12" }), /ERR_CHANGELOG_MOVE_ISSUE/);
      assert.throws(() => run({ issue: "12", base: "origin/main" }), /ERR_CHANGELOG_MOVE_BASE.*git fetch origin/s);
      assert.equal(read("CHANGELOG.md"), text);
      assert.equal(fs.existsSync(path.join(root, "changelog.d")), false);
    });
  });
});

describe("what the next release will say", () => {
  it("joins CHANGELOG.md and the files under one Unreleased heading", () => {
    inBranch(({ root, write }) => {
      write("changelog.d/12.added.md", "A screen.\n");

      assert.equal(show(root), "# Changelog\n\n## [Unreleased]\n\n### Added\n\n- A rail.\n- A screen.\n\n### Fixed\n\n- A note stays gray.\n");

      write("changelog.d/13.add.md", "A list.\n");
      assert.throws(() => show(root), /ERR_GOV_CHANGELOG_FILE_INVALID/);
    });
  });
});
