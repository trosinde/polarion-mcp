# mcp-server Specification

## Purpose
`polarion-mcp --stdio` serves the Polarion tools to MCP clients: filtered tool listing, project selection, server instructions, error results instead of crashes, and live reload of the configuration.

## Requirements

### Requirement: Stdio transport

The server SHALL be started as `polarion-mcp.exe --stdio` and SHALL speak MCP (JSON-RPC 2.0) on stdin
and stdout. Nothing other than protocol messages SHALL be written to stdout; diagnostics go to stderr
and the log folder.

#### Scenario: Initialize handshake

- **WHEN** a client sends `initialize` followed by `notifications/initialized`
- **THEN** the server answers with the name `polarion-mcp`, its version and the `tools` capability

#### Scenario: No stdout noise

- **WHEN** the server starts with no connection configured
- **THEN** stdout contains only valid JSON-RPC messages, the problem is written to stderr, and the
  server instructions say that no Polarion connection is set up yet

#### Scenario: Unknown arguments

- **WHEN** the executable is started without arguments or with an unknown command
- **THEN** it prints the usage to stderr and exits with code 2

### Requirement: Tool listing

The server SHALL answer `tools/list` with every tool that is available and not blocked everywhere
(see `tool-permissions` and `capability-detection`), each with name, English description and JSON
input schema. Tool names SHALL start with `polarion_`.

#### Scenario: System tools listed

- **WHEN** one connection with readable projects is configured and a client calls `tools/list`
- **THEN** the result contains `polarion_list_projects` and `polarion_ping` with their schemas

### Requirement: Project selection

Every tool that works on a project SHALL take a `project` argument with a Polarion project ID. Its
schema SHALL list the IDs of the visible readable projects as allowed values. Matching SHALL be
case-insensitive. When the same project ID exists in several connections, the argument SHALL take
the form `<connection short name>/<project ID>`.

#### Scenario: Known project

- **WHEN** a tool is called with `project="xpr_fw"` and connection `POLARION` has project `XPR_FW`
- **THEN** the call runs against `XPR_FW` with the token of `POLARION`

#### Scenario: Unknown project

- **WHEN** a tool is called with `project="NOPE"`
- **THEN** the call fails with "Unknown project “NOPE”. Available: …" listing the visible project
  IDs, and nothing is sent to Polarion

#### Scenario: Same project ID in two connections

- **WHEN** connections `PROD` and `TEST` both have project `XPR_FW` and a tool is called with
  `project="XPR_FW"`
- **THEN** the call fails with "Project “XPR_FW” exists in several connections. Use PROD/XPR_FW or
  TEST/XPR_FW."

### Requirement: Server instructions

The instructions sent at `initialize` SHALL list each connection with its short name and each
visible readable project as "<project ID> = <project name> (<connection>)" followed by its
requirement types, and SHALL tell the AI to pass a named project ID directly as `project` and to read
in stages (IDs, then fields, then links). They SHALL contain no token and no server URL.

#### Scenario: Instructions list projects

- **WHEN** connection `POLARION` has the visible projects `XPR_FW` ("XPR Firmware") and `LAB`
- **THEN** the instructions contain "XPR_FW = XPR Firmware (POLARION)" and "LAB = …"

#### Scenario: Hidden project left out

- **WHEN** project `LAB` is marked not visible
- **THEN** the instructions and the `project` schema do not contain `LAB`

#### Scenario: Requirement types named

- **WHEN** `XPR_FW` has the requirement types `sysReq` and `softwareRequirement`
- **THEN** the line of `XPR_FW` ends with "requirement types: softwareRequirement, sysReq"

### Requirement: Error reporting

A failed tool call SHALL return an MCP tool result with `isError: true` and a short English message,
and SHALL NOT end the server. Error texts SHALL never contain a token, an Authorization header or an
encrypted blob.

#### Scenario: Error does not stop the server

- **WHEN** a tool call fails with an exception inside the tool
- **THEN** the client gets a tool error and the next call is served normally

#### Scenario: Token not echoed

- **WHEN** Polarion answers with an error body that repeats the Authorization header
- **THEN** the tool error and the log contain `***` instead of the token

### Requirement: Configuration reload

The server SHALL pick up changes to connections, project settings and permissions before the next
tool call without a restart. When the visible projects, the available tools or their schemas change,
it SHALL send `notifications/tools/list_changed`.

#### Scenario: Connection added while running

- **WHEN** `polarion-mcp.exe connection add` adds a connection while a server instance runs
- **THEN** the next call of that instance can use the new connection's projects, and the instance
  sends `notifications/tools/list_changed`
