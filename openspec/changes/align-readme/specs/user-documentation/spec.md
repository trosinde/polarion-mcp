## MODIFIED Requirements

### Requirement: README from the user's view

`README.md` SHALL describe Polarion MCP from the user's view, in English, with the sections of the AzDO MCP README in
this order: title with promise and Manager screenshot; introduction; "Why Polarion MCP Manager" with one screenshot
per feature; "Before and after"; "Get started"; "Learn more"; "Roadmap"; "Project".

#### Scenario: Status matches the state

- **WHEN** a release is published
- **THEN** the introduction links the newest release and the roadmap lists what that release contains under "Done"

#### Scenario: Tools listed

- **WHEN** a tool is offered by the server
- **THEN** the tools chapter of the manual names it, and "Learn more" in the README links that chapter

### Requirement: Getting-started walkthrough

The chapter "Getting started" SHALL lead a first-time user from the setup to the first answer in an AI client,
in the Manager: install, connection, projects and requirement types, "MCP clients", first question. Each step
SHALL say what to do, why and what the user sees, show a screenshot of the Manager where there is one, and link
the chapter that explains it in depth.

#### Scenario: Walkthrough is complete

- **WHEN** a user follows the chapter from the top
- **THEN** every setting they need is in the chapter itself or one link away, in
  the order they need it

#### Scenario: Unexpected result

- **WHEN** a step's result differs from the screenshot, for example the token test fails
- **THEN** the step names the likely cause and links the matching part of the troubleshooting chapter

#### Scenario: Step links its chapter

- **WHEN** a step needs more than the walkthrough says, such as a second connection
- **THEN** the step links the chapter that explains it

#### Scenario: README points to the walkthrough

- **WHEN** a user reads "Get started" in `README.md`
- **THEN** it links the chapter "Getting started"

## ADDED Requirements

### Requirement: README without commands

"Get started" in `README.md` SHALL use only the setup and the Manager: install, connection, projects, MCP clients and
a test question. The README SHALL contain no command-line commands; the command line stays in the manual.

#### Scenario: Setup instead of commands

- **WHEN** a user reads "Get started"
- **THEN** every step is done in the setup or the Manager, the section links "Getting started" in the manual, and the
  README contains no PowerShell block
