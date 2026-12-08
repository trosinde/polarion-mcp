# 9. Troubleshooting

Start with `polarion-mcp connection test POLARION`: it shows whether the server answers, which
interface and features it found, the token status and the readable projects. The AI can run the
same check with `polarion_ping`.

## Messages in tool results

| Message | Cause | What to do |
|---|---|---|
| 401 Token expired or invalid | Polarion refused the token | create a new token in Polarion, then `connection set-token` |
| 403 No access | the token may not read this project or item | ask the Polarion administrator for read rights |
| 404 Not found | project, requirement or document does not exist | check the ID; `polarion_list_projects` lists the projects |
| 429 Polarion is busy – try again later | Polarion limits the request rate | the server retried once; wait and ask again |
| 503 Polarion unavailable – try again later | Polarion is down or in maintenance | the server retried once; try again later |
| Polarion did not answer within 30 s | a call took longer than 30 seconds | narrow the request, for example fewer IDs or fields |
| Server unreachable | no connection: network, VPN, proxy, certificate | open the Polarion URL in a browser on the same machine |
| Token not readable – please replace it | the token file is missing or belongs to another Windows user | `connection set-token` |
| Not supported by POLARION: … | the instance lacks the feature, for example the document list | nothing; the tool is not offered for that connection |
| Polarion REST API not available on this server | the REST API is switched off or the URL is wrong | check the URL (ending in `/polarion`); ask the administrator to enable the REST API |
| Unknown project “…” | no connection has a project with this ID | `polarion_list_projects` lists the available IDs |
| No access to … / No read access to … | the project is hidden, or the token can no longer read it | `connection test` refreshes the rights |
| Tool blocked | `permissions.json` blocks the tool | [chapter 5](05-tools-and-permissions.md) |
| Polarion MCP Manager not running – approval not possible | the permission is Ask and the Manager is not running | [chapter 6](06-approvals.md) |

## No requirements returned

The project has no requirement types, or the wrong ones. Check them with
`polarion-mcp project types POLARION/PROJ-X` and set them with `--set`
([chapter 4](04-projects-and-requirement-types.md)).

## A tool is missing

The detection did not find the feature at this instance. `connection test` lists each feature with
"yes", "no" or "?". A feature switched on later in Polarion is found at the next `connection test`
or server start.

## The AI client shows no Polarion tools

- Check the path to `polarion-mcp.exe` in the client configuration ([chapter 7](07-mcp-clients.md)).
- Run `polarion-mcp.exe --version` in a terminal.
- The server writes its diagnostics to stderr; most clients show them in their MCP log.

## Sending details for an unknown instance

When the detection gets something wrong, `probe` collects anonymised evidence:

```powershell
polarion-mcp probe POLARION --out probe-results
```

It sends only GET requests and replaces IDs, names, texts, URLs and dates. Check the files before you
share them.
