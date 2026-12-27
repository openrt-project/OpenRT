import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "node:test";

import { appleWasOpened, checkFolder, checkUploads, macIsIncluded, main, plan, publish, waitingChangelogFiles } from "./publish-release.mjs";
import { DOWNLOADS, downloadsFor } from "./release-notes.mjs";

const COMMIT = "a".repeat(40);
const OTHER = "b".repeat(40);
const files = DOWNLOADS.map(({ file }) => file);

describe("whether a commit has a release to publish", () => {
  const check = (changes) => plan({ version: "0.1.0-alpha.1", commit: COMMIT, releases: [], tagCommit: null, ...changes });

  it("has one when its version is a release that nobody has published", () => {
    assert.deepEqual([check({}).publish, check({}).tag], [true, "v0.1.0-alpha.1"]);
    assert.equal(check({ releases: [{ tag_name: "v0.1.0-alpha.1", draft: true }] }).publish, true, "a run that stopped halfway left a draft");
    assert.equal(check({ tagCommit: COMMIT }).publish, true);
  });

  it("has none between two releases, or when it is published already", () => {
    assert.equal(check({ version: "0.1.0-alpha.1.dev" }).publish, false);
    assert.equal(check({ releases: [{ tag_name: "v0.1.0-alpha.1", draft: false }], tagCommit: OTHER }).publish, false);
  });

  it("stops while a line waits in changelog.d, until the version is published", () => {
    const waiting = ["13.fixed.md", "14\n::error::.md"];

    assert.throws(() => check({ waiting }), {
      message: "ERR_RELEASE_LINES_WAITING: the page of 0.1.0-alpha.1 would lack 13.fixed.md, 14\\n::error::.md of changelog.d/; move the lines into its section of CHANGELOG.md and delete the files",
    });
    assert.equal(check({ waiting, releases: [{ tag_name: "v0.1.0-alpha.1", draft: false }] }).publish, false);
    assert.equal(check({ waiting, version: "0.1.0-alpha.1.dev" }).publish, false, "between releases the lines wait for the next one");
  });

  it("finds the files that wait, without the README and hidden files", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-publish-lines-"));
    try {
      assert.deepEqual(waitingChangelogFiles(root), []);
      fs.mkdirSync(path.join(root, "changelog.d"));
      for (const name of ["README.md", ".gitkeep", "13.fixed.md", "9.added.md"]) fs.writeFileSync(path.join(root, "changelog.d", name), "One.\n");
      assert.deepEqual(waitingChangelogFiles(root), ["13.fixed.md", "9.added.md"]);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  });

  it("tells of a release that is in the changelog but was never published", () => {
    const between = { version: "0.1.0-alpha.1.dev", written: "0.1.0-alpha.1" };

    assert.equal(check(between).forgotten, "0.1.0-alpha.1");
    assert.equal(check({ ...between, releases: [{ tag_name: "v0.1.0-alpha.1", draft: false }] }).forgotten, null);
    assert.equal(check({ ...between, written: undefined }).forgotten, null);
  });

  it("stops when the tag belongs to another commit, or the version makes no sense", () => {
    assert.throws(() => check({ tagCommit: OTHER }), /ERR_RELEASE_TAG_TAKEN/);
    assert.throws(() => check({ version: "1.0" }), /ERR_RELEASE_VERSION/);
    assert.throws(() => check({ version: "" }), /ERR_RELEASE_VERSION/);
  });
});

