## MODIFIED Requirements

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
