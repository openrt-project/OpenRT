import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

import {
  checkVersionPages,
  compareDatedVersions,
  nextVersion,
  numberForm,
  parseDatedVersion,
  parseVersionPage,
  readConstant,
} from "./check-version-pages.mjs";

// A hook or "git rebase --exec" starts its processes with variables that name its repository and override cwd. Cleared here,
// before any test starts git, they cannot lead these tests out of a temporary repository.
for (const name of execFileSync("git", ["rev-parse", "--local-env-vars"], { encoding: "utf8" }).split(/\s+/).filter(Boolean)) {
  delete process.env[name];
}

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

const NOW = new Date("2027-03-01T12:00:00Z");
const PAGE = "docs/versions/tea-rules.md";
const CODE = "Shop/TeaRules.cs";

const folderOf = (version, thing = "tea-rules") => `OpenRT.Tests/Fixtures/Versions/${thing}/${version}`;
const entry = (version, changes = {}) => {
  const lines = {
    Changed: "tea may steep for four minutes.",
    Why: "three were too few for black tea.",
    Features: "none",
    "Old data": "written cups keep their rules.",
    Examples: `${folderOf(version)}/`,
    Change: "#12",
    ...changes,
  };
  return `## ${version}\n${Object.entries(lines).filter(([, value]) => value !== null).map(([label, value]) => `- ${label}: ${value}\n`).join("")}`;
};
const page = (...entries) => `# Rules for tea\n\nHow long tea steeps.\n\nIn code: \`${CODE}\`, \`Version\`\n\n${entries.join("\n")}`;
const constant = (value) => `namespace Shop\n{\n    public const ${typeof value === "number" ? "int" : "string"} Version = ${JSON.stringify(value)};\n}\n`;

/** Files of a page with these versions, newest first, of which the first is the one in the program. */
const filesFor = (...versions) => ({
  [PAGE]: page(...versions.map((version) => entry(version))),
  [CODE]: constant(versions[0]),
  ...Object.fromEntries(versions.map((version) => [`${folderOf(version)}/cup.json`, `{"version": "${version}"}\n`])),
});

/** Runs a test in a temporary folder with these files. */
function inFolder(files, run) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "openrt-version-pages-"));
  const write = (more) => {
    for (const [name, text] of Object.entries(more)) {
      fs.mkdirSync(path.dirname(path.join(root, name)), { recursive: true });
      fs.writeFileSync(path.join(root, name), text);
    }
  };
  try {
    write(files);
    return run({ root, write, check: (env = {}, now = NOW) => checkVersionPages({ cwd: root, env, now }).findings });
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
}

