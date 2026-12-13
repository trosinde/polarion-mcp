# Spike: how does the real Polarion deliver document headings?

Answers design D4 before implementation. Run it on a machine that can reach the company Polarion
(for example with GitHub Copilot in agent mode on the company laptop). The spike only reads (GET),
and it writes nothing to Polarion.

## Question

Are the chapters of a LiveDoc delivered as document parts of type `heading` (with `level`), as in
`tests/fixtures/document-parts.json`, or as parts of type `workitem` whose work item has a type such
as `heading`? Or both?

## Inputs

| Variable | Value |
|---|---|
| `POLARION_SPIKE_URL` | any Polarion address of the server, also a project page |
| `POLARION_SPIKE_TOKEN` | a personal access token with read access to the project |
| `POLARION_SPIKE_PROJECT` | a project ID with LiveDocs |
| `POLARION_SPIKE_DOCUMENT` | optional: one document as `space/ID` (otherwise the first documents of the project) |
| `POLARION_SPIKE_DOCUMENTS` | optional: how many documents, default 3 |

## Run

```powershell
git switch change/propose-document-order
$env:POLARION_SPIKE_URL = "https://polarion.example.local/polarion"
$env:POLARION_SPIKE_PROJECT = "PROJ-X"
$env:POLARION_SPIKE_TOKEN = [Net.NetworkCredential]::new("", (Read-Host -AsSecureString "Token")).Password
dotnet test --project tests/PolarionMcp.Tests -c Release --filter-method "*Spike_how_documents_deliver_headings*"
Get-Content "$env:TEMP\polarion-document-spike.txt"
Remove-Item Env:POLARION_SPIKE_TOKEN
```

Without the variables the test is skipped, so CI is not affected.

## What the spike does

`LivePolarionTests.Spike_how_documents_deliver_headings`:

1. Adds the connection like a user, with the project named.
2. Lists the documents (`polarion_list_documents`), or takes `POLARION_SPIKE_DOCUMENT`.
3. Reads the parts of each document (`…/documents/{doc}/parts`).
4. Counts the part types and the heading levels, and reads the `type` of every referenced work item.
5. Writes counts only, with no titles, texts or IDs, to the test output and to
   `%TEMP%\polarion-document-spike.txt`, and fails if any request other than GET was sent.

## Result

The last lines read for example:

```text
document 1: 214 parts [heading=12, workitem=198, normal=4] headings by level [L1=3, L2=9] work item types [systemRequirement=150, testCase=48]
verdict: heading parts 36, work items of a heading type 0 → parts of type heading (as in the example answer)
```

| Verdict | Consequence for the implementation |
|---|---|
| parts of type heading | D2 as written |
| work items of type heading | headings are recognised by work item type, not by part type; the type ID goes into D2 |
| both forms | support both; a work item of a heading type is never counted as a requirement |
| no headings found | try a document with chapters (`POLARION_SPIKE_DOCUMENT`) |

Paste the report file into the pull request of this change. It contains counts only.
