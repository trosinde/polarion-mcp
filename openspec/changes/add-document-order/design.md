# Design

## D1 Order

`DocumentRequirementIdsAsync` keeps the order of the document parts and drops the final
`Sort(CompareIds)`. A work item referenced twice keeps its first position. The query that applies
`type`, `status`, `query` and `changedSince` only decides which IDs stay; it does not reorder them.

## D2 Headings

Document parts of type `heading` carry `level` and `content` (HTML) in the example answer
`tests/fixtures/document-parts.json`. With `outline` true, the answer list holds, in document order,
the IDs as strings and the headings as objects `{"heading": "<plain text>", "level": <n>}`.

A heading is kept only if a requirement that passes the filters follows before the next heading of
the same or a higher level, so filters do not leave empty chapters. Heading text goes through the
same HTML → plain text conversion as rich text fields.

## D3 Paging

The cursor counts requirements only. A page starts with the headings that lead to its first ID
(the path of open chapters), so each page can be read on its own. The cursor hash includes
`outline`.

## D4 Open question for the real instance

Older LiveDocs can hold chapters as work items of type `heading` (parts of type `workitem`) instead
of parts of type `heading`. Before implementation, the spike in `spike.md` checks on a real server which
form it uses. If it is the work-item form, those work items are treated as headings by their type, not as
requirements.
