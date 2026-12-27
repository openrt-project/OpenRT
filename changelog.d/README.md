# Lines for the next release

A change that players can notice adds a file here, and nobody edits `CHANGELOG.md`. Name it after the issue and the
kind, such as `12.fixed.md`, and write one plain sentence per line. The kinds are `added`, `changed`, `deprecated`,
`removed`, `fixed` and `security`.

`node scripts/changelog.mjs show` prints what the next release will say. The release gathers the files into
`CHANGELOG.md` and removes them. More in [CONTRIBUTING.md](../CONTRIBUTING.md#versions-and-changelog).
