# Design

## Context

See proposal.md – Why. Today `ProjectSettings` has `Read` and `Write` (`Right`), `Write` is never set after creation. All Polarion writes go through `PolarionWriter.Ensure`, which already maps 403 to "Token has no write access in <project>". `Permissions` and `ToolExecutor` already hide write tools for `Right.No`. The Connections view is a three-column grid (list 210 | data * | test 260); the project field and "Add project" share one `DockPanel` row, which clips the button below about 1180 px window width (minimum window width is 900). UI reference: design canvas https://claude.ai/artifact/59BDwALXFur72FJQSSUV4X, artboard "2 · Connections & tokens (projects + access)", copied to `docs/konzept/ui-proposal/Connections.dc.html` as part of this change.

## Goals / Non-Goals

**Goals:**
- One page shows projects, how to add them, and what the token can do.
- Rights are learned without any extra call to Polarion.

**Non-Goals:**
- Finding out write access before the first write (no test writes; field metadata does not reflect token rights).
- Per-tool rights beyond the three groups Read, Write, Links.
- Changes to "Projects & fields" other than the link to the write switch.

## Decisions

1. **Rights learned in the writer, stored by the server.** `PolarionWriter` gets an outcome callback `(project, kind, outcome)` with `kind` = Write or Links and `outcome` = Accepted or Forbidden. The server's `ToolExecutor` passes a callback that updates `ProjectSettings.Write` / `.Links` through `ConnectionStore.Update` only when the value changes, writes one audit entry and triggers the existing file-watcher path that sends `tools/list_changed`. Alternative: parse the error text in the tools – rejected, fragile and duplicated across tools.
2. **New field `Links` on `ProjectSettings`** (`Right`, default `Unknown`) plus `RightsLearnedAt` (`DateTimeOffset?`). Schema of `connections.json` stays 1; the field is optional, so old files load unchanged. Alternative: one dictionary of rights – rejected, harder to bind in WPF and to test.
3. **Link tools blocked by `Links == No`** in `Permissions` the same way write tools are blocked by `Write == No`. Field write tools ignore `Links`.
4. **Token replace resets rights.** `ConnectionService.SetTokenAsync` sets `Write` and `Links` to `Unknown` for all projects after a successful test.
5. **Remove project** in `ConnectionService.RemoveProject`, used by the new CLI command `connection remove-project` and the Manager; refuses to remove the last project when `Detection.ProjectListScope == explicit`.
6. **Discover projects** reuses `ConnectionService.TestAsync`; the button is disabled when `ProjectListScope == explicit`.
7. **View layout** as in the AzDO MCP Manager: list 200 | data * | access and test 220. The project field gets its own row with the button below it on narrow widths (`WrapPanel`), so the button never clips. The table is a `DataGrid`-free `ItemsControl` like the AzDO short-name list. Filtering lives in `ConnectionsViewModel` (`AccessFilter` = None/Write/Links); reasons are computed in the view model from `Right` and `WriteEnabled`, texts as in the spec.
8. **Screenshots** come from `tests/PolarionMcp.ManagerTests` with example data; the example connection gets four projects with mixed rights so the manual shows yellow and red tiles. The PNGs are copied from the CI artifact `manager-screenshots` into `docs/manual/images/` in the same pull request, so the manual never shows the old page.

## Risks / Trade-offs

- [A 403 for another reason (e.g. workflow guard) marks the project "no"] → the reason text says "Polarion refused it (403)"; a new token or a later accepted write sets it back. The user can also re-test by writing.
- [Two server instances learn at the same time] → `ConnectionStore.Update` is already file-locked; last writer wins with the same value.
- [Old WPF test data without `Links`] → defaults to "?", screenshot test sets values explicitly.

## Migration Plan

No migration: new fields are optional. Release as v0.6.0 after the pull request is merged.
