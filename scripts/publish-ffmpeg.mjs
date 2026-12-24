// Publishes the FFmpeg libraries of native/ffmpeg as one permanent entry on the Releases page. The workflow "FFmpeg" runs it;
// it needs the GitHub command line tool.
// usage: node scripts/publish-ffmpeg.mjs check              stops when the entry is there already, before anything is built
//        node scripts/publish-ffmpeg.mjs publish <folder>   the folder holds the six archives, FFmpeg's source with its
//        signature and the build scripts, as native/ffmpeg/build.sh makes them
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

import { checkUploads, connectTo } from "./publish-release.mjs";

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
export const TARGETS = ["win-x64", "win-arm64", "linux-x64", "linux-arm64", "osx-arm64", "osx-x64"];
export const SUMS = "SHA256SUMS";

/** The NAME=value lines of native/ffmpeg/release.conf. */
export function readSettings(text) {
  return Object.fromEntries([...text.matchAll(/^([A-Z][A-Z0-9_]*)=(.*)$/gm)].map(([, name, value]) => [name, value.trim()]));
}

/** The tag of the entry. A second build of one version gets a number, because a published entry is never changed. */
export function tagOf({ FFMPEG_VERSION: version, FFMPEG_BUILD: build }) {
  if (!/^\d+\.\d+(\.\d+)?$/.test(version ?? "") || !/^[1-9]\d*$/.test(build ?? "")) {
    throw new Error(`ERR_FFMPEG_VERSION: release.conf names version "${version}", build "${build}"`);
  }
  return build === "1" ? `ffmpeg-${version}` : `ffmpeg-${version}-${build}`;
}

/** The files the entry holds beside SHA256SUMS. */
export function filesOfEntry(version) {
  return [
    ...TARGETS.map((target) => `ffmpeg-${version}-${target}.tar.gz`),
    `ffmpeg-${version}.tar.xz`,
    `ffmpeg-${version}.tar.xz.asc`,
    `ffmpeg-${version}-build-scripts.tar.gz`,
  ];
}

/** Refuses a folder that lacks a file or holds something else, so that nothing incomplete or unknown is published. */
export function checkFolder(names, version) {
  const expected = filesOfEntry(version);
  const missing = expected.filter((name) => !names.includes(name));
  const unknown = names.filter((name) => !expected.includes(name) && name !== SUMS);
  if (missing.length > 0 || unknown.length > 0) {
    throw new Error(`ERR_FFMPEG_FILES: missing: ${missing.join(", ") || "none"}; not expected: ${unknown.join(", ") || "none"}`);
  }
}

/** The text of SHA256SUMS, in the form that "sha256sum -c" reads. `files` are [name, content] pairs. */
export function sha256Sums(files) {
  return files.map(([name, content]) => `${createHash("sha256").update(content).digest("hex")}  ${name}\n`).join("");
}

/** What the entry says about itself. */
export function entryText({ settings, repository, commit }) {
  const version = settings.FFMPEG_VERSION;
  const source = `https://github.com/${repository}/tree/${commit}/native/ffmpeg`;
  return [
    `FFmpeg ${version} as OpenRT uses it to read the background videos of songs: the libraries avcodec, avformat, avutil and`,
    "swscale, built to read a few video formats and nothing else. They open no files or addresses on their own.",
    "",
    "**This is not a release of the game.** Players need nothing from this page.",
    "",
    "| System | File |",
    "| :--- | :--- |",
    ...TARGETS.map((target) => `| \`${target}\` | \`ffmpeg-${version}-${target}.tar.gz\` |`),
    "",
    `Windows 11 (10 may work), Linux with glibc ${settings.GLIBC_MAX} or newer, macOS ${settings.MACOS_MIN} or newer.`,
    "",
    "## License and source",
    "",
    "This software uses libraries from the [FFmpeg](https://ffmpeg.org) project under the",
    "[LGPL, version 2.1](https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html) or later; each archive holds its text.",
    "FFmpeg is a trademark of Fabrice Bellard, originator of the FFmpeg project.",
    "",
    `- \`ffmpeg-${version}.tar.xz\` is FFmpeg's source exactly as FFmpeg publishes it, with its signature`,
    `  \`ffmpeg-${version}.tar.xz.asc\`. Nothing in it is changed.`,
    `- \`ffmpeg-${version}-build-scripts.tar.gz\` holds the scripts that build the files ([the same in the repository](${source})).`,
    "  Their README.md says how to build the libraries yourself.",
    `- \`${SUMS}\` lists the SHA-256 of every file.`,
    "",
  ].join("\n");
}

