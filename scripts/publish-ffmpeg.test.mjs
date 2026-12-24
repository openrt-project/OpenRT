import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import { checkFolder, checkFree, entryText, filesOfEntry, publish, readSettings, sha256Sums, tagOf, TARGETS } from "./publish-ffmpeg.mjs";

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const read = (...parts) => fs.readFileSync(path.join(ROOT, ...parts), "utf8");
const COMMIT = "a".repeat(40);
const OTHER = "b".repeat(40);
const settings = readSettings(read("native", "ffmpeg", "release.conf"));
const workflowText = (file) => read(".github", "workflows", file).replace(/\r\n/g, "\n");
/** The lines of one job of a workflow, from its name to the next job. */
const job = (workflow, name) => workflow.split(`\n  ${name}:\n`)[1].split(/\n\n {2}(?=\S)/)[0].replace(/^/, "\n");
/** The rows of the matrix that the workflow "FFmpeg" runs. */
const systems = () =>
  [...workflowText("ffmpeg.yml").matchAll(/- \{ target: ([\w-]+), build-on: ([\w.-]+), test-on: ([\w.-]+) \}/g)]
    .map(([, target, buildOn, testOn]) => ({ target, buildOn, testOn }));

describe("what the build and the entry agree on", () => {
  it("names the version and pins everything that is fetched", () => {
    assert.match(tagOf(settings), /^ffmpeg-\d+\.\d+/);
    for (const name of ["SOURCE_SHA256", "SIGNATURE_SHA256", "LLVM_MINGW_SHA256"]) assert.match(settings[name], /^[0-9a-f]{64}$/, name);
    for (const name of ["LINUX_IMAGE", "WINDOWS_IMAGE"]) assert.match(settings[name], /@sha256:[0-9a-f]{64}$/, name);
  });

  it("builds Mac libraries for the oldest macOS that the app opens on", () => {
    const minimum = read("OpenRT", "Packaging", "mac", "Info.plist").match(/<key>LSMinimumSystemVersion<\/key>\s*<string>([^<]+)</)?.[1];

    assert.equal(settings.MACOS_MIN, minimum);
  });

  it("builds and tests every system that the entry offers", () => {
    const system = workflowText("ffmpeg-system.yml");

    assert.deepEqual(systems().map(({ target }) => target).sort(), [...TARGETS].sort());
    assert.match(job(system, "build"), /runs-on: \$\{\{ inputs\.build-on \}\}\n/);
    assert.match(job(system, "test"), /\n {4}needs: build\n {4}if: inputs\.test\n {4}runs-on: \$\{\{ inputs\.test-on \}\}\n/);
  });

  it("publishes only when every system is built and tested", () => {
    const workflow = workflowText("ffmpeg.yml");

    assert.match(job(workflow, "system"), /\n {4}uses: \.\/\.github\/workflows\/ffmpeg-system\.yml\n/);
    assert.match(job(workflow, "system"), /\n {6}fail-fast: false\n/);
    assert.match(job(workflow, "publish"), /\n {4}needs: system\n/);
  });

  it("builds both Mac sets on an Intel Mac, and needs an Apple Mac only to publish", () => {
    const workflow = workflowText("ffmpeg.yml");
    const onMainByHand = job(workflow, "publish").match(/\n {4}if: (.+)\n/)?.[1];
    const rows = systems();

    assert.deepEqual(rows.filter(({ target }) => target.startsWith("osx-")).map(({ buildOn }) => buildOn), ["macos-15-intel", "macos-15-intel"]);
    assert.deepEqual(rows.filter(({ buildOn, testOn }) => [buildOn, testOn].includes("macos-26")).map(({ target }) => target), ["osx-arm64"]);
    // The set for Apple processors is run exactly when a run may publish, so that nothing is published untested.
    assert.ok(job(workflow, "system").includes(`test: \${{ matrix.target != 'osx-arm64' || (${onMainByHand}) }}`), "the test of osx-arm64");
  });

  it("builds no Mac set while the Mac jobs are off, and stops a run that would publish", () => {
    const system = workflowText("ffmpeg-system.yml");

    assert.ok(job(system, "build").includes("\n    if: vars.MAC_RUNNERS == 'true' || !startsWith(inputs.target, 'osx-')\n"));
    // The test follows its build: nothing in its condition runs it after a skipped one.
    assert.doesNotMatch(job(system, "test"), /^ {4}if: .*\b(always|cancelled|failure)\(/m);
    // The condition knows a Mac set by its name, so every row that asks for a Mac has to carry it.
    for (const { target, buildOn, testOn } of systems()) {
      assert.equal([buildOn, testOn].some((machine) => machine.startsWith("macos-")), target.startsWith("osx-"), target);
    }
    const stop = job(workflowText("ffmpeg.yml"), "free");
    assert.match(stop, /if: github\.event_name == 'workflow_dispatch' && github\.ref == 'refs\/heads\/main' && vars\.MAC_RUNNERS != 'true'\n\s+run: \|\n.*ERR_FFMPEG_MAC_OFF.*\n\s+exit 1\n/);
  });

  it("looks for the entry before it builds anything", () => {
    const workflow = workflowText("ffmpeg.yml");

    assert.match(job(workflow, "free"), /run: node scripts\/publish-ffmpeg\.mjs check\n/);
    assert.match(job(workflow, "system"), /\n {4}needs: free\n/);
  });
});

describe("the entry", () => {
  it("gets a number from the second build of a version on", () => {
    assert.equal(tagOf({ FFMPEG_VERSION: "8.1.4", FFMPEG_BUILD: "1" }), "ffmpeg-8.1.4");
    assert.equal(tagOf({ FFMPEG_VERSION: "8.1.4", FFMPEG_BUILD: "2" }), "ffmpeg-8.1.4-2");
    assert.throws(() => tagOf({ FFMPEG_VERSION: "8.1.4", FFMPEG_BUILD: "0" }), /ERR_FFMPEG_VERSION/);
    assert.throws(() => tagOf({}), /ERR_FFMPEG_VERSION/);
  });

  it("has to be complete, with nothing else in it", () => {
    const files = filesOfEntry("8.1.4");

    assert.equal(files.length, 9);
    assert.doesNotThrow(() => checkFolder(files, "8.1.4"));
    assert.doesNotThrow(() => checkFolder([...files, "SHA256SUMS"], "8.1.4"), "a run that is repeated on one computer");
    assert.throws(() => checkFolder(files.slice(1), "8.1.4"), new RegExp(`missing: ${files[0]}; not expected: none`));
    assert.throws(() => checkFolder([...files, "notes.txt"], "8.1.4"), /missing: none; not expected: notes\.txt/);
  });

  it("lists checksums as sha256sum reads them", () => {
    assert.equal(sha256Sums([["a", "abc"]]), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  a\n");
  });

  it("names the license, the source and every file", () => {
    const text = entryText({ settings, repository: "example/game", commit: COMMIT });

    assert.match(text, /LGPL, version 2\.1/);
    assert.match(text, new RegExp(`https://github.com/example/game/tree/${COMMIT}/native/ffmpeg`));
    for (const file of [...filesOfEntry(settings.FFMPEG_VERSION), "SHA256SUMS"]) assert.ok(text.includes(file), file);
  });

  it("is never changed once it is published", () => {
    const check = (changes) => checkFree({ tag: "ffmpeg-8.1.4", commit: COMMIT, releases: [], tagCommit: null, ...changes });

    assert.doesNotThrow(() => check({}));
    assert.doesNotThrow(() => check({ releases: [{ tag_name: "ffmpeg-8.1.4", draft: true }] }), "a run that stopped halfway");
    assert.doesNotThrow(() => check({ tagCommit: COMMIT }));
    assert.throws(() => check({ releases: [{ tag_name: "ffmpeg-8.1.4", draft: false }] }), /ERR_FFMPEG_ENTRY_EXISTS/);
    assert.throws(() => check({ tagCommit: OTHER }), /ERR_RELEASE_TAG_TAKEN/);
  });
});

describe("publishing", () => {
  const files = [{ name: "a.tar.gz", size: 10 }, { name: "SHA256SUMS", size: 20 }];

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
      change: ({ id }, body) => (calls.push([`change ${id}`, body]), { html_url: "https://example.com/entry" }),
    };
  }
  const start = (github) => publish({ tag: "ffmpeg-8.1.4", commit: COMMIT, title: "the title", text: "the text", files, github });

  it("shows the entry only after every file has arrived, as a pre-release that is never the latest", () => {
    const github = standIn();

    assert.equal(start(github).html_url, "https://example.com/entry");
    assert.deepEqual(github.calls, [
      ["create", { tag_name: "ffmpeg-8.1.4", target_commitish: COMMIT, name: "the title", body: "the text", draft: true, prerelease: true, make_latest: "false" }],
      "upload a.tar.gz to 7",
      "upload SHA256SUMS to 7",
      ["change 7", { draft: false, prerelease: true, make_latest: "false" }],
    ]);
  });

  it("stays invisible when a file arrives damaged", () => {
    const github = standIn({ arrives: (file) => ({ ...file, size: file.size - 1, state: "uploaded" }) });

    assert.throws(() => start(github), /ERR_RELEASE_UPLOAD/);
    assert.ok(!github.calls.some((call) => call[0].startsWith("change")));
  });

  it("replaces the draft of a stopped run, but not one that a person wrote", () => {
    const draft = (id, login) => ({ id, draft: true, tag_name: "ffmpeg-8.1.4", author: { login } });

    const repeated = standIn({ releases: [draft(3, "github-actions[bot]")] });
    start(repeated);
    assert.equal(repeated.calls[0], "remove 3");

    const written = standIn({ releases: [draft(3, "somebody")] });
    assert.throws(() => start(written), /ERR_RELEASE_DRAFT: somebody has a draft/);
    assert.deepEqual(written.calls, []);
  });
});