describe("the downloads of a release", () => {
  it("have to be complete, with nothing else among them", () => {
    assert.doesNotThrow(() => checkFolder(files));
    assert.throws(() => checkFolder(files.slice(1)), new RegExp(`missing: ${files[0]}; not expected: none`));
    assert.throws(() => checkFolder([...files, "notes.txt"]), /missing: none; not expected: notes\.txt/);
  });

  it("are those for Windows and Linux when there are none for Macs", () => {
    const four = downloadsFor(false).map(({ file }) => file);

    assert.doesNotThrow(() => checkFolder(four, four));
    assert.throws(() => checkFolder(files, four), /missing: none; not expected: OpenRT-mac-apple\.zip, OpenRT-mac-intel\.zip/);
    assert.throws(() => checkFolder(four.slice(1), four), new RegExp(`missing: ${four[0]}; not expected: none`));
  });

  it("have to arrive on GitHub as they are here", () => {
    const local = [{ name: "a.zip", size: 10 }, { name: "b.zip", size: 20 }];
    const arrived = local.map((file) => ({ ...file, state: "uploaded" }));

    assert.doesNotThrow(() => checkUploads(local, arrived));
    assert.throws(() => checkUploads(local, arrived.slice(1)), /ERR_RELEASE_UPLOAD.*a\.zip/);
    assert.throws(() => checkUploads(local, [arrived[0], { ...arrived[1], size: 19 }]), /b\.zip/);
    assert.throws(() => checkUploads(local, [arrived[0], { ...arrived[1], state: "starter" }]), /b\.zip/);
    assert.throws(() => checkUploads(local, [...arrived, { name: "c.zip", size: 1, state: "uploaded" }]), /3 files instead of 2/);
  });
});

describe("the job that opens the Apple download", () => {
  it("lets a release go on when it passed or was skipped", () => {
    assert.equal(appleWasOpened("success"), true);
    assert.equal(appleWasOpened("skipped"), false);
  });

  it("stops the release with any other result, and without one", () => {
    for (const result of ["failure", "cancelled", "", undefined]) {
      assert.throws(() => appleWasOpened(result), /ERR_RELEASE_APPLE_MAC/, String(result));
    }
  });
});

describe("the job that opens the Intel Mac download", () => {
  it("says whether the release has Mac downloads", () => {
    assert.equal(macIsIncluded("success"), true);
    assert.equal(macIsIncluded("skipped"), false);
  });

  it("stops the release with any other result, and without one", () => {
    for (const result of ["failure", "cancelled", "", undefined]) {
      assert.throws(() => macIsIncluded(result), /ERR_RELEASE_MAC/, String(result));
    }
  });
});

