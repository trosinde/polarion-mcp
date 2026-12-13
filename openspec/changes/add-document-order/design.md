# Design

## D1 Order

`DocumentRequirementIdsAsync` keeps the order of the document parts and drops the final
`Sort(CompareIds)`. A work item referenced twice keeps its first position. The query that applies
`type`, `status`, `query` and `changedSince` only decides which IDs stay; it does not reorder them.

## D2 Headings

Document parts of type `heading` carry `content` (HTML) in the example answer
`tests/fixtures/document-parts.json`. The level is the number of the heading tag in the content (`<h2>` is 2);
a `level` attribute is used only if there is no tag. With `outline` true, the answer list holds, in document order,
the IDs as strings and the headings as objects `{"heading": "<plain text>", "level": <n>}`.

A heading is kept only if a requirement that passes the filters follows before the next heading of
the same or a higher level, so filters do not leave empty chapters. Heading text goes through the
same HTML → plain text conversion as rich text fields.

## D3 Paging

The cursor counts requirements only. A page starts with the headings that lead to its first ID
(the path of open chapters), so each page can be read on its own. The cursor hash includes
`outline`.

## D4 Result of the spike on a real instance

Checked on 3 LiveDocs of a company server (GET only, counts only): chapters are document parts of type
`heading`, and each of them also has a `workItem` reference (the chapter is a work item too). Part types seen:
`heading`, `workitem`, `normal`, `toc`, `table`, `pagebreak`. Two findings shape the implementation:

- Without `fields[document_parts]=@all` the server sends only the part IDs: no type, no content, no
  `workItem` reference. The parts are therefore always read with all fields (this also makes the existing
  `document` filter work there).
- A heading part has no `level`; the level is in the heading tag of the content (D2).

Parts of type `heading` are never taken as requirements, although they reference a work item.
