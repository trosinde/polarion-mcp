# Tasks

## 1. Check the real instance

- [ ] 1.1 `probe` on a real server: how headings appear in document parts (D4). Verify: anonymised answer in `tests/fixtures`

## 2. Server

- [ ] 2.1 Document order for `document` (D1). Verify: `RequirementToolTests.Document_order_*`
- [ ] 2.2 `outline` with headings, filter-aware (D2). Verify: `RequirementToolTests.Outline_*`
- [ ] 2.3 Paging with headings and cursor hash (D3). Verify: `RequirementToolTests.Outline_paging_*`
- [ ] 2.4 Schema: `outline` only with the document list, description names the order. Verify: `ToolCatalogTests`

## 3. Simulator, docs, checks

- [ ] 3.1 Simulator: several heading levels per document. Verify: `StdioTests` reads an outline over stdio
- [ ] 3.2 Manual chapter 6: reading a document in order. Verify: `DocumentationTests`
- [ ] 3.3 `openspec validate --all --strict`, CI green. Verify: pull request checks
