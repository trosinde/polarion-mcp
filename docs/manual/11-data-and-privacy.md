# 11. Data and privacy

Polarion MCP handles two kinds of sensitive data: your Polarion token and your requirements. In
short: the token is stored encrypted for your Windows user and never leaves your computer except
towards Polarion; requirements are not stored at all, they pass straight from Polarion to the AI
client that asked. This chapter shows the details, so you can answer the questions of your IT or
data protection officer.

## What is stored where

Everything lives in your user profile, in `%LOCALAPPDATA%\PolarionMcpData\`:

| File | Content |
|---|---|
| `connections.json` | connections, detection results, project settings and requirement types – no tokens |
| `permissions.json` | permission modes (optional) |
| `settings.json` | server settings such as the response budget (optional) |
| `secrets\<id>.bin` | the token of a connection, encrypted |
| `logs\audit-<date>.jsonl` | activity log, metadata only, kept 30 days |
| `changes\<job ID>.bin` | old and new values of a change, for undo; encrypted, kept 30 days |

Nothing is written to the program folder, to other users' profiles or to the machine's settings.

## Tokens

- Encrypted with Windows DPAPI for your Windows user. Another user, or a copy of the file on another
  machine, cannot decrypt it.
- Entered without echo or piped in, never as a command-line argument.
- Never written in plain text, never in the activity log, never in a tool result and never in an MCP
  client configuration. Error texts from Polarion are scrubbed before they reach the AI.

## Requirements

- The server keeps no cache and no index of your requirements. Every answer comes fresh from
  Polarion and goes only to the MCP client that asked.
- The read tools send only HTTP GET requests. Only `polarion_update_fields`, `polarion_set_links`,
  `polarion_create_requirements` and `polarion_delete_requirements` change data, and only in projects with writing switched on.
- The values a change replaced are kept for undo, encrypted with DPAPI for your Windows user, and
  deleted after 30 days.
- What the AI client does with an answer – for example sending it to a language model – is governed
  by that client and your organisation's rules for it.

## Activity log

Metadata only: time, client, tool, connection, project, duration, outcome and item count. No field
values, no requirement texts, no tokens.

## Removing your data

Delete `%LOCALAPPDATA%\PolarionMcpData\`, or remove single connections with
`polarion-mcp connection remove`.
