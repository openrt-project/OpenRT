// Deletes the downloads that the current workflow run stored to hand them from job to job. Pictures and logs stay.
// usage: node scripts/delete-run-downloads.mjs   (inside a workflow, with a token that may write to actions)
import { execFileSync } from "node:child_process";
import path from "node:path";
import { pathToFileURL } from "node:url";

/** The stored files of a run that hold downloads, by the names that downloads.yml gives them. */
export const downloadsAmong = (artifacts) => artifacts.filter(({ name, expired }) => name.startsWith("download-") && !expired);

function main({ GITHUB_REPOSITORY: repository, GITHUB_RUN_ID: run }) {
  if (!repository || !run) throw new Error("ERR_TIDY_UP_OUTSIDE_A_RUN: this only works inside a workflow run");
  const api = (...args) => execFileSync("gh", ["api", ...args], { encoding: "utf8", stdio: ["ignore", "pipe", "inherit"] });
  const { artifacts } = JSON.parse(api(`repos/${repository}/actions/runs/${run}/artifacts?per_page=100`));
  for (const { id, name, size_in_bytes: size } of downloadsAmong(artifacts)) {
    api("--method", "DELETE", `repos/${repository}/actions/artifacts/${id}`);
    console.log(`[INFO] deleted ${name}, ${Math.round(size / 1024 / 1024)} MB`);
  }
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  try {
    main(process.env);
  } catch (error) {
    // Nothing is wrong with the downloads themselves, and a pull request from a fork may not delete anything.
    console.log(`::warning::The downloads of this run were not deleted: ${error.message.split("\n")[0]}`);
  }
}
