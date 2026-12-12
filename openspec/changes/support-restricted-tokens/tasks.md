# Tasks

## 1. URL

- [x] 1.1 `ConnectionRules.NormalizeUrl` per D1 and `ConnectionRules.ProjectFromUrl`; verify with
      `UrlNormalizationTests` (ten pasted variants map to `<host>/polarion/rest/v1`, custom path
      kept, HTTP rejected, project read from a project URL).

## 2. Detection and connections

- [x] 2.1 Detector fallback to named projects on 403 (D2), messages "403 The token may not list
      projects – …" and "403 No access to project(s) …"; verify with `ExplicitProjectTests`
      (`Without_a_named_project_nothing_is_saved`, `Unreadable_named_project_is_reported`).
- [x] 2.2 `ConnectionService.AddAsync` with named projects and `AddProjectAsync` (D3); verify with
      `Project_from_a_pasted_project_url_is_read_alone`, `Several_projects_share_one_connection`
      and `Add_project_reads_one_more_project` (unreadable project not kept).
- [x] 2.3 `polarion_ping` in explicit mode (D4); verify with the ping assertion in
      `Project_from_a_pasted_project_url_is_read_alone`.
- [x] 2.4 CLI `connection add --project` (repeatable) and `connection add-project`, usage text and
      report line; verify with `DocumentationTests.Every_command_shown_exists` and a manual run of
      `connection add-project`.

## 3. Manager

- [x] 3.1 "Connections & tokens": field "Project ID or project URL (only if the token may not list
      projects)" and button "Add project"; verify with
      `ManagerViewModelTests.Connection_with_restricted_token_names_its_projects` and the Windows
      build in CI.

## 4. Live check and docs

- [x] 4.1 Opt-in live tests `UrlNormalizationTests.Live_every_pasted_url_reaches_the_rest_api` and
      `LivePolarionTests` (all listed read tools work, GET only); verify they skip without
      `POLARION_SPIKE_URL`, `POLARION_SPIKE_TOKEN`, `POLARION_SPIKE_PROJECT`, and passed once
      against a server whose token may not list projects.
- [x] 4.2 README and manual chapters 4, 5 and 10 (URL forms, named projects, new messages); verify
      with `DocumentationTests`.
- [x] 4.3 `openspec validate --all --strict` passes.
