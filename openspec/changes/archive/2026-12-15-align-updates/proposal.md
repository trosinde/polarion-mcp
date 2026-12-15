# Proposal

## Why

All MCP servers of the family (AzDO, SonarQube, Dependency-Track, Polarion, ServiceNow, Outlook, Intranet) shall find,
offer and install updates the same way. Polarion MCP sets the form: GitHub releases of its own repository, the
prerelease channel follows the installed version, a silent check at start, an offer in the footer, a yes/no question,
running server instances exit before the files are swapped, and the Manager restarts in the tray. The only gap here is
that a Manager running for days checks only once, at start.

## What changes

- The installed Manager checks again every six hours while it runs, silently, with the result in the footer.
- The manual says so and names the prerelease channel.

## Impact

- `src/PolarionMcp.Manager/App.xaml.cs`, `docs/manual/03-installation.md`.
- Spec `packaging` (still in the open change `add-windows-packaging`): this change adds the requirement
  "Update check schedule".
