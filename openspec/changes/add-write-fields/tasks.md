# Tasks

## 1. Core

- [x] 1.1 `PolarionClient.SendWriteAsync` (internal; no retry after 503; no redirect for changes) and `PolarionWriter` (PATCH work item, POST/DELETE link)
- [x] 1.2 `polarion_update_fields` in `WriteTools`: parsing, field and value validation, overwrite protection, preview with `previewId`, approval with changes, per-item result, 403 stop
- [x] 1.3 Pipeline: write tools ask from the handler; previews without approval; audit job ID, requirement IDs, field IDs
- [x] 1.4 `WriteJournal` (DPAPI, 30 days) and `UndoService`
- [x] 1.5 `writeLimit` in settings.json; server instructions name the projects with writing on

## 2. Server and Manager

- [x] 2.1 `polarion-mcp project write <connection>/<project> on|off`, `polarion-mcp undo <job ID> [--yes]`
- [x] 2.2 Manager: "Writing" in Projects, change list in the approval window, "Undo change" in the log

## 3. Tests

- [x] 3.1 Unit tests against the fake: switch off, single change with approval, log without values, stale `updated`, package preview and `previewId`, unknown/read-only field, enum value, denied, 403, refused item, limit, rich text, requirements only, undo, undo skip, encrypted undo data, listing
- [x] 3.2 Simulator: write token, PATCH and links; read token 403; stdio test with preview and apply
- [x] 3.3 Manager view models: write switch, change list, undo from the log

## 4. Docs and close

- [x] 4.1 Manual (tools and permissions, approvals, log, command line), README status, server-settings
- [ ] 4.2 `openspec validate --all --strict`, CI green, pull request, merge, archive
