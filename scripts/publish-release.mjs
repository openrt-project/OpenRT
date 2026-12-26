// Publishes the release that the current commit describes. The workflow "Release" runs it; it needs the GitHub command line tool.
// usage: node scripts/publish-release.mjs plan               says whether this commit still has a release to publish
//        node scripts/publish-release.mjs publish <folder>   publishes it with the downloads in the folder
// To publish, APPLE_MAC_RESULT says how the job that opens the Apple download ended: "success" or "skipped". MAC_RESULT says
// the same of the job that opens the Intel Mac download; after "skipped" the release has no Mac download.
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

import { parseVersion } from "./check-repo-governance.mjs";
import { releasedVersions } from "./prepare-release.mjs";
import { DOWNLOADS, downloadsFor, releasePage } from "./release-notes.mjs";

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

/**
 * The names of the files whose lines no release has in CHANGELOG.md yet. It reads changelog.d/ itself, because a release
 * branch can have older forms of the other scripts.
 */
export function waitingChangelogFiles(root = ROOT) {
  const folder = path.join(root, "changelog.d");
  if (!fs.existsSync(folder)) return [];
  return fs.readdirSync(folder).filter((name) => name !== "README.md" && !name.startsWith(".")).sort();
}

/**
 * What to do for a commit with this version. `releases` are those on GitHub; drafts are among them only when the token may write.
 * `tagCommit` is the commit that the tag of the version already points to, or null. `written` is the newest release in the changelog.
 * `waiting` are the files of changelog.d/ in this commit.
 */
export function plan({ version, commit, releases, tagCommit, written, waiting = [] }) {
  const parsed = parseVersion(version);
  if (!parsed) throw new Error(`ERR_RELEASE_VERSION: "${version}" is no version of this repository`);
  const isPublished = (other) => releases.some((release) => release.tag_name === `v${other}` && !release.draft);
  if (parsed.isDevelopment) {
    return { publish: false, reason: `${version} is a build between two releases`, forgotten: written && !isPublished(written) ? written : null };
  }
  if (isPublished(version)) return { publish: false, reason: `${version} is already published` };
  // A change that was merged beside the release request has its line in a file, and the page would not have it.
  if (waiting.length > 0) {
    // A name is escaped, so that a line break in it cannot start a workflow command in the log.
    const names = waiting.map((name) => JSON.stringify(name).slice(1, -1)).join(", ");
    throw new Error(`ERR_RELEASE_LINES_WAITING: the page of ${version} would lack ${names} of changelog.d/; move the lines into its section of CHANGELOG.md and delete the files`);
  }
  // A tag is never moved. Without this check the release would quietly be about the older commit.
  const tag = `v${version}`;
  if (tagCommit && tagCommit !== commit) throw new Error(`ERR_RELEASE_TAG_TAKEN: the tag ${tag} belongs to the commit ${tagCommit}`);
  return { publish: true, reason: `${version} is not published yet`, version, tag };
}

/**
 * Whether the Apple download was opened, from the result of the job that does it. Only a job that passed or one that was
 * skipped lets a release go on; anything else, also no result at all, does not.
 */
export function appleWasOpened(result) {
  if (result === "success") return true;
  if (result === "skipped") return false;
  throw new Error(`ERR_RELEASE_APPLE_MAC: the job that opens the Apple download has to have passed or been skipped; its result is "${result ?? ""}"`);
}

/**
 * Whether the release has the Mac downloads, from the result of the job that opens the Intel one: it passed, or the Mac jobs
 * are switched off and it was skipped. Anything else, also no result at all, stops the release.
 */
export function macIsIncluded(result) {
  if (result === "success") return true;
  if (result === "skipped") return false;
  throw new Error(`ERR_RELEASE_MAC: the job that opens the Intel Mac download has to have passed or been skipped; its result is "${result ?? ""}"`);
}

/** Refuses a folder that lacks a download or holds something else, so that nothing incomplete or unknown is published. */
export function checkFolder(names, expected = DOWNLOADS.map(({ file }) => file)) {
  const missing = expected.filter((name) => !names.includes(name));
  const unknown = names.filter((name) => !expected.includes(name));
  if (missing.length > 0 || unknown.length > 0) {
    throw new Error(`ERR_RELEASE_DOWNLOADS: missing: ${missing.join(", ") || "none"}; not expected: ${unknown.join(", ") || "none"}`);
  }
}

/** Refuses a draft on GitHub whose files are not the ones on this computer. */
export function checkUploads(local, uploaded) {
  const sizes = new Map(uploaded.map(({ name, size, state }) => [name, state === "uploaded" ? size : -1]));
  const wrong = local.filter(({ name, size }) => sizes.get(name) !== size).map(({ name }) => name);
  if (wrong.length > 0 || uploaded.length !== local.length) {
    throw new Error(`ERR_RELEASE_UPLOAD: not uploaded completely: ${wrong.join(", ") || `${uploaded.length} files instead of ${local.length}`}`);
  }
}

/**
 * Publishes in an order that shows players nothing until everything is there: a draft, its files, a look at what arrived, and
 * one last call that makes the tag and shows the release. `github` is what connectTo returns.
 */
