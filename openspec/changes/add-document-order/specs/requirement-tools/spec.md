## MODIFIED Requirements

### Requirement: Requirement ID list

`polarion_list_requirement_ids` SHALL return only requirement IDs plus the total and SHALL page with
an opaque cursor. Filters: `document`, `type`, `status`, `query` (Polarion query syntax) and
`changedSince` (date). A cursor SHALL only be valid for the same project and filters. With `document`,
the IDs SHALL come in document order, and `outline` SHALL add the chapter headings in order.

#### Scenario: First and next page

- **WHEN** project `XPR_FW` has 2500 requirements and the AI calls without cursor, then with the
  returned `nextCursor`
- **THEN** the first answer holds the first page of IDs, `total` 2500, `more` true and a
  `nextCursor`, and the second answer continues with the next page

#### Scenario: Changed since

- **WHEN** the AI passes `changedSince` `2026-10-01`
- **THEN** only requirements updated on or after 1 October 2026 are returned

#### Scenario: Cursor of another query

- **WHEN** the AI passes a cursor together with a different `status` filter
- **THEN** the tool fails with "Cursor does not match this query – start again without cursor"

#### Scenario: Document order

- **WHEN** the AI passes `document` `Specs/SRS`, whose parts hold `XPR-40`, `XPR-12`, `XPR-25` in this order
- **THEN** the IDs come back as `XPR-40`, `XPR-12`, `XPR-25`

#### Scenario: Outline

- **WHEN** the AI passes `document` `Specs/SRS` and `outline` true
- **THEN** the list holds the headings as `{"heading": …, "level": …}` before the IDs they head, `total`
  counts only requirements, and a heading without a requirement that passes the filters is left out

#### Scenario: Outline without document

- **WHEN** the AI passes `outline` true without `document`
- **THEN** the tool fails with "outline needs document"
