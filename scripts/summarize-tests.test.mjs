import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import { MAX_FAILURES, readResults, summary } from "./summarize-tests.mjs";

const scripts = path.dirname(fileURLToPath(import.meta.url));

// The shape of the file that "dotnet test --logger trx" writes, cut to what is read.
function trx(tests, { runError } = {}) {
  const results = tests.map(({ name, outcome, message }, id) =>
    message === undefined
      ? `<UnitTestResult testId="${id}" testName="${name}" outcome="${outcome}" />`
      : `<UnitTestResult testId="${id}" testName="${name}" outcome="${outcome}">
      <Output><ErrorInfo><Message>${message}</Message><StackTrace>at Somewhere()</StackTrace></ErrorInfo></Output>
    </UnitTestResult>`);
  const definitions = tests.map(({ name }, id) =>
    `<UnitTest name="${name}" id="${id}"><TestMethod className="OpenRT.Tests.SampleTests" name="${name}" /></UnitTest>`);
  const run = runError ? `<RunInfos><RunInfo outcome="Error"><Text>${runError}</Text></RunInfo></RunInfos>` : "";
  return `\uFEFF<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>${results.join("\n")}</Results>
  <TestDefinitions>${definitions.join("\n")}</TestDefinitions>
  <ResultSummary outcome="Completed">${run}</ResultSummary>
</TestRun>
`;
}

const PASSING = [
  { name: "Adds", outcome: "Passed" },
  { name: "Draws", outcome: "NotExecuted", message: "No graphics device can be created here." },
  { name: "Subtracts", outcome: "Passed" },
];

const summaryOf = (xml, outcome) => summary({ system: "Mac", outcome, results: readResults(xml) });

describe("summing up a test run", () => {
  it("shows a passed run as one line of counts", () => {
    assert.equal(summaryOf(trx(PASSING), "success"), "### Mac: 2 passed, 1 skipped\n");
  });

  it("starts with the names and messages of the failed tests", () => {
    const text = summaryOf(trx([
      ...PASSING,
      { name: "Fails(&quot;a&lt;b &amp; c&quot;)", outcome: "Failed", message: "  Expected: &lt;3&gt;\r\n  But was:  4\r\n" },
      { name: "Throws", outcome: "Failed", message: "System.IO.IOException : the file is taken" },
    ]), "failure");

    assert.equal(text, [
      "### Mac: 2 tests failed",
      "<code>SampleTests&#46;Fails&#40;&#34;a&#60;b &#38; c&#34;&#41;</code>",
      "      Expected: <3>\n      But was:  4",
      "<code>SampleTests&#46;Throws</code>",
      "    System.IO.IOException : the file is taken",
      "2 passed, 1 skipped.",
    ].join("\n\n") + "\n");
  });

  it("keeps a long list and a long message short", () => {
    const many = Array.from({ length: MAX_FAILURES + 5 }, (_, i) => ({ name: `Case${i}`, outcome: "Failed", message: "x\n".repeat(50) }));
    const text = summaryOf(trx(many), "failure");

    assert.equal(text.match(/<code>/g).length, MAX_FAILURES);
    assert.match(text, /^And 5 more\. /m);
    assert.equal(text.split("\n").filter((line) => line.startsWith("    x")).length, MAX_FAILURES * 8);
    assert.ok(summaryOf(trx([{ name: "Long", outcome: "Failed", message: "y".repeat(10_000) }]), "failure").length < 1000);
  });

  // A crash of the test host leaves a complete file with an error for the run and, at times, not one result.
  it("says that a crashed run stopped early, and why", () => {
    const text = summaryOf(trx([], { runError: "The active test run was aborted. Reason: Test host process crashed" }), "failure");

    assert.match(text, /^### Mac: the test run stopped early\n/);
    assert.match(text, /0 passed, 0 skipped/);
    assert.match(text, /^ {4}The active test run was aborted\. Reason: Test host process crashed$/m);
  });

  it("never shows a run as passed when the test step failed", () => {
    assert.match(summaryOf(trx(PASSING), "failure"), /^### Mac: the test run stopped early\n/);
  });

  it("reads a file that stops halfway as far as it goes", () => {
    const whole = trx([...PASSING, { name: "Fails", outcome: "Failed", message: "boom" }]);
    const cut = whole.slice(0, whole.indexOf("<TestDefinitions>"));

    assert.match(summaryOf(cut, "failure"), /^### Mac: 1 test failed\n\n<code>Fails<\/code>\n/);
    assert.match(summaryOf(cut, "failure"), /The test run also stopped early\./);
    assert.match(summaryOf(whole.slice(0, whole.indexOf("</Results>")), "success"), /stopped early/);
  });

  it("says that there are no results for an empty file", () => {
    assert.equal(readResults(""), null);
    assert.match(summaryOf("", "failure"), /^### Mac: no test results\n\n.*before it wrote any result/);
    assert.match(summaryOf("", "skipped"), /an earlier step failed/);
  });

  it("writes to the summary page, also when there is no file", () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), "summarize-tests-"));
    try {
      const page = path.join(folder, "summary.md");
      const env = { ...process.env, GITHUB_STEP_SUMMARY: page, TEST_SYSTEM: "Linux", TEST_OUTCOME: "failure" };
      const sumUp = (file) => execFileSync(process.execPath, [path.join(scripts, "summarize-tests.mjs"), file], { env });

      sumUp(path.join(folder, "missing.trx"));
      fs.writeFileSync(path.join(folder, "one.trx"), trx([{ name: "Fails", outcome: "Failed", message: "boom" }]));
      sumUp(path.join(folder, "one.trx"));

      const text = fs.readFileSync(page, "utf8");
      assert.match(text, /^### Linux: no test results\n/);
      assert.match(text, /^### Linux: 1 test failed$/m);
    } finally {
      fs.rmSync(folder, { recursive: true, force: true });
    }
  });

  it("reads the file that the test step writes, also after a failure", () => {
    const action = fs.readFileSync(path.join(scripts, "..", ".github", "actions", "test", "action.yml"), "utf8");
    const file = action.match(/LogFileName=([\w.]+)/)[1];
    const step = action.split("- name: ").find((part) => part.includes("summarize-tests.mjs"));

    assert.ok(step.includes(`summarize-tests.mjs OpenRT.Tests/TestResults/${file}`));
    assert.match(step, /^\s+if: always\(\)$/m);
  });
});
