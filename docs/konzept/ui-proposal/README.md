# Polarion MCP Manager – UI proposal

Interactive design: https://claude.ai/artifact/59BDwALXFur72FJQSSUV4X

This folder holds the source of the eight views as Claude Design artboards (`*.dc.html`, layout in `canvas.json`).
They are a reference for the WPF implementation (change `add-tray-manager`), not shipped code, and do not render
stand-alone. All numbers, project and field names are example data.

| File | View |
| --- | --- |
| `Main.dc.html` | 1 · Overview |
| `Connections.dc.html` | 2 · Connections & tokens: projects per connection, "Add project", access tiles with drill-down (change `connection-projects-access`) |
| `Projects.dc.html` | 3 · Projects & fields |
| `Tools.dc.html` | 4 · Tools & permissions |
| `Clients.dc.html` | 5 · Connect MCP clients, one card per tool with a CLI \| Desktop toggle (change `unify-client-setup`; same page as in the AzDO MCP Manager) |
| `Log.dc.html` | 6 · Log |
| `Tray.dc.html` | 7 · Tray menu & approval window (Phase 2 field changes) |
| `Setup.dc.html` | 8 · Installation & first start |
