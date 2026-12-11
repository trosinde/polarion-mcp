# Tasks

## 1. Core

- [x] 1.1 `polarion_set_links` in `LinkTools`: parsing, role, target project and target checks, existing/missing links, preview with `previewId`, approval with every link, per-link result, 403 stop
- [x] 1.2 Shared journal helper; undo text "add link PROJ/ID (role)"

## 2. Tests

- [x] 2.1 Unit tests: add, remove, existing/missing skipped, preview and `previewId`, unknown role/project/target, requirements only, 403, denied, undo, listing
- [x] 2.2 Stdio test against the simulator: preview, apply, read back, `polarion-mcp undo --yes`

## 3. Docs and close

- [x] 3.1 Manual chapter 6 and 7, README
- [x] 3.2 `openspec validate --all --strict`, CI green, pull request, merge, archive