/** Stops when the entry is there already, or its tag belongs to another commit. An entry is never changed. */
export function checkFree({ tag, commit, releases, tagCommit }) {
  if (releases.some((release) => release.tag_name === tag && !release.draft)) {
    throw new Error(`ERR_FFMPEG_ENTRY_EXISTS: ${tag} is published already; raise FFMPEG_BUILD in native/ffmpeg/release.conf`);
  }
  if (tagCommit && tagCommit !== commit) throw new Error(`ERR_RELEASE_TAG_TAKEN: the tag ${tag} belongs to the commit ${tagCommit}`);
}

/**
 * Publishes in an order that shows nobody anything until everything is there: a draft, its files, a look at what arrived, and
 * one last call that makes the tag and shows the entry. `github` is what connectTo returns.
 */
export function publish({ tag, commit, title, text, files, github }) {
  // A run that stopped halfway leaves a draft, which only maintainers see. One that a person wrote is theirs to publish or delete.
  for (const draft of github.releases().filter((release) => release.draft && release.tag_name === tag)) {
    if (draft.author?.login !== "github-actions[bot]") {
      throw new Error(`ERR_RELEASE_DRAFT: ${draft.author?.login ?? "somebody"} has a draft for ${tag}; delete it first`);
    }
    github.remove(draft);
  }
  // A pre-release that is never the latest one, so that the game's newest release stays the one players are shown.
  const shown = { prerelease: true, make_latest: "false" };
  const draft = github.create({ tag_name: tag, target_commitish: commit, name: title, body: text, draft: true, ...shown });
  for (const file of files) github.upload(draft, file);
  checkUploads(files, github.uploaded(draft));
  return github.change(draft, { draft: false, ...shown });
}

const git = (...args) => execFileSync("git", args, { cwd: ROOT, encoding: "utf8" }).trim();

function main(what, folder, repository) {
  const settings = readSettings(fs.readFileSync(path.join(ROOT, "native", "ffmpeg", "release.conf"), "utf8"));
  const tag = tagOf(settings);
  const version = settings.FFMPEG_VERSION;
  const commit = git("rev-parse", "HEAD");
  const github = connectTo(repository);
  const tagged = git("ls-remote", "origin", `refs/tags/${tag}`, `refs/tags/${tag}^{}`).split("\n").filter(Boolean);
  // An annotated tag is listed twice; the second line names its commit.
  checkFree({ tag, commit, releases: github.releases(), tagCommit: tagged.at(-1)?.split(/\s/)[0] ?? null });
  if (what === "check") {
    console.log(`[INFO] ${tag} is not published yet`);
    return;
  }

  checkFolder(fs.readdirSync(folder), version);
  const names = filesOfEntry(version);
  fs.writeFileSync(path.join(folder, SUMS), sha256Sums(names.map((name) => [name, fs.readFileSync(path.join(folder, name))])));
  const files = [...names, SUMS].map((name) => ({ name, place: path.resolve(folder, name), size: fs.statSync(path.join(folder, name)).size }));
  const title = `FFmpeg ${version} libraries${settings.FFMPEG_BUILD === "1" ? "" : `, build ${settings.FFMPEG_BUILD}`}`;
  const entry = publish({ tag, commit, title, text: entryText({ settings, repository, commit }), files, github });
  console.log(`[SUCCESS] published ${tag}: ${entry.html_url}`);
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const [what, folder] = process.argv.slice(2);
  const repository = process.env.GITHUB_REPOSITORY;
  if (!repository || !(what === "check" || (what === "publish" && folder))) {
    console.error("usage: GITHUB_REPOSITORY=<owner>/<name> node scripts/publish-ffmpeg.mjs check | publish <folder>");
    process.exit(64);
  }
  try {
    main(what, folder, repository);
  } catch (error) {
    console.error(`[ERROR] ${error.message}`);
    process.exit(1);
  }
}
