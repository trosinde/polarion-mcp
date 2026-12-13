# Proposal

## Why

The README reads like a developer note: a quick start of PowerShell commands (`Set-Alias`,
`connection add`, `project types`, `claude mcp add`), a tool table and a technical safety list. Since
`v0.2.0` there is a setup and a Manager that does all of this without a command line. The README of
AzDO MCP, the template of the MCP server family, starts from what the user gains and sets up
everything in the Manager. The owner asked for the same here.

## What Changes

- `README.md` follows the README of AzDO MCP: title and one-line promise, a screenshot of the
  Manager, a short introduction, "Why Polarion MCP" with four features and a screenshot each, "Before
  and after", "Get started" in four steps in the Manager (setup, connection, projects, MCP clients,
  test question), "Learn more", "Roadmap" and "Project".
- No PowerShell in the README. The command line stays in the manual.
- The tool table moves out of the README; "Learn more" links the tools chapter of the manual.
- The manual's "Getting started" walks through the setup and the Manager instead of PowerShell
  commands; chapters 4 and 5 keep the command line.

## Capabilities

### Modified Capabilities

- `user-documentation`: "README from the user's view" gets the sections of the family's README,
  "README without commands" is new, and "Getting-started walkthrough" uses the Manager.

## Impact

- `README.md`, `docs/manual/02-getting-started.md`, `openspec/specs/user-documentation/spec.md` (after archive).
- No code change. `DocumentationTests` keep checking images, alternative texts, placeholders and the
  link to "Getting started".
