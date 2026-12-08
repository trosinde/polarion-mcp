# integration-tests Specification

## Purpose
End-to-end tests of every offered MCP tool against the Polarion simulator, called over stdio of
`polarion-mcp.exe` as an AI client calls them. They cover the instance variants, faults and large
projects.

## Requirements

### Requirement: Tools called over stdio

The integration tests SHALL start `polarion-mcp.exe --stdio` as a separate process with its own data
folder. The folder SHALL hold a connection to the simulator, the token encrypted with DPAPI, and the
tools allowed. The tests SHALL speak only JSON-RPC over stdin and stdout, and SHALL check that stdout
carries nothing else.

#### Scenario: Every offered tool called

- **WHEN** the fast set runs
- **THEN** every tool in the answer to `tools/list` is called at least once with a successful result
- **AND** at least once with an error result

#### Scenario: Staged reading

- **WHEN** a test reads the IDs of `SIM_MEDIUM` page by page with `polarion_list_requirement_ids`
- **AND** it reads them in packages of 200 with `polarion_get_requirements`
- **AND** it reads their links with `polarion_get_links`
- **THEN** it gets all 2000 requirements once each, with the requested fields
- **AND** no answer exceeds the response budget

### Requirement: Detection and variants end to end

For every simulator variant, the integration tests SHALL check that the capability detection and the
requirement type mapping find what the variant offers, and that `tools/list` and the tool results
follow from that.

#### Scenario: Instance before Polarion 2512

- **WHEN** the server runs against the simulator in version `2410`
- **THEN** `polarion_list_fields` still returns the fields of `sysReq`, derived from sample
  requirements

#### Scenario: Bulk read off

- **WHEN** the server runs against the simulator with bulk read off
- **THEN** `polarion_get_requirements` with 20 IDs still returns 20 requirements

#### Scenario: Document list off

- **WHEN** the server runs against the simulator with document list off
- **THEN** `tools/list` does not contain `polarion_list_documents`

#### Scenario: Requirement types per project

- **WHEN** the server has detected the types of `SIM_SMALL` and `SIM_MEDIUM`
- **THEN** the server instructions name `softwareRequirement, sysReq` for `SIM_SMALL` and
  `customerRequirement` for `SIM_MEDIUM`
- **AND** `polarion_list_requirement_ids` returns no `testCase` or `changeRequest` work item

#### Scenario: Restricted token

- **WHEN** the server uses the token "sim-token-restricted"
- **THEN** `polarion_list_projects` does not list `SIM_HIDDEN`
- **AND** a link from `SIM_SMALL` into `SIM_HIDDEN` is left out of `polarion_get_links` and named in
  `notes`

### Requirement: Faults end to end

The integration tests SHALL set faults in the simulator and check the result the AI client gets,
as the polarion-adapter spec defines it.

#### Scenario: 429 once

- **WHEN** the simulator answers the next work item call with 429 and `Retry-After: 1`
- **THEN** the tool call succeeds

#### Scenario: 503 twice

- **WHEN** the simulator answers two calls in a row with 503
- **THEN** the tool result is an error with "503 Polarion unavailable – try again later"
- **AND** the server keeps answering later calls

#### Scenario: Expired token

- **WHEN** the simulator runs with the expired token variant
- **THEN** the tool result is an error with "401 Token expired or invalid"

#### Scenario: Dropped connection

- **WHEN** the simulator drops the connection of a work item call
- **THEN** the tool result is an error with "Server unreachable"

### Requirement: Nothing secret, nothing written

In every integration test run, the token SHALL NOT appear in stdout, stderr, tool results or the
audit log. The simulator's request log SHALL show only GET requests.

#### Scenario: Token check after the run

- **WHEN** a run has finished
- **THEN** a scan of stdout, stderr, the audit log and the data folder finds the token nowhere in
  plain text
- **AND** the request log of the simulator holds only GET requests

### Requirement: Fast set and full set

The integration tests SHALL come in a fast set and a full set.

- The fast set runs in the required check and finishes within 5 minutes on `windows-latest`. It
  uses `SIM_SMALL` and `SIM_MEDIUM` and the faults without long delays.
- The full set adds `SIM_LARGE`, every variant and the slow answer beyond the 30 second call timeout.

#### Scenario: Large project

- **WHEN** the full set reads all IDs of `SIM_LARGE` with `polarion_list_requirement_ids` and the
  cursor
- **THEN** it gets 10 000 distinct IDs
- **AND** every answer stays within the response budget

#### Scenario: Slow answer

- **WHEN** the full set makes the simulator answer a work item call after 35 seconds
- **THEN** the tool result is an error with "Polarion did not answer within 30 s"

### Requirement: Platform

The stdio tests SHALL run on Windows. On other systems, and when the development certificate is not
trusted, they SHALL be skipped, and the skip reason SHALL say why.

#### Scenario: Certificate not trusted

- **WHEN** the integration tests run on Windows without a trusted development certificate
- **THEN** the stdio tests are skipped with "Run 'dotnet dev-certs https --trust' once to run the
  integration tests"