describe("publishing", () => {
  const next = { version: "0.1.0-alpha.1", tag: "v0.1.0-alpha.1" };
  const downloads = [{ name: "a.zip", size: 10 }, { name: "b.zip", size: 20 }];

  /** Stands in for GitHub and writes down what was asked of it. */
  function standIn({ releases = [], arrives = (file) => ({ ...file, state: "uploaded" }) } = {}) {
    const calls = [];
    const uploaded = [];
    return {
      calls,
      releases: () => releases,
      remove: ({ id }) => calls.push(`remove ${id}`),
      create: (body) => (calls.push(["create", body]), { id: 7 }),
      upload: (draft, file) => (calls.push(`upload ${file.name} to ${draft.id}`), uploaded.push(arrives(file))),
      uploaded: () => uploaded,
      change: ({ id }, body) => (calls.push([`change ${id}`, body]), { html_url: "https://example.com/release" }),
    };
  }
  const start = (github, changes) => publish({ next, commit: COMMIT, page: "the page", files: downloads, github, ...changes });

  it("shows the release only after every file has arrived", () => {
    const github = standIn();

    assert.equal(start(github).html_url, "https://example.com/release");
    assert.deepEqual(github.calls, [
      ["create", { tag_name: "v0.1.0-alpha.1", target_commitish: COMMIT, name: "OpenRT 0.1.0-alpha.1", body: "the page", draft: true, prerelease: true }],
      "upload a.zip to 7",
      "upload b.zip to 7",
      ["change 7", { draft: false, prerelease: true, make_latest: "false" }],
    ]);
  });

  /** Runs "publish" on a folder that holds these made-up downloads, and returns what was asked of GitHub. */
  function publishFolder(context, names, env) {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-release-test-"));
    context.after(() => fs.rmSync(folder, { recursive: true, force: true }));
    for (const file of names) fs.writeFileSync(path.join(folder, file), "made up");
    const github = standIn();
    main("publish", folder, "someone/game", {
      github,
      head: () => COMMIT,
      find: () => ({ ...next, publish: true, reason: "made up" }),
      changelog: () => "## [0.1.0-alpha.1] - 2026-12-24\n\n- The first one.\n",
      env,
    });
    return github.calls;
  }

  it("publishes the four downloads for Windows and Linux when the Mac jobs were skipped", (context) => {
    const four = downloadsFor(false).map(({ file }) => file);
    const skipped = { MAC_RESULT: "skipped", APPLE_MAC_RESULT: "skipped" };
    const calls = publishFolder(context, four, skipped);

    assert.deepEqual(calls.filter((call) => String(call).startsWith("upload")).sort(), four.map((file) => `upload ${file} to 7`).sort());
    assert.doesNotMatch(calls[0][1].body, /mac/i);
    assert.equal(calls.at(-1)[0], "change 7");
    assert.throws(() => publishFolder(context, files, skipped), /ERR_RELEASE_DOWNLOADS: missing: none; not expected: OpenRT-mac-/);
  });

  it("publishes all six when the Mac jobs ran, and nothing without their result", (context) => {
    const ran = { MAC_RESULT: "success", APPLE_MAC_RESULT: "skipped" };
    const calls = publishFolder(context, files, ran);

    assert.equal(calls.filter((call) => String(call).startsWith("upload")).length, 6);
    assert.match(calls[0][1].body, /OpenRT-mac-intel\.zip[\s\S]*\*\*Mac:\*\*/);
    assert.throws(() => publishFolder(context, downloadsFor(false).map(({ file }) => file), ran), /missing: OpenRT-mac-apple\.zip, OpenRT-mac-intel\.zip/);
    assert.throws(() => publishFolder(context, files, { APPLE_MAC_RESULT: "skipped" }), /ERR_RELEASE_MAC/);
  });

  it("says on the page whether the run opened the Apple download", (context) => {
    const pageAfter = (result) => publishFolder(context, files, { MAC_RESULT: "success", APPLE_MAC_RESULT: result })[0][1].body;

    assert.match(pageAfter("skipped"), /has not been opened/);
    assert.doesNotMatch(pageAfter("success"), /has not been opened/);
    assert.throws(() => pageAfter(undefined), /ERR_RELEASE_APPLE_MAC/);
  });

  it("stays invisible when a file arrives damaged", () => {
    const github = standIn({ arrives: (file) => ({ ...file, size: file.size - 1, state: "uploaded" }) });

    assert.throws(() => start(github), /ERR_RELEASE_UPLOAD/);
    assert.ok(!github.calls.some((call) => call[0].startsWith("change")));
  });

  it("makes a full version the latest one", () => {
    const github = standIn();

    start(github, { next: { version: "0.1.0", tag: "v0.1.0" } });
    assert.deepEqual(github.calls.at(-1), ["change 7", { draft: false, prerelease: false, make_latest: "true" }]);
  });

  it("replaces the draft of a stopped run, but not one that a person wrote", () => {
    const draft = (id, login, tag = next.tag) => ({ id, draft: true, tag_name: tag, author: { login } });

    const repeated = standIn({ releases: [draft(3, "github-actions[bot]"), draft(4, "github-actions[bot]", "v0.0.9"), { id: 5, draft: false, tag_name: "default-sounds" }] });
    start(repeated);
    assert.deepEqual(repeated.calls.filter((call) => String(call).startsWith("remove")), ["remove 3"]);

    const written = standIn({ releases: [draft(3, "somebody")] });
    assert.throws(() => start(written), /ERR_RELEASE_DRAFT: somebody has a draft/);
    assert.deepEqual(written.calls, []);
  });
});
