# Tasks

## 1. Check the real instance

- [x] 1.1 Spike `LivePolarionTests.Spike_how_documents_deliver_headings`, specified in `spike.md`. Verify: skipped without the variables, CI green
- [x] 1.2 Spike run against the company Polarion (`spike.md`): headings are parts of type `heading` with a work item reference; parts need `fields[document_parts]=@all`; level from the content tag (D4). Verify: verdict for D4

## 2. Server

- [x] 2.1 Document order for `document` (D1). Verify: `RequirementToolTests.Document_order_*`
- [x] 2.2 `outline` with headings, filter-aware (D2). Verify: `RequirementToolTests.Outline_*`
- [x] 2.3 Paging with headings and cursor hash (D3). Verify: `RequirementToolTests.Outline_paging_*`
- [x] 2.4 Schema: `outline` only with the document list, description names the order. Verify: `ToolCatalogTests`

## 3. Simulator, docs, checks

- [x] 3.1 Simulator: several heading levels per document. Verify: `StdioTests` reads an outline over stdio
- [x] 3.2 Manual chapter 6: reading a document in order. Verify: `DocumentationTests`
- [ ] 3.3 `openspec validate --all --strict`, CI green. Verify: pull request checks
