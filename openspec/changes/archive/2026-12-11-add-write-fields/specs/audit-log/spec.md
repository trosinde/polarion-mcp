## ADDED Requirements

### Requirement: Write job metadata
A record of a write tool or of an undo SHALL carry the job ID, the changed requirement IDs and the
changed field IDs, and SHALL NOT carry field values or texts.

#### Scenario: Write record
- **WHEN** `polarion_update_fields` changes the title of XPR-12
- **THEN** the record holds the job ID, "XPR-12" and "title", but not the old or the new title
