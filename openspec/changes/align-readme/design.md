# Design

## D1 Template

AzDO MCP `README.md` (state of AzDO-mcp pull request 7) is the template. Section names, order and tone
are taken over; product, server name, tools, screenshots and the roadmap are those of Polarion MCP.

## D2 Screenshots

AzDO MCP keeps README pictures in `docs/assets`. Here the Manager screenshots are rendered by the
Windows UI tests into `docs/manual/images` and checked by `DocumentationTests`; the README uses
those (`manager-overview.png`, `manager-connections.png`, `manager-permissions.png`,
`manager-clients.png`, `manager-log.png`), so no second copy can go stale.

## D3 Get started

The steps name only what the user does in the setup and the Manager. "Getting started" in the manual
stays the detailed walkthrough and is linked from the section.
