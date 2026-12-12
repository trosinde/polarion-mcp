# Proposal

## Why

On some Polarion servers a personal access token may read single projects but may not list all
projects: `GET /projects` answers 403. The connection test then failed and nothing could be saved.
Users also paste the address from the browser (server root or a project page such as
`…/polarion/#/project/PROJ-X/home`); the REST calls then went to `<host>/rest/v1` instead of
`<host>/polarion/rest/v1`, and the test reported "Polarion REST API not available on this server".

## What Changes

- URL normalization: any pasted Polarion URL becomes the context path. A server root gets
  `/polarion`; query, fragment and any path after the `polarion` segment or from `rest` on are cut;
  a custom context path is kept. A project in a pasted project URL is taken as a named project.
- Named projects: when listing projects answers 403, the detection reads the named projects one by
  one (`GET /projects/{id}`) and works with the readable ones. Several projects share one
  connection.
- `connection add` gets the repeatable option `--project <ID or project URL>`; new verb
  `connection add-project <short name> <ID or project URL>`, which keeps a project only when the
  token can read it.
- New messages: "403 The token may not list projects – name the project: --project <ID>, or paste a
  project URL (…/polarion/#/project/<ID>)", "403 No access to project(s) …", "Project “…” is not
  readable with this token"; the report line "token may not list projects – only named ones".
- `polarion_ping` checks the server by reading the first readable named project when the token may
  not list projects.
- Manager "Connections & tokens": field "Project ID or project URL (only if the token may not list
  projects)" and button "Add project".
- Optional live tests, opt-in with `POLARION_SPIKE_URL`, `POLARION_SPIKE_TOKEN` and
  `POLARION_SPIKE_PROJECT`; they skip otherwise.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `connections`: new requirements "URL normalization", "Named projects", "Named projects in the Manager".
- `capability-detection`: new requirements "Token that may not list projects", "Ping without the project list".

## Impact

- Code: `ConnectionRules`, `CapabilityDetector`, `ConnectionService`, `ToolCatalog` (ping),
  `ConnectionCommand`, `ConnectionsViewModel` and `ConnectionsView.xaml`.
- `connections.json` gets `projectListScope: "explicit"` in the detection result of such
  connections; existing files stay valid.
- Docs: README, manual chapters 4, 5 and 10.
- No new NuGet packages, no write calls.