export function publish({ next, commit, page, files, github }) {
  // A run that stopped halfway leaves a draft, which only maintainers see. One that a person wrote is theirs to publish or delete.
  for (const draft of github.releases().filter((release) => release.draft && release.tag_name === next.tag)) {
    if (draft.author?.login !== "github-actions[bot]") {
      throw new Error(`ERR_RELEASE_DRAFT: ${draft.author?.login ?? "somebody"} has a draft for ${next.tag}; delete it first`);
    }
    github.remove(draft);
  }
  const prerelease = next.version.includes("-");
  const draft = github.create({
    tag_name: next.tag, target_commitish: commit, name: `OpenRT ${next.version}`, body: page, draft: true, prerelease,
  });
  for (const file of files) github.upload(draft, file);
  checkUploads(files, github.uploaded(draft));
  return github.change(draft, { draft: false, prerelease, make_latest: prerelease ? "false" : "true" });
}

// The list of releases grows with every one of them.
const MAX_OUTPUT = 64 * 1024 * 1024;
const run = (tool, args, input) =>
  execFileSync(tool, args, { cwd: ROOT, encoding: "utf8", input, stdio: [input === undefined ? "ignore" : "pipe", "pipe", "inherit"], maxBuffer: MAX_OUTPUT }).trim();

/** The calls on the Releases page of the repository that publishing needs. */
export function connectTo(repository) {
  const releases = `repos/${repository}/releases`;
  const call = (method, address, body) => JSON.parse(run("gh", ["api", "--method", method, address, "--input", "-"], JSON.stringify(body)));
  return {
    releases: () => JSON.parse(run("gh", ["api", "--paginate", "--slurp", `${releases}?per_page=100`])).flat(),
    remove: ({ id }) => run("gh", ["api", "--method", "DELETE", `${releases}/${id}`]),
    create: (body) => call("POST", releases, body),
    change: ({ id }, body) => call("PATCH", `${releases}/${id}`, body),
    upload({ upload_url: address }, { name, place }) {
      const target = `${address.replace(/\{.*$/, "")}?name=${encodeURIComponent(name)}`;
      run("gh", ["api", "--method", "POST", "--header", "Content-Type: application/octet-stream", target, "--input", place]);
    },
    uploaded: ({ id }) => JSON.parse(run("gh", ["api", `${releases}/${id}/assets?per_page=100`])),
  };
}

function currentPlan(github, commit) {
  const version = fs.readFileSync(path.join(ROOT, "OpenRT", "OpenRT.csproj"), "utf8").match(/<Version>([^<]+)<\/Version>/)?.[1] ?? "";
  const tagged = run("git", ["ls-remote", "origin", `refs/tags/v${version}`, `refs/tags/v${version}^{}`]).split("\n").filter(Boolean);
  return plan({
    version,
    commit,
    releases: github.releases(),
    // An annotated tag is listed twice; the second line names its commit.
    tagCommit: tagged.at(-1)?.split(/\s/)[0] ?? null,
    written: releasedVersions(readChangelog())[0],
    waiting: waitingChangelogFiles(),
  });
}

const readChangelog = () => fs.readFileSync(path.join(ROOT, "CHANGELOG.md"), "utf8");

/** One run of this script. The last argument is what it asks its surroundings for, so that a test can stand in for them. */
export function main(what, folder, repository, {
  github = connectTo(repository),
  head = () => run("git", ["rev-parse", "HEAD"]),
  find = currentPlan,
  changelog = readChangelog,
  env = process.env,
} = {}) {
  const commit = head();
  const next = find(github, commit);
  console.log(`[INFO] ${next.publish ? "publish" : "nothing to publish"}: ${next.reason}`);
  if (what === "plan") {
    if (next.forgotten) console.log(`::warning::CHANGELOG.md has ${next.forgotten}, but it is not on the Releases page. Unless its "Release" run is still going, see "Releasing" in CONTRIBUTING.md.`);
    if (env.GITHUB_OUTPUT) fs.appendFileSync(env.GITHUB_OUTPUT, `publish=${next.publish}\nversion=${next.version ?? ""}\n`);
    return;
  }
  if (!next.publish) return;

  const appleOpened = appleWasOpened(env.APPLE_MAC_RESULT);
  const expected = downloadsFor(macIsIncluded(env.MAC_RESULT)).map(({ file }) => file);
  const names = fs.readdirSync(folder).sort();
  checkFolder(names, expected);
  const files = names.map((name) => ({ name, place: path.resolve(folder, name), size: fs.statSync(path.join(folder, name)).size }));
  const page = releasePage({ version: next.version, changelog: changelog(), repository, appleOpened, files: names });
  console.log(`[SUCCESS] published ${next.version}: ${publish({ next, commit, page, files, github }).html_url}`);
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const [what, folder] = process.argv.slice(2);
  const repository = process.env.GITHUB_REPOSITORY;
  if (!repository || !(what === "plan" || (what === "publish" && folder))) {
    console.error("usage: GITHUB_REPOSITORY=<owner>/<name> node scripts/publish-release.mjs plan | publish <folder>");
    process.exit(64);
  }
  try {
    main(what, folder, repository);
  } catch (error) {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  }
}
