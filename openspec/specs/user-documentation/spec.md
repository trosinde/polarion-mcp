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
2. getting started;
3. installation;
4. connections and tokens;
5. projects and requirement types;
6. tools and permissions;
7. approvals;
8. MCP clients;
9. activity log;
10. troubleshooting;
11. data and privacy.

#### Scenario: Chapter not yet written

- **WHEN** a chapter covers a part that a later change delivers, such as the tray Manager
- **THEN** the chapter has its headings and the line "Follows with the tray Manager (Change 4)."
  instead of invented content

#### Scenario: Command-line chapters written

- **WHEN** a chapter describes a part that the command line or the server already delivers
- **THEN** it describes the current command line, tools and files, and every command it shows
  exists with the options shown

#### Scenario: Links after renumbering

- **WHEN** a chapter links another chapter
- **THEN** the link names the file of the new numbering and resolves

### Requirement: Documentation contains no real data

The README and the manual SHALL use only placeholders, such as `https://polarion.example.local/polarion`,
"Max Muster", connection `POLARION` and project `PROJ-X`. They SHALL contain no real server URL, token,
name or customer data, and no screenshot that shows any. Screenshots SHALL also show no simulator
project names, no local addresses or ports, no token value and no path from the machine that made
them.

#### Scenario: Example command

- **WHEN** the manual shows how to add a connection
- **THEN** the command uses `https://polarion.example.local/polarion`

#### Scenario: Screenshot checked for real or test data

- **WHEN** a screenshot in `docs/manual/images/` contains a simulator project name such as `SIM_SMALL`,
  a loopback address, a simulator token or a user profile path
- **THEN** the documentation tests fail and name the screenshot

### Requirement: Getting-started walkthrough

The chapter "Getting started" SHALL lead a first-time user in one sequence from an installed server
to the first answer in an AI client: add a connection, test it, check a project's requirement types,
register the server in one AI client, and ask a first question. Each step SHALL say what to do, why,
and what the user sees, and SHALL link the chapter that explains it in depth. A step that runs
Polarion MCP SHALL show a screenshot of it.

#### Scenario: Walkthrough is complete

- **WHEN** a user follows the chapter from the top
- **THEN** every command and client setting they need is in the chapter itself or one link away, in
  the order they need it

#### Scenario: Unexpected result

- **WHEN** a step's result differs from the screenshot, for example the token test fails
- **THEN** the step names the likely cause and links the matching part of the troubleshooting chapter

#### Scenario: Step links its chapter

- **WHEN** a step needs more than the walkthrough says, such as a second connection
- **THEN** the step links the chapter that explains it

#### Scenario: README points to the walkthrough

- **WHEN** a user reads the quick start in `README.md`
- **THEN** it links the chapter "Getting started"

### Requirement: Chapters explain before they list

Every written chapter SHALL start with what its part is for and when the user needs it, and SHALL
show at least one worked example with the real output before any reference table. The chapter on
tools and permissions SHALL show reading a project in stages as a sequence of tool calls with their
answers, and at least three permission examples with what each means for the AI. The troubleshooting
chapter SHALL be organised by what the user sees, in the AI client and on the command line.

#### Scenario: Reference table without context

- **WHEN** a chapter has a reference table
- **THEN** an explanation and a worked example come before it

#### Scenario: Permission examples

- **WHEN** a user reads the permission examples
- **THEN** each example shows the `permissions.json` content and states in one sentence what the AI
  may and may not do with it

### Requirement: Screenshots in the manual

The manual SHALL contain screenshots of what the user sees, stored under `docs/manual/images/`:
the terminal for command-line steps and an AI-client chat view for tool calls. A chat view SHALL be
captioned as an illustration made from real tool calls and results, and SHALL not imitate the look
or branding of a specific AI product.

#### Scenario: Every image referenced and present

- **WHEN** the documentation tests run
- **THEN** every image a chapter references exists, and every file in `docs/manual/images/` is
  referenced by a chapter or the README

#### Scenario: Screenshot readable without the image

- **WHEN** a chapter shows a screenshot
- **THEN** the image has alternative text that says what it shows, and any command in it also
  appears as text in the chapter

### Requirement: Screenshots are reproducible

Screenshots SHALL be generated from real runs of `polarion-mcp` against the Polarion simulator, with
simulator names replaced by the manual's placeholders. One documented command SHALL regenerate all
of them.

#### Scenario: Regenerate

- **WHEN** a developer runs the documented command on Windows with the development certificate
  trusted
- **THEN** every screenshot in `docs/manual/images/` is written anew, and running it twice gives the
  same files

#### Scenario: Screenshot is stale

- **WHEN** the server's output for a screenshotted command changes and the screenshots were not
  regenerated
- **THEN** the full integration test set fails and names the stale screenshot

### Requirement: Manager chapters written

When the tray Manager is delivered, the manual SHALL describe it: the chapter on approvals SHALL be
written, and the chapters on connections, projects, tools and permissions, MCP clients and the
activity log SHALL describe the Manager next to the command line, with screenshots of the real app
made from example data with placeholders only.

#### Scenario: No placeholder line left for the Manager

- **WHEN** Change 4 is merged
- **THEN** no chapter contains "Follows with the tray Manager (Change 4)."

#### Scenario: Manager screenshot

- **WHEN** a chapter shows a view of the Manager
- **THEN** the screenshot comes from the real app rendered with example data, and shows only
  placeholders
