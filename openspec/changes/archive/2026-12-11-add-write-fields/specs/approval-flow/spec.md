## ADDED Requirements

### Requirement: Changes in the approval request
An approval request of a write tool SHALL carry every change as item, field, old and new value, each
value cut at 200 characters, and the approval window SHALL list them. The values SHALL NOT be written to
the audit log.

#### Scenario: Change list
- **WHEN** a write call asks for approval
- **THEN** the window shows one line per change, such as "XPR-12 · status: open → done"
