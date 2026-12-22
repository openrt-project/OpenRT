import { createRequire } from "node:module";

const requireFromRoot = createRequire(new URL("./package.json", import.meta.url));
const conventionalConfig = requireFromRoot.resolve("@commitlint/config-conventional");

export default {
  extends: [conventionalConfig],
  defaultIgnores: true,
  rules: {
    "header-max-length": [2, "always", 50],
    "type-enum": [
      2,
      "always",
      ["feat", "fix", "refactor", "style", "docs", "test", "chore", "perf", "ci"],
    ],
    "scope-case": [2, "always", "lower-case"],
    "subject-case": [2, "always", "lower-case"],
    "subject-empty": [2, "never"],
    "subject-full-stop": [2, "never", "."],
  },
};
