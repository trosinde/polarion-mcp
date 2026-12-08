# user-documentation Specification

## Purpose
The documentation for people who use Polarion MCP: a README from the user's view and a manual that
grows with each change and ships as a PDF with each release.

## Requirements

### Requirement: README from the user's view

`README.md` SHALL describe Polarion MCP from the user's view, in English. It SHALL have these
sections in this order:

1. what it does;
2. what it needs;
3. quick start;
4. tools;
5. safety;
6. status;
7. links to the manual, `docs/developer.md` and `SECURITY.md`.

#### Scenario: Status matches the state

- **WHEN** Change 3 is merged
- **THEN** the status section says that the server and its command line work, and that the tray
  Manager and the installer follow
- **AND** the README no longer says "Status: concept"

#### Scenario: Tools listed

- **WHEN** a tool is offered by the server
- **THEN** the tools section names it with a one-line purpose and its permission group

### Requirement: Manual structure

`docs/manual/` SHALL hold the manual as one Markdown file per chapter, numbered in reading order, and
an index `docs/manual/README.md` that links every chapter. The chapters SHALL be:

1. introduction;
2. installation;
3. connections and tokens;
4. projects and requirement types;
5. tools and permissions;
6. approvals;
7. MCP clients;
8. activity log;
9. troubleshooting;
10. data and privacy.

#### Scenario: Chapter not yet written

- **WHEN** a chapter covers a part that a later change delivers, such as the tray Manager
- **THEN** the chapter has its headings and the line "Follows with the tray Manager (Change 4)."
  instead of invented content

#### Scenario: Command-line chapters written

- **WHEN** Change 3 is merged
- **THEN** the chapters on connections and tokens, projects and requirement types, tools and
  permissions, troubleshooting, and data and privacy describe the current command line and files

### Requirement: Documentation contains no real data

The README and the manual SHALL use only placeholders, such as `https://polarion.example.local/polarion`,
"Max Muster" and project `PROJ-X`. They SHALL contain no real server URL, token, name or customer
data, and no screenshot that shows any.

#### Scenario: Example command

- **WHEN** the manual shows how to add a connection
- **THEN** the command uses `https://polarion.example.local/polarion`
