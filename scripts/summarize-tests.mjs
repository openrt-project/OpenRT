// Writes what a test run found to the summary page of the workflow run: the names and messages of the failed tests, or one line
// with the counts. It only reports; the exit code of the test run decides whether the job passes.
// usage: node scripts/summarize-tests.mjs <results.trx>   (without GITHUB_STEP_SUMMARY it prints)
//        TEST_SYSTEM names the computer; TEST_OUTCOME is what the test step came to ("success", "failure", ...)
import fs from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";

// The summary page has a size limit, and a long list buries the first failure, which often explains the rest.
export const MAX_FAILURES = 30;
const MAX_LINES = 8;
const MAX_MESSAGE = 600;
const MAX_NAME = 200;

const PASSED = new Set(["Passed", "PassedButRunAborted", "Warning"]);
const FAILED = new Set(["Failed", "Error", "Timeout", "Aborted"]);
const ENTITIES = { lt: "<", gt: ">", amp: "&", quot: '"', apos: "'" };

const decode = (text) =>
  text.replace(/&(#x[0-9a-fA-F]+|#\d+|lt|gt|amp|quot|apos);/g, (whole, name) =>
    name.startsWith("#") ? String.fromCodePoint(Number(name[1] === "x" ? `0${name.slice(1)}` : name.slice(1))) : ENTITIES[name]);

// Enough XML for a .trx file, whose writer escapes "<" and ">" everywhere, so a tag cannot hide in a message or a name.
function elements(xml, name) {
  const pattern = new RegExp(`<${name}(\\s[^>]*?)?(?:/>|>([\\s\\S]*?)</${name}>)`, "g");
  return [...xml.matchAll(pattern)].map(([, attributes = "", inner = ""]) => ({
    ...Object.fromEntries([...attributes.matchAll(/([\w:]+)="([^"]*)"/g)].map(([, key, value]) => [key, decode(value)])),
    inner,
  }));
}

const textOf = (xml, name) => decode(elements(xml, name)[0]?.inner ?? "");

/** What a .trx file holds, or null when it holds no test run. A file that stops halfway is read as far as it goes. */
export function readResults(xml) {
  if (!xml.includes("<TestRun")) return null;
  // A result names its method only; the class is in the list of definitions.
  const classes = new Map(
    elements(xml, "UnitTest").map(({ id, inner }) => [id, inner.match(/<TestMethod\s[^>]*?className="([^",]*)/)?.[1] ?? ""]),
  );
  const results = { passed: 0, skipped: 0, failed: [], errors: [], complete: xml.trimEnd().endsWith("</TestRun>") };
  for (const { testId, testName = "", outcome, inner } of elements(xml, "UnitTestResult")) {
    if (PASSED.has(outcome)) results.passed += 1;
    else if (!FAILED.has(outcome)) results.skipped += 1;
    else {
      const owner = (classes.get(testId) ?? "").split(".").at(-1);
      results.failed.push({ name: owner ? `${owner}.${testName}` : testName, message: textOf(inner, "Message") });
    }
  }
  // Problems of the run as a whole, such as a crash of the process that runs the tests.
  results.errors = elements(xml, "RunInfo").filter(({ outcome }) => outcome === "Error").map(({ inner }) => textOf(inner, "Text"));
  return results;
}

function clip(text, length) {
  const whole = text.replace(/\r\n?/g, "\n").replace(/^(?:[ \t]*\n)+/, "").trimEnd();
  const short = whole.split("\n").slice(0, MAX_LINES).join("\n").slice(0, length);
  return short === whole ? short : `${short} ...`;
}

// An indented block is shown as it is written, so nothing in a message needs escaping.
const block = (text) => clip(text, MAX_MESSAGE).split("\n").map((line) => `    ${line}`).join("\n");

// Arguments of a test can put any character into its name, and Markdown still works between these tags.
const code = (name) =>
  `<code>${clip(name.replace(/\s+/g, " "), MAX_NAME).replace(/[^\p{L}\p{N} ]/gu, (c) => `&#${c.codePointAt(0)};`)}</code>`;

/** The Markdown for the summary page. A run is shown as passed only when the test step succeeded or says nothing. */
export function summary({ system, outcome, results }) {
  if (!results) {
    const reason = outcome === "skipped"
      ? "The tests did not run, because an earlier step failed."
      : "The test run ended before it wrote any result. See the log of this job.";
    return `### ${system}: no test results\n\n${reason}\n`;
  }

  const { passed, skipped, failed, errors, complete } = results;
  const counts = `${passed} passed, ${skipped} skipped`;
  const parts = [];
  if (failed.length > 0) {
    parts.push(`### ${system}: ${failed.length} ${failed.length === 1 ? "test" : "tests"} failed`);
    for (const { name, message } of failed.slice(0, MAX_FAILURES)) {
      parts.push(code(name));
      if (message.trim()) parts.push(block(message));
    }
    if (failed.length > MAX_FAILURES) parts.push(`And ${failed.length - MAX_FAILURES} more. See the log of this job.`);
    parts.push(`${counts}.`);
    if (errors.length > 0 || !complete) parts.push("The test run also stopped early.");
  } else if (!complete || (outcome !== "success" && outcome !== "")) {
    parts.push(`### ${system}: the test run stopped early`);
    parts.push(`No test is marked as failed, and not all of them may have run. Until then: ${counts}. See the log of this job.`);
  } else {
    return `### ${system}: ${counts}\n`;
  }
  parts.push(...errors.map(block));
  return `${parts.join("\n\n")}\n`;
}

function main(file, { GITHUB_STEP_SUMMARY: page, TEST_SYSTEM: system = "Tests", TEST_OUTCOME: outcome = "" }) {
  const results = fs.existsSync(file) ? readResults(fs.readFileSync(file, "utf8")) : null;
  const text = summary({ system, outcome, results });
  if (page) fs.appendFileSync(page, text);
  else process.stdout.write(text);
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const [file] = process.argv.slice(2);
  if (!file) {
    console.error("usage: node scripts/summarize-tests.mjs <results.trx>");
    process.exit(64);
  }
  try {
    main(file, process.env);
  } catch (error) {
    // The tests have their own result. A summary that cannot be written must not turn a green job red.
    console.log(`::warning::ERR_TEST_SUMMARY: the summary of the tests was not written: ${error.message.split("\n")[0]}`);
  }
}
