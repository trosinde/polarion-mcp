# server-settings Specification

## Purpose
The per-user `settings.json` of the server (response budget), its defaults and validation.

## Requirements

### Requirement: Settings file

Server settings SHALL be stored in `settings.json` next to `connections.json`. The file SHALL hold
`responseBudgetChars` (default 60 000, allowed 10 000 to 500 000). A missing file SHALL mean
defaults; an unreadable file or a value out of range SHALL use the default and write a warning to
stderr. A changed value SHALL apply from the next tool call without restart. Polarion MCP Manager
SHALL edit the value (Change 4).

#### Scenario: No settings file

- **WHEN** `settings.json` does not exist
- **THEN** the response budget is 60 000 characters

#### Scenario: Value out of range

- **WHEN** `responseBudgetChars` is 500
- **THEN** the budget is 60 000 and stderr shows "settings.json: responseBudgetChars must be between
  10000 and 500000 – using 60000"

#### Scenario: Changed while running

- **WHEN** `responseBudgetChars` is changed to 20 000 while a server runs
- **THEN** the next tool call of that server uses 20 000
