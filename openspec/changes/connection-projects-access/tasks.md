# Tasks

## 1. Rights model and learning

- [x] 1.1 Add `Links` (`Right`, default `Unknown`) and `RightsLearnedAt` to `ProjectSettings`; old `connections.json` without them loads unchanged – verified by a new unit test in `tests/PolarionMcp.Tests` loading a schema-1 file without the fields
- [x] 1.2 Outcome callback in `PolarionWriter` for every write (fields, create, delete → Write; create/delete link → Links): accepted vs. 403 – verified by unit tests with the in-process fake for each method
- [x] 1.3 `ToolExecutor` stores a changed right via `ConnectionStore.Update`, writes one audit entry (project and new value only) and leaves other errors unchanged – verified by unit tests "First accepted write", "Write refused", "Other error"
- [x] 1.4 `Permissions` blocks link tools when `Links == No` (write tools already blocked by `Write == No`) – verified by a unit test on the filtered tool list
- [x] 1.5 `SetTokenAsync` resets Write and Links of all projects to `Unknown` – verified by unit test "Token replaced"
- [ ] 1.6 Simulator: per-project 403 on writes; integration test over stdio shows `tools/list_changed` and the write tool gone for that project – verified by `dotnet test --project tests/PolarionMcp.IntegrationTests -c Release`
- [x] 1.7 Update the manual chapter on tools/permissions with how write rights are learned – verified by `DocumentationTests`

## 2. Projects of a connection

- [x] 2.1 `ConnectionService.RemoveProject` with the last-project rule; CLI `connection remove-project <short name> <project ID>` with usage text – verified by unit tests "Remove", "Last project kept" and a CLI test
- [x] 2.2 Manager: Discover projects button (disabled with explanation when `ProjectListScope` is explicit) – verified by a view model unit test in `tests/PolarionMcp.Tests`
- [x] 2.3 Update `docs/manual/04-connections-and-tokens.md` for add, remove and discover projects – verified by `DocumentationTests` and `pwsh build/Build-Manual.ps1`

## 3. Connections view

- [x] 3.1 Copy the design artboard to `docs/konzept/ui-proposal/Connections.dc.html` and update the folder README – verified by reviewing the diff
- [x] 3.2 `ConnectionsViewModel`: projects per connection, add/remove commands, result line texts, access tiles (state and counts) and filter with reasons as in the spec – verified by view model unit tests for each spec scenario
- [x] 3.3 `ConnectionsView.xaml`: list with projects and R/W marks, "Projects (N)" section, field and "Add project" on its own row, table ID/Name/R/W/L/remove, column "What this token can do" with tiles, "History – not offered by Polarion", test block and footnote; light and dark theme brushes only – verified by `tests/PolarionMcp.ManagerTests` (Windows) including a test at the minimum window size 900×560 that "Add project" is fully visible
- [x] 3.4 Manager screenshot test: example connection with mixed rights (PROJ-X write and links yes; PROJ-Y write "?", links no), so a yellow tile shows; CI artifact `manager-screenshots` produced – verified by the CI run
- [x] 3.5 Replace `docs/manual/images/manager-connections.png` (and any other `manager-*.png` that shows the Connections page) with the new PNGs from the CI artifact, update alt texts in `02-getting-started.md` and `04-connections-and-tokens.md` – verified by opening the built manual: no old Connections screenshot left

## 4. Release check

- [ ] 4.1 `dotnet build PolarionMcp.slnx -c Release`, `dotnet test --solution PolarionMcp.slnx -c Release --filter-not-trait "Set=Full"`, `openspec validate --all --strict` green in CI
- [ ] 4.2 Manual check by Thorsten with a token that may not list projects: add by ID and by URL, remove, tiles and filter, first write turns W green

## Workflow follow-up

- Squash-merge the pull request, tag v0.6.0 (Thorsten), `/opsx:archive connection-projects-access`
