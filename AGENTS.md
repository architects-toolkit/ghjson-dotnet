# Agent Notes

## Spec-first ordering

`ghjson-spec` is the **authoritative source** for the GhJSON format. When a
change touches both repos, land the spec change (schemas + docs + changelog)
in `ghjson-spec` first, then port the contract here and commit in that
order so the spec commit always precedes the implementation commit.

## Canonical schema copies

The embedded snapshot under `src/GhJSON.Core/Validation/Schemas/v<version>/`
is a **byte-identical copy** of `ghjson-spec/schema/v<version>/` — it is
embedded via `Validation\Schemas\**\*.json` glob, so file renames need no
csproj edits. After any spec schema change, refresh the copy verbatim
(`tools/Sync-Schemas.ps1`, or copy the files); content must never diverge
from the spec, only location.

## Extension key naming convention

`IObjectHandler.ExtensionKey` values use the `plugin.topic` format — plugin
short name + capability topic (e.g. `octopus.solver`,
`metahopper.selection`, `urbano.state`, `human.valuelist`,
`smarthopper.state`).

- The `gh.` prefix is **reserved** for objects that ship with
  Grasshopper/Rhino itself (e.g. `gh.valuelist`, `gh.galapagos`,
  `gh.ghpython`, `gh.cluster`). Third-party plugin handlers MUST use
  `<plugin>.<topic>` keys.
- Renaming a key means: handler `ExtensionKey` + `SchemaExtensionUrl` +
  doc-comment/diagnostic prose, the embedded schema file name +
  `$id`/`title`, the `extensions.schema.json` registry entry, tests, and
  `docs/ARCHITECTURE.md` — all after the spec rename has landed.
- Diagnostic codes are a separate `<handler>.<topic>` namespace
  (`octopus.invalid-state`, `human.invalid-state`, …) — no `gh.` prefix;
  they do not rename with the extension key.

## Build & test

- `dotnet build GhJSON.sln` must produce 0 errors; run
  `dotnet test GhJSON.sln` (Core + Grasshopper test projects) before
  committing serialization changes.
- Keep `CHANGELOG.md` `[Unreleased]` updated (Keep a Changelog sections)
  and `docs/ARCHITECTURE.md` in sync with handler/extension changes.