/** The same in a repository that has the files on main, on a branch that was cut from it. */
function inBranch(files, run) {
  return inFolder(files, (folder) => {
    const git = (...args) => execFileSync("git", args, { cwd: folder.root, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
    const commit = (message) => {
      git("add", "--all");
      git("commit", "--allow-empty", "-m", message);
      return git("rev-parse", "HEAD").trim();
    };
    git("init", "-b", "main");
    git("config", "user.name", "Test Engineer");
    git("config", "user.email", "engineer@example.com");
    const base = commit("chore(repo): seed the repository");
    git("update-ref", "refs/remotes/origin/main", base);
    git("checkout", "-b", "feat/longer-tea");
    return run({ ...folder, git, commit, base });
  });
}

const codes = (findings) => findings.map(({ code }) => code);
function oneFinding(findings, code, expected) {
  assert.deepEqual(codes(findings), [code], JSON.stringify(findings, null, 2));
  assert.match(findings[0].message, expected);
}

describe("a dated version", () => {
  it("is a date that exists, with a number from 2 on for another one that day", () => {
    assert.deepEqual(parseDatedVersion("2027-02-03"), { date: "2027-02-03", revision: 1 });
    assert.deepEqual(parseDatedVersion("2028-02-29.12"), { date: "2028-02-29", revision: 12 });
    for (const text of [
      "2027-02-29", "2027-13-01", "2027-2-3", "20270203", "2027-02-03.1", "2027-02-03.0", "2027-02-03.02", "2027-02-03.", "2027-02-03\n",
      "v2027-02-03", "draft", "1.0", "",
    ]) assert.equal(parseDatedVersion(text), null, JSON.stringify(text));
  });

  it("is compared by its numbers, not as text", () => {
    const compare = (a, b) => Math.sign(compareDatedVersions(parseDatedVersion(a), parseDatedVersion(b)));
    assert.equal(compare("2027-02-03.10", "2027-02-03.2"), 1);
    assert.equal(compare("2027-02-03", "2027-02-03.2"), -1);
    assert.equal(compare("2027-02-04", "2027-02-03.9"), 1);
    assert.equal(compare("2027-02-03", "2027-02-03"), 0);
  });

  it("has a form for a store that takes only a number", () => {
    assert.equal(numberForm(parseDatedVersion("2027-02-03")), 2027020301);
    assert.equal(numberForm(parseDatedVersion("2027-02-03.12")), 2027020312);
    assert.equal(numberForm(parseDatedVersion("2027-02-03.100")), null);
  });

  it("is the next free one of today, in UTC", () => {
    const { entries } = parseVersionPage("tea-rules.md", page(entry("2027-03-01.2"), entry("2027-03-01"), entry("2027-02-03")));
    assert.equal(nextVersion(entries, NOW), "2027-03-01.3");
    assert.equal(nextVersion(entries.slice(1), NOW), "2027-03-01.2");
    assert.equal(nextVersion(entries, new Date("2027-03-01T22:00:00-04:00")), "2027-03-02");
  });
});

describe("the folder of the pages", () => {
  it("may be missing or hold only its README", () => {
    inFolder({}, ({ check }) => assert.deepEqual(check(), []));
    inBranch({ "docs/versions/README.md": "## About these pages\n" }, ({ check, base }) => {
      assert.deepEqual(check(), []);
      assert.deepEqual(check({ GITHUB_EVENT_NAME: "push", BASE_SHA: base }), []);
    });
  });

  it("holds pages named after their thing, and nothing else", () => {
    inFolder(filesFor("2027-02-03"), ({ check, write }) => {
      assert.deepEqual(check(), []);
      write({ "docs/versions/Tea Rules.md": page(entry("2027-02-03")) });
      oneFinding(check(), "ERR_GOV_VERSION_PAGE_INVALID", /"docs\/versions\/Tea Rules\.md" is not a valid page/);
    });
    inFolder({ "docs/versions/tea/rules.md": "" }, ({ check }) => oneFinding(check(), "ERR_GOV_VERSION_PAGE_INVALID", /"docs\/versions\/tea" is not a valid page/));
  });
});

describe("the page that docs/versions/README.md shows", () => {
  it("has the form the check asks for", () => {
    const readme = fs.readFileSync(path.join(repoRoot, "docs/versions/README.md"), "utf8").replace(/\r\n/g, "\n");
    const shown = parseVersionPage("tea-rules.md", readme.match(/```markdown\n([\s\S]*?)```/)[1]);
    assert.deepEqual(shown.findings, []);
    assert.deepEqual(shown.entries.map(({ name }) => name), ["2027-02-03"]);
  });
});

describe("the form of a page", () => {
  const invalid = (text, expected) =>
    inFolder({ ...filesFor("2027-02-03"), [PAGE]: text }, ({ check }) => oneFinding(check(), "ERR_GOV_VERSION_PAGE_INVALID", expected));

  it("passes with blank lines, CRLF, a text above the entries, and one feature or more", () => {
    const text = page(entry("2027-02-03", { Features: "tea.milk, tea.sugar-cubes", Change: "#12, #13" })).replace("- Changed:", "\n- Changed:");
    for (const written of [text, text.replaceAll("\n", "\r\n")]) {
      inFolder({ ...filesFor("2027-02-03"), [PAGE]: written }, ({ check }) => assert.deepEqual(check(), []));
    }
  });

  it("passes with a colon, a link and a code span in a line, and a link alone", () => {
    const Changed = "tea: `Steep()` takes [four minutes](https://example.com/tea#four), not `<three>`.";
    const text = page(entry("2027-02-03", { Changed, Why: "<https://example.com/why>" }));
    inFolder({ ...filesFor("2027-02-03"), [PAGE]: text }, ({ check }) => assert.deepEqual(check(), []));
  });

  it("needs one line that says where the version is in the program", () => {
    const line = `In code: \`${CODE}\`, \`Version\`\n`;
    const text = page(entry("2027-02-03"));
    for (const broken of [
      text.replace(line, ""), text.replace(line, line + line), text.replace(line, `In code: ${CODE}\n`), text.replace(CODE, `../${CODE}`),
      text.replace(line, "") + line.trimEnd(),
    ]) {
      inFolder({ ...filesFor("2027-02-03"), [PAGE]: broken }, ({ check }) => {
        assert.ok(check().some(({ code, message }) => code === "ERR_GOV_VERSION_PAGE_INVALID" && /says where the version is/.test(message)), broken);
      });
    }
  });

  it("needs an entry, and a heading that is a version", () => {
    invalid(page(), /has no entry/);
    for (const heading of ["2027-02-30", "2027-02-03.1", "1.0", "Draft", "draft_tea", "[2027-02-03]"]) {
      invalid(page(entry("2027-02-03").replace("## 2027-02-03", `## ${heading}`)), /is not a valid version/);
    }
  });

  it("needs the six lines of an entry, in their order, with text", () => {
    for (const label of ["Changed", "Why", "Features", "Old data", "Examples", "Change"]) {
      invalid(page(entry("2027-02-03", { [label]: null })), new RegExp(`expected "- ${label}: ", but`));
      invalid(page(entry("2027-02-03", { [label]: "" })), new RegExp(`"- ${label}:" is empty or still holds a placeholder`));
      invalid(page(entry("2027-02-03", { [label]: "<fill this in>" })), new RegExp(`"- ${label}:" is empty or still holds a placeholder`));
    }
    invalid(page(entry("2027-02-03").replace("- Why: ", "- Because: ")), /tea-rules\.md:9 expected "- Why: ", but there is "- Because: /);
    invalid(page(entry("2027-02-03").replace("- Why: ", "Why: ")), /expected "- Why: ", but there is "Why: /);
    invalid(page(entry("2027-02-03").replace("minutes.\n", "minutes.\nAnd more.\n")), /there is "And more\."/);
    invalid(page(`${entry("2027-02-03")}Something else.\n`), /nothing after the last line of the entry, but there is "Something else\."/);
    invalid(page(`## 2027-02-03\n`), /expected "- Changed: ", but the entry ends/);
  });

  it("needs features with a full name, each given once", () => {
    for (const Features of ["milk", "Tea.Milk", "None", "tea.milk and tea.sugar", "tea.milk,"]) {
      invalid(page(entry("2027-02-03", { Features })), /is not a valid feature name/);
    }
    const twice = (first, second) => ({
      ...filesFor("2027-02-04", "2027-02-03"),
      [PAGE]: page(entry("2027-02-04", { Features: first }), entry("2027-02-03", { Features: second })),
    });
    inFolder(twice("tea.milk", "tea.sugar"), ({ check }) => assert.deepEqual(check(), []));
    inFolder(twice("tea.milk", "tea.milk"), ({ check }) => oneFinding(check(), "ERR_GOV_VERSION_PAGE_INVALID", /the feature "tea\.milk", which .*tea-rules\.md:7 names already/));
  });

  it("needs a constant and a folder of examples that no other page names", () => {
    const other = (more) => ({ "docs/versions/coffee-rules.md": page(entry("2027-02-03", more)) });
    const coffee = { Examples: `${folderOf("2027-02-03", "coffee-rules")}/` };
    const files = { ...filesFor("2027-02-03"), "Shop/CoffeeRules.cs": constant("2027-02-03"), [`${folderOf("2027-02-03", "coffee-rules")}/cup.json`]: "{}\n" };
    const ownConstant = (pages) => Object.fromEntries(Object.entries(pages).map(([name, text]) => [name, text.replace(CODE, "Shop/CoffeeRules.cs")]));
    inFolder({ ...files, ...ownConstant(other(coffee)) }, ({ check }) => assert.deepEqual(check(), []));
    inFolder({ ...files, ...other(coffee) }, ({ check }) => oneFinding(check(), "ERR_GOV_VERSION_PAGE_INVALID", /the constant "Shop\/TeaRules\.cs, Version", which .* names already/));
    inFolder({ ...files, ...ownConstant(other({})) }, ({ check }) => oneFinding(check(), "ERR_GOV_VERSION_PAGE_INVALID", /the examples "OpenRT.*2027-02-03", which .* names already/));

    // Names that differ only behind the place where a message cuts them.
    const deep = `Shop/${"Shelves".repeat(12)}`;
    const far = (name) => constant("2027-02-03").replace("Version", name);
    const named = (name) => page(entry("2027-02-03", name === "Tea" ? {} : coffee)).replace(CODE, `${deep}/Rules.cs`).replace("`Version`", `\`${name}\``);
    inFolder(
      { ...files, [PAGE]: named("Tea"), "docs/versions/coffee-rules.md": named("Coffee"), [`${deep}/Rules.cs`]: `${far("Tea")}\n${far("Coffee")}` },
      ({ check }) => assert.deepEqual(check(), []),
    );
  });

  it("needs the number of an issue or a pull request", () => {
    for (const Change of ["12", "#012", "the big one", "#12 #13"]) invalid(page(entry("2027-02-03", { Change })), /names the issue or the pull request/);
  });

  it("cannot put a line break of a page into the message", () => {
    const findings = inFolder({ ...filesFor("2027-02-03"), [PAGE]: page(entry("2027-02-03").replace("- Why: ", "\r::error::")) }, ({ check }) => check());
    assert.match(findings[0].message, /::error::/);
    assert.doesNotMatch(findings[0].message, /[\r\n]/);
  });
});

describe("the order of the entries", () => {
  it("falls from top to bottom", () => {
    inFolder(filesFor("2027-02-03.10", "2027-02-03.2", "2027-02-03", "2026-12-31"), ({ check }) => assert.deepEqual(check(), []));
    for (const versions of [["2027-02-03", "2027-02-04"], ["2027-02-03.2", "2027-02-03.10"], ["2027-02-03", "2027-02-03.2"]]) {
      inFolder(filesFor(...versions), ({ check }) => oneFinding(check(), "ERR_GOV_VERSION_PAGE_ORDER", /is not newer than .* next free version, 2027-03-01\./));
    }
    inFolder(filesFor("2027-02-03", "2027-02-03"), ({ check }) => oneFinding(check(), "ERR_GOV_VERSION_PAGE_ORDER", /each stands there once/));
  });

  it("has no date in the future, by UTC", () => {
    inFolder(filesFor("2027-03-02"), ({ check }) => {
      oneFinding(check(), "ERR_GOV_VERSION_PAGE_ORDER", /in the future.*in UTC, where today is 2027-03-01/);
      assert.deepEqual(check({}, new Date("2027-03-01T22:00:00-04:00")), []);
    });
  });

  it("has a draft only at the top", () => {
    inFolder(filesFor("draft-hotter-tea", "2027-02-03"), ({ check }) => assert.deepEqual(check(), []));
    inFolder(filesFor("2027-02-03", "draft"), ({ check }) => oneFinding(check(), "ERR_GOV_VERSION_PAGE_ORDER", /one draft at most, at the top/));
  });
});

describe("the version in the program", () => {
  const withCode = (version, source, run) => inFolder({ ...filesFor(version), [CODE]: source }, ({ check }) => run(check()));

  it("is the newest of the page, alone or after the name of the thing", () => {
    for (const version of ["2027-02-03", "2027-02-03.2", "draft", "draft-hotter-tea"]) {
      for (const value of [version, `tea-rules ${version}`]) withCode(version, constant(value), (findings) => assert.deepEqual(findings, [], value));
    }
    for (const value of ["2027-02-02", "draft", "2027-02-03.2", "coffee-rules 2027-02-03", "tea-rules  2027-02-03", ""]) {
      withCode("2027-02-03", constant(value), (findings) => oneFinding(findings, "ERR_GOV_VERSION_PAGE_CODE_MISMATCH", /the newest version is 2027-02-03, but Version in Shop\/TeaRules\.cs is/));
    }
    withCode("draft", constant("draft-hotter-tea"), (findings) => oneFinding(findings, "ERR_GOV_VERSION_PAGE_CODE_MISMATCH", /the newest version is draft,/));
  });

  it("is a number in a store that takes nothing else, and -1 for a draft", () => {
    for (const [version, value] of [["2027-02-03", 2027020301], ["2027-02-03.12", 2027020312], ["draft", -1], ["draft-hotter-tea", -1]]) {
      withCode(version, constant(value), (findings) => assert.deepEqual(findings, [], version));
    }
    for (const [version, value] of [["2027-02-03", 20270203], ["2027-02-03", -1], ["2027-02-03.2", 2027020301], ["draft", 2027020301], ["draft", 0]]) {
      withCode(version, constant(value), (findings) => oneFinding(findings, "ERR_GOV_VERSION_PAGE_CODE_MISMATCH", /as a number, but Version in/));
    }
    withCode("2027-02-03.100", constant(202702030), (findings) => oneFinding(findings, "ERR_GOV_VERSION_PAGE_CODE_MISMATCH", /room for 99 versions a day/));
  });

  it("is one constant with the value written out", () => {
    assert.equal(readConstant("    internal const long Version = 2027_02_03_01L;", "Version"), null);
    assert.equal(readConstant("    internal const long Version = 2027_02_03_01;", "Version"), 2027020301);
    assert.equal(readConstant('const string Version =\n    "2027-02-03";', "Version"), "2027-02-03");
    assert.equal(readConstant('public const string OldVersion = "1"; // const string Version = "2";', "Version"), null);

    const missing = /must define exactly one literal const named Version, .* or, as a number, 2027020301\. If the thing left the program/;
    for (const source of ["", '// public const string Version = "2027-02-03";\n', "public const string Version = Other;\n", constant("2027-02-03").repeat(2)]) {
      withCode("2027-02-03", source, (findings) => oneFinding(findings, "ERR_GOV_VERSION_PAGE_CODE_MISMATCH", missing));
    }
  });

  it("is in a file that exists", () => {
    inFolder({ ...filesFor("2027-02-03"), [PAGE]: page(entry("2027-02-03")).replace(CODE, "Shop/Tea.cs") }, ({ check }) =>
      oneFinding(check(), "ERR_GOV_VERSION_PAGE_CODE_MISMATCH", /there is no file Shop\/Tea\.cs\..* If the thing left the program/));
  });
});

describe("a thing that left the program", () => {
  const retired = (line) => page(entry("2027-02-03")).replace(/^In code:.*$/m, line);
  const withLine = (line, run) => {
    const files = { ...filesFor("2027-02-03"), [PAGE]: retired(line) };
    delete files[CODE];
    inBranch(files, ({ check }) => run(check()));
  };

  it("keeps its page, which says since when", () => {
    withLine("No longer in code since 2027-05-01.", (findings) => assert.deepEqual(findings, []));
    for (const line of ["No longer in code.", "No longer in code since 2027-02-30.", "No longer in code since May.", `No longer in code since 2027-05-01.\nIn code: \`${CODE}\`, \`Version\``]) {
      withLine(line, (findings) => oneFinding(findings, "ERR_GOV_VERSION_PAGE_INVALID", /says where the version is.*No longer in code since 2027-05-01\./));
    }
  });
});

describe("a thing that is said to have left the program", () => {
  it("has no constant any more", () => {
    inBranch(filesFor("2027-02-03"), ({ root, check, write }) => {
      write({ [PAGE]: page(entry("2027-02-03")).replace(/^In code:.*$/m, "No longer in code since 2027-03-01.") });
      for (const value of ["2027-02-03", 2027020302]) {
        write({ [CODE]: constant(value) });
        oneFinding(check(), "ERR_GOV_VERSION_PAGE_CODE_MISMATCH", /no longer in code, but Shop\/TeaRules\.cs still has Version/);
      }
      write({ [CODE]: "namespace Shop;\n" });
      assert.deepEqual(check(), []);
      fs.rmSync(path.join(root, CODE));
      assert.deepEqual(check(), []);
    });
  });

  it("may go on under a new name with the same constant", () => {
    inBranch(filesFor("2027-02-03"), ({ check, write }) => {
      write({ [PAGE]: page(entry("2027-02-03")).replace(/^In code:.*$/m, "No longer in code since 2027-03-01.") });
      const Examples = `${folderOf("2027-03-01", "infusion-rules")}/`;
      write({ [CODE]: constant("2027-03-01"), "docs/versions/infusion-rules.md": page(entry("2027-03-01", { Examples })), [`${Examples}cup.json`]: "{}\n" });
      assert.deepEqual(check(), []);
    });
  });
});

describe("a version in the program without a page", () => {
  const withConstant = (value, run, file = "Shop/Other.cs") => inBranch({ ...filesFor("2027-02-03", "2027-01-10"), [file]: constant(value) }, ({ check }) => run(check()));

  it("is refused, dated or a draft", () => {
    for (const value of ["draft", "draft-iced", "coffee-rules draft", "tea-rules draft", "2027-02-20", "2027-02-03.2", "coffee-rules 2027-02-03"]) {
      withConstant(value, (findings) => oneFinding(findings, "ERR_GOV_VERSION_PAGE_MISSING", /^Shop\/Other\.cs: Version is ".*", which no page (?:lists|names in its "In code:" line)\..*write "\/\/ not a version of OpenRT" after it/));
    }
  });

  it("is an old one of a page, or something else than a version", () => {
    for (const value of ["2027-01-10", "tea-rules 2027-01-10", "2027-02-30", "2027-02-03.1", "yyyy-MM-dd", "drafts", "a rough draft", "", -1, 2027022001]) {
      withConstant(value, (findings) => assert.deepEqual(findings, [], String(value)));
    }
  });

  it("belongs to something else when a comment on its line says so", () => {
    for (const [mark, passes] of [[" // not a version of OpenRT", true], [" //not a version of OpenRT", true], [" // not a version of OpenRT: the map server's", true], [" // a version", false], ["\n    // not a version of OpenRT", false]]) {
      const source = constant("2022-11-28").replace(";", `;${mark}`);
      inBranch({ ...filesFor("2027-02-03"), "Shop/Other.cs": source }, ({ check }) => assert.deepEqual(codes(check()), passes ? [] : ["ERR_GOV_VERSION_PAGE_MISSING"], mark));
    }
  });

  it("may be made up in a test", () => {
    withConstant("2030-01-01", (findings) => assert.deepEqual(findings, []), "OpenRT.Tests/OtherTests.cs");
  });
});

describe("a draft", () => {
  it("passes on a computer and in no run on GitHub", () => {
    inFolder(filesFor("draft", "2027-02-03"), ({ check }) => {
      assert.deepEqual(check(), []);
      for (const env of [{ GITHUB_EVENT_NAME: "pull_request" }, { GITHUB_EVENT_NAME: "push" }]) {
        oneFinding(check(env), "ERR_GOV_VERSION_PAGE_DRAFT", /still "draft"\. This is expected until .* replace it with 2027-03-01 .*in Version \(2027030101 where it is a number\)/);
      }
    });
    inFolder({ ...filesFor("draft"), [CODE]: constant(-1) }, ({ check }) => oneFinding(check({ GITHUB_EVENT_NAME: "pull_request" }), "ERR_GOV_VERSION_PAGE_DRAFT", /2027030101/));
    inFolder(filesFor("2027-02-03"), ({ check }) => assert.deepEqual(check({ GITHUB_EVENT_NAME: "pull_request" }), []));
  });
});

describe("the examples of an entry", () => {
  it("have a folder of their own, named after the version", () => {
    const withFolder = (Examples, more, run) => inFolder({ ...filesFor("2027-02-03"), [PAGE]: page(entry("2027-02-03", { Examples })), ...more }, ({ check }) => run(check()));

    withFolder("Shop/Cups/2027-02-03", { "Shop/Cups/2027-02-03/deep/cup.txt": "One.\n" }, (findings) => assert.deepEqual(findings, []));
    for (const folder of ["none", "Shop/Cups/", "2027-02-03/", "/Shop/2027-02-03/", "../Shop/2027-02-03/", "Shop\\2027-02-03", "Shop//2027-02-03/", `${folderOf("2027-02-04")}/`]) {
      withFolder(folder, {}, (findings) => oneFinding(findings, "ERR_GOV_VERSION_PAGE_INVALID", /must be a path in this repository that ends in \/2027-02-03\//));
    }
  });

  it("exist, for every entry", () => {
    for (const version of ["2027-02-04", "2027-02-03"]) {
      inFolder(filesFor("2027-02-04", "2027-02-03"), ({ root, check }) => {
        assert.deepEqual(check(), []);
        fs.rmSync(path.join(root, folderOf(version), "cup.json"));
        oneFinding(check(), "ERR_GOV_VERSION_PAGE_EXAMPLES", /there is no file in that folder/);
        fs.rmSync(path.join(root, folderOf(version)), { recursive: true });
        oneFinding(check(), "ERR_GOV_VERSION_PAGE_EXAMPLES", /there is no file in that folder/);
      });
    }
  });

  it("are files that git commits", () => {
    inBranch({ ".gitignore": "*.cup\n" }, ({ check, write }) => {
      write(filesFor("draft"));
      assert.deepEqual(check(), []);
      write({ [`${folderOf("draft")}/one.cup`]: "One.\n" });
      oneFinding(check(), "ERR_GOV_VERSION_PAGE_EXAMPLES", /one\.cup" is an example that \.gitignore keeps out/);
      write({ ".gitignore": "*.cup\n!/OpenRT.Tests/Fixtures/Versions/**\n" });
      assert.deepEqual(check(), []);
    });
  });

  it("leave no folder behind that no entry names", () => {
    for (const folder of ["draft", "draft-iced", "2027-01-20"]) {
      inFolder({ ...filesFor("2027-02-03"), [`${folderOf(folder)}/cup.json`]: "{}\n" }, ({ check }) =>
        oneFinding(check(), "ERR_GOV_VERSION_PAGE_EXAMPLES", new RegExp(`tea-rules/${folder}/ holds examples, but no entry names it`)));
    }
    inFolder({ ...filesFor("2027-02-03"), [`${folderOf("shared")}/cup.json`]: "{}\n", [`${folderOf("draft")}/.DS_Store`]: "" }, ({ check }) => assert.deepEqual(check(), []));
  });

  it("are not the files a system puts there", () => {
    inBranch({ ...filesFor("2027-02-03"), ".gitignore": ".DS_Store\nThumbs.db\n", [`${folderOf("2027-02-03")}/.DS_Store`]: "", [`${folderOf("2027-02-03")}/Thumbs.db`]: "" }, ({ root, check, commit }) => {
      assert.deepEqual(check(), []);
      fs.rmSync(path.join(root, folderOf("2027-02-03"), "cup.json"));
      commit("test(tea): remove the example");
      assert.ok(check().some(({ message }) => /there is no file in that folder/.test(message)));
    });
  });

  it("keep their exact bytes in this repository", () => {
    inBranch({ ".gitattributes": fs.readFileSync(path.join(repoRoot, ".gitattributes"), "utf8"), ...filesFor("2027-02-03"), [`${folderOf("2027-02-03")}/song.bms`]: "#TITLE Tea\r\n" }, ({ git, check, write }) => {
      assert.equal(git("show", `HEAD:${folderOf("2027-02-03")}/song.bms`), "#TITLE Tea\r\n");
      write({ [`${folderOf("2027-02-03")}/cup.json`]: '{"version": "2027-02-03"}\r\n' });
      oneFinding(check(), "ERR_GOV_VERSION_PAGE_REWRITTEN", /cup\.json"/);
    });
    const kinds = fs.readFileSync(path.join(repoRoot, ".gitattributes"), "utf8");
    for (const kind of ["ortb", "ortm", "ortr", "orts"]) assert.match(kinds, new RegExp(`^\\*\\.${kind} binary$`, "m"));
  });

  it("are not ignored in this repository, whatever their kind", { skip: !fs.existsSync(path.join(repoRoot, ".git")) && "not a git repository" }, () => {
    const names = ["map.ortm", "play.ortr", "skin.orts", "story.ortb", "play.rtr", "Cache/index.json"].map((name) => `${folderOf("2027-02-03")}/${name}`);
    const { status, stdout } = spawnSync("git", ["check-ignore", "--no-index", ...names], { cwd: repoRoot, encoding: "utf8" });
    assert.equal(stdout, "");
    assert.equal(status, 1, "git check-ignore ends with 1 when no name is ignored");
  });
});

describe("what main has already", () => {
  const released = filesFor("2027-02-03", "2027-01-10");
  const newer = filesFor("2027-02-20", "2027-02-03", "2027-01-10");
  const REWRITTEN = "ERR_GOV_VERSION_PAGE_REWRITTEN";

  it("stays, with a new entry above it", () => {
    inBranch(released, ({ check, write, commit, base }) => {
      write(newer);
      assert.deepEqual(check(), [], "before the commit");
      commit("feat(tea): steep for longer");
      assert.deepEqual(check(), []);
      assert.deepEqual(check({ GITHUB_EVENT_NAME: "pull_request", BASE_SHA: base }), []);
      assert.deepEqual(check({ GITHUB_EVENT_NAME: "push", BASE_SHA: base }), []);
    });
  });

  it("may get another text above the entries, and the constant another place", () => {
    inBranch(released, ({ check, write, root }) => {
      fs.rmSync(path.join(root, CODE));
      write({ "Shop/Tea.cs": constant("2027-02-03"), [PAGE]: released[PAGE].replace(CODE, "Shop/Tea.cs").replace("How long", "For how long") });
      assert.deepEqual(check(), []);
    });
  });

  it("is not edited, removed or renamed", () => {
    inBranch(released, ({ root, check, write, commit, base }) => {
      write({ [PAGE]: released[PAGE].replace("four minutes", "five minutes") });
      oneFinding(check(), REWRITTEN, /tea-rules\.md:7 2027-02-03 differs from main.*never edited/);
      commit("docs(tea): correct the time");
      oneFinding(check({ GITHUB_EVENT_NAME: "push", BASE_SHA: base }), REWRITTEN, /2027-02-03 differs from main/);

      write({ [PAGE]: page(entry("2027-02-03")) });
      const [examples, ...gone] = check();
      assert.match(examples.message, /2027-01-10\/ holds examples, but no entry names it.*put the entry back/);
      oneFinding(gone, REWRITTEN, /2027-01-10 is gone/);

      write({ "docs/versions/tea.md": released[PAGE] });
      fs.rmSync(path.join(root, PAGE));
      oneFinding(check(), REWRITTEN, /tea-rules\.md is gone or has another name/);
    });
  });

  it("gets no new entry below its newest one", () => {
    inBranch(released, ({ check, write }) => {
      write(filesFor("2027-02-03", "2027-01-20", "2027-01-10"));
      oneFinding(check(), REWRITTEN, /2027-01-20 is new, but stands below 2027-02-03/);
    });
  });

  it("keeps its examples, and may get more of them", () => {
    inBranch(released, ({ root, check, write, commit }) => {
      const old = `${folderOf("2027-01-10")}/cup.json`;
      write({ [`${folderOf("2027-01-10")}/pot.json`]: "{}\n" });
      assert.deepEqual(check(), []);

      write({ [old]: "{}\n" });
      oneFinding(check(), REWRITTEN, /2027-01-10\/cup\.json" is an example of a version on main, and it differs or is gone/);
      commit("test(tea): change an example");
      oneFinding(check(), REWRITTEN, /cup\.json"/);

      fs.renameSync(path.join(root, old), path.join(root, folderOf("2027-01-10"), "mug.json"));
      commit("test(tea): rename an example");
      oneFinding(check(), REWRITTEN, /cup\.json"/);

      write({ [old]: released[old] });
      commit("test(tea): put the example back");
      assert.deepEqual(check(), []);
    });
  });

  it("is what the branch was cut from, so that a newer main does not count against it", () => {
    inBranch(released, ({ git, check, write, commit }) => {
      git("checkout", "main");
      write(newer);
      git("update-ref", "refs/remotes/origin/main", commit("feat(tea): steep for longer"));
      git("checkout", "feat/longer-tea");
      assert.deepEqual(check(), []);
    });
  });

  it("meets a second branch that changes the same thing as a conflict, which a newer version above it solves", () => {
    inBranch(released, ({ root, git, check, write, commit }) => {
      write(newer);
      commit("feat(tea): steep for longer");
      git("checkout", "-b", "feat/hotter-tea", "main");
      write(filesFor("2027-02-18", "2027-02-03", "2027-01-10"));
      commit("feat(tea): use hotter water");
      assert.deepEqual(check(), []);
      git("checkout", "main");
      git("merge", "--ff-only", "feat/longer-tea");
      git("update-ref", "refs/remotes/origin/main", "main");
      git("checkout", "feat/hotter-tea");

      assert.throws(() => git("merge", "main"));
      assert.deepEqual(git("diff", "--name-only", "--diff-filter=U").trim().split("\n"), [CODE, PAGE]);

      write({ [PAGE]: page(...["2027-02-18", "2027-02-20", "2027-02-03", "2027-01-10"].map((version) => entry(version))), [CODE]: constant("2027-02-18") });
      oneFinding(check(), "ERR_GOV_VERSION_PAGE_ORDER", /2027-02-18 is not newer than 2027-02-20 below it/);

      fs.renameSync(path.join(root, folderOf("2027-02-18")), path.join(root, folderOf("2027-02-20.2")));
      write({ [PAGE]: page(...["2027-02-20.2", "2027-02-20", "2027-02-03", "2027-01-10"].map((version) => entry(version))), [CODE]: constant("2027-02-20.2") });
      commit("feat(tea): merge the longer tea");
      assert.deepEqual(check(), []);
    });
  });

  it("does not hold back the date of a draft that got there", () => {
    inBranch(filesFor("draft", "2027-02-03"), ({ root, check, write }) => {
      fs.rmSync(path.join(root, folderOf("draft")), { recursive: true });
      write(filesFor("2027-02-20", "2027-02-03"));
      assert.deepEqual(check(), []);
    });
  });

  it("is not compared where there is no main, and a base that git does not have is refused", () => {
    inBranch(released, ({ root, git, check, write }) => {
      write({ [PAGE]: released[PAGE].replace("four minutes", "five minutes") });
      git("update-ref", "-d", "refs/remotes/origin/main");
      assert.deepEqual(checkVersionPages({ cwd: root, env: {}, now: NOW }), { findings: [], compared: false });
      oneFinding(check({ GITHUB_EVENT_NAME: "push", BASE_SHA: "deadbeef".repeat(5) }), "ERR_GOV_VERSION_PAGE_BASE_UNKNOWN", /git cannot compare with "deadbeef.*git fetch --unshallow/);
    });
  });
});

describe("the command", () => {
  it("reads a list of files that is longer than a megabyte", () => {
    inBranch(filesFor("2027-02-03"), ({ git, check }) => {
      const blob = git("rev-parse", `HEAD:${CODE}`).trim();
      const lines = Array.from({ length: 6000 }, (_, index) => `100644 ${blob}\tMany/${"a".repeat(200)}${index}.txt\n`).join("");
      execFileSync("git", ["update-index", "--index-info"], { cwd: git("rev-parse", "--show-toplevel").trim(), input: lines });
      assert.deepEqual(check(), []);
    });
  });

  it("ends with 1 and names what is wrong, and with 0 otherwise", () => {
    const run = (cwd) => {
      // The date of today is the real one here, so the entries are old ones.
      const { GITHUB_EVENT_NAME: _event, BASE_SHA: _base, ...env } = process.env;
      return spawnSync(process.execPath, [path.join(repoRoot, "scripts/check-version-pages.mjs")], { cwd, env, encoding: "utf8" });
    };
    inFolder(filesFor("2026-01-02"), ({ root, write }) => {
      const passed = run(root);
      assert.equal(passed.status, 0, passed.stderr);
      assert.match(passed.stdout, /\[INFO\] Old entries were not compared: .*git fetch --unshallow.*\[SUCCESS\]/s);

      write({ [CODE]: constant("2026-01-01") });
      const failed = run(root);
      assert.equal(failed.status, 1);
      assert.match(failed.stderr, /^\[ERROR\] ERR_GOV_VERSION_PAGE_CODE_MISMATCH: docs\/versions\/tea-rules\.md: /);
    });
  });
});
