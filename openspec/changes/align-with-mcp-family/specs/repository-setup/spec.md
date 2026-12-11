## ADDED Requirements

### Requirement: Setup command for a local session
The command `/setup-repository` SHALL exist in `.claude/commands/` like in Intranet MCP and Outlook MCP: it checks
`gh auth` and admin rights, runs `build/Setup-Repository.ps1 -WhatIf`, applies only after the owner's OK and ends
with `build/Test-RepositorySetup.ps1`.

#### Scenario: Audit after the alignment
- **WHEN** the owner runs `/setup-repository` after this change is merged
- **THEN** the dry run lists no change and every audit line reads `OK`

#### Scenario: Missing admin rights
- **WHEN** `gh api repos/trosinde/polarion-mcp --jq .permissions.admin` prints `false`
- **THEN** the command stops before the dry run and says that admin rights are needed
