# approval-flow Specification

## Purpose
Calls in mode "Ask" are approved or denied by the user in Polarion MCP Manager over a local pipe reachable only by the current user; the same channel registers server instances and carries pause, resume and reload.

## Requirements

### Requirement: Local user-only channel

Server instances and the Manager SHALL talk over a named pipe whose name contains the current user's
SID and whose ACL allows only that user. No network port SHALL be opened.

#### Scenario: Other user cannot connect

- **WHEN** a process of another Windows user tries to open the pipe
- **THEN** access is denied

### Requirement: Approval request

For a call in mode "Ask" the server SHALL send the Manager the client name, tool, connection,
project and a short summary (for example "Claude Code wants to read 200 requirements in XPR_FW") and
SHALL wait for the answer before calling Polarion. "Allow" runs the call, "Deny" returns "Denied by
the user".

#### Scenario: Approved

- **WHEN** the Manager answers "Allow"
- **THEN** the call runs and is logged with its result

#### Scenario: Denied

- **WHEN** the Manager answers "Deny"
- **THEN** the tool returns "Denied by the user" and the audit record result is "denied"

### Requirement: Approval timeout

A request without an answer SHALL be denied after 2 minutes with "No answer – denied", and the
Manager SHALL be told to withdraw it.

#### Scenario: No answer

- **WHEN** 2 minutes pass without a decision
- **THEN** the call fails with "No answer – denied"

### Requirement: Manager not running

If the Manager cannot be reached within 2 seconds, calls in mode "Ask" SHALL be denied with "Polarion
MCP Manager not running – approval not possible"; calls in mode "Allowed" SHALL run without the
Manager.

#### Scenario: Manager closed

- **WHEN** no Manager runs and a tool in mode "Ask" is called
- **THEN** the call fails with "Polarion MCP Manager not running – approval not possible"

### Requirement: Instance registration

Each server instance SHALL register with the Manager (client name, process ID, start time, last call)
when the Manager is reachable, and SHALL register again within 10 seconds after a Manager starts
later.

#### Scenario: Manager started after the client

- **WHEN** the Manager pipe host starts while two server instances run
- **THEN** within 10 seconds the host lists both instances

### Requirement: Pause and reload

The Manager SHALL be able to pause all instances (every call fails with "Paused by the user"), resume
them, and make them reload the configuration.

#### Scenario: Paused

- **WHEN** the Manager pauses the instances and a client calls `polarion_list_projects`
- **THEN** the call fails with "Paused by the user" until the Manager resumes

### Requirement: Changes in the approval request
An approval request of a write tool SHALL carry every change as item, field, old and new value, each
value cut at 200 characters, and the approval window SHALL list them. The values SHALL NOT be written to
the audit log.

#### Scenario: Change list
- **WHEN** a write call asks for approval
- **THEN** the window shows one line per change, such as "XPR-12 · status: open → done"
