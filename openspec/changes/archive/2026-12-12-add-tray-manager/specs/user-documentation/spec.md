## ADDED Requirements

### Requirement: Manager chapters written

When the tray Manager is delivered, the manual SHALL describe it: the chapter on approvals SHALL be
written, and the chapters on connections, projects, tools and permissions, MCP clients and the
activity log SHALL describe the Manager next to the command line, with screenshots of the real app
made from example data with placeholders only.

#### Scenario: No placeholder line left for the Manager

- **WHEN** Change 4 is merged
- **THEN** no chapter contains "Follows with the tray Manager (Change 4)."

#### Scenario: Manager screenshot

- **WHEN** a chapter shows a view of the Manager
- **THEN** the screenshot comes from the real app rendered with example data, and shows only
  placeholders
