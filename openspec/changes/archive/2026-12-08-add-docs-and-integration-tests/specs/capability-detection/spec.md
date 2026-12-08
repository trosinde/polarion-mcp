# Spec Delta

## Purpose

The contract tests showed that the Polarion REST API has no list of spaces; the documents of a
project come from `/projects/{projectId}/documents`. The probe covers that endpoint instead.

## MODIFIED Requirements

### Requirement: Probe command

`polarion-mcp.exe probe <short name> [--out <folder>]` SHALL call a fixed list of GET endpoints that
covers every endpoint the detection and the tools depend on. It SHALL print one line per endpoint with
status, time and the feature it decides, and SHALL write the responses with names, IDs, URLs and texts
replaced by placeholders into the output folder.

#### Scenario: Endpoints covered

- **WHEN** the probe runs against an instance with projects, work items and documents
- **THEN** it calls version, projects, the work item list with `fields[workitems]=@basic`, the
  "changed since" query on `updated`, linked work items, the incoming links query, the field options
  of `type`, `status` and `linkedWorkItems`, fields metadata, the document list of the project,
  the documents of the default space, document parts and revisions

#### Scenario: Probe against the company instance

- **WHEN** the owner runs `polarion-mcp.exe probe POLARION --out probe-results`
- **THEN** the console shows one line per endpoint (for example "GET /projects 200 0.3 s → projects")
  and `probe-results` contains anonymised JSON files that hold no real project name, user name, URL
  or work item text

#### Scenario: Probe writes nothing to Polarion

- **WHEN** the probe runs
- **THEN** every request it sends is a GET
