## ADDED Requirements

### Requirement: Write limit
`settings.json` SHALL accept `writeLimit`, the most requirements or links one write call may change,
between 1 and 1000, default 100. A value out of range SHALL use the default and warn on stderr.

#### Scenario: Write limit out of range
- **WHEN** `writeLimit` is 5000
- **THEN** the server uses 100 and writes a warning to stderr
