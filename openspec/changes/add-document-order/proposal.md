# Proposal

## Why

Requirements in Polarion live in documents (LiveDocs) with chapters and an order. The AI can already
read all requirements of a document: `polarion_list_documents`, then `polarion_list_requirement_ids`
with `document`, then `polarion_get_requirements`. But the IDs come back sorted by ID, and the
chapter headings are dropped, although the server already reads the document parts in document
order (including the headings) to apply the filter. The AI therefore cannot answer "what is in
chapter 3" or review a specification in reading order.

## What Changes

- `polarion_list_requirement_ids` with `document` returns the IDs in document order instead of by
  ID. Without `document` nothing changes.
- New optional parameter `outline` (true/false, default false), only offered together with
  `document`: the answer then also contains the chapter headings in order, each with its level and
  plain-text title, between the IDs they head. Headings count neither toward `total` nor toward
  the page size.
- No new tool, no new REST call: the document parts are read already. Still GET only.

## Capabilities

### Modified Capabilities

- `requirement-tools`: "Requirement ID list" – document order and outline.

## Impact

- `src/PolarionMcp.Core/Tools/RequirementTools.cs` (`DocumentRequirementIdsAsync`, the ID list
  answer), `ToolCatalog.cs` (schema and description).
- Simulator: document parts with more than one heading level.
- Tests: `RequirementToolTests`, `StdioTests`, `ContractTests`; manual chapter 6.
- Response budget: headings take room in the answer; the cursor stays valid across pages.

## Out of scope

- Text paragraphs, images and tables of a document.
- Writing into documents (moving requirements, new chapters).
