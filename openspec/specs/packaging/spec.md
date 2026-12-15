# packaging Specification

## Purpose
How Polarion MCP is installed, released and kept up to date: setup, portable zip, signed releases and updates from the GitHub releases of this repository.

## Requirements

### Requirement: Update check schedule
The installed Manager SHALL check for updates silently at start and again every six hours while it runs, and SHALL
show the result only in the footer of the main window. It SHALL never install an update without the user's
confirmation. The portable zip and development builds SHALL NOT check.

#### Scenario: Release while the Manager runs
- **WHEN** the Manager has been running for a day and a newer release appears
- **THEN** within six hours the footer shows "Update to <version> available" and nothing is installed until the user confirms

#### Scenario: Portable copy
- **WHEN** the Manager runs from the portable zip
- **THEN** it never checks for updates and the footer shows "Portable"
