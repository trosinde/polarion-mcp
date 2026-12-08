# contract-tests Specification

## Purpose
Keeps the REST client, the in-process fake and the simulator in line with the Polarion REST API as
Siemens specifies it. Example responses and simulator answers are checked against a contract schema
taken from the OpenAPI specification.

## Requirements

### Requirement: Contract schema

The repository SHALL contain a contract schema in `tests/fixtures/`. It SHALL describe, for every REST
endpoint the server calls, the answer bodies the server reads. It SHALL be taken from the Siemens
OpenAPI specification and name the Polarion version and the date of the specification it follows.

#### Scenario: Endpoint without schema

- **WHEN** the server calls an endpoint that has no entry in the contract schema
- **THEN** the contract test "every called endpoint has a schema" fails and names the endpoint

### Requirement: Example responses

`tests/fixtures/` SHALL hold at least one example response per endpoint in the contract schema, as a
JSON file that names its endpoint. Each example SHALL be valid against the contract schema, and the
REST client and the tools SHALL read it without error.

The examples SHALL contain no real server URL, token, name or customer data.

#### Scenario: Invalid example

- **WHEN** an example misses a member that the contract schema requires
- **THEN** the contract test fails and names the file and the JSON path of the member

#### Scenario: Example read by the tools

- **WHEN** the example of the work item list is served to `polarion_get_requirements`
- **THEN** the tool returns the requirements of the example with the requested fields

### Requirement: Probe output becomes an example

An anonymised answer from the `probe` command SHALL become a new example by copying the file into
`tests/fixtures/`, with no change to code.

#### Scenario: New example from the company instance

- **WHEN** an anonymised probe answer for `linked-workitems` is copied into `tests/fixtures/`
- **THEN** the contract tests check it against the schema at the next run

### Requirement: Simulator answers follow the contract

A test SHALL call every endpoint of the simulator in every variant and check every 2xx and error
answer against the contract schema.

#### Scenario: Simulator drifts

- **WHEN** the simulator leaves out a member that the contract schema requires
- **THEN** the test fails and names the endpoint, the variant and the JSON path
