## ADDED Requirements

### Requirement: Approval window

For each approval request, the Manager SHALL show a window in front of other windows with the
summary sent by the server, the tool, the connection and project, why it is asked (which level set
Ask), a countdown to the automatic denial, and the buttons "Allow" and "Deny". Further requests SHALL
queue and show one after the other. The window SHALL show no field values from the log.

#### Scenario: Allow

- **WHEN** a client calls `polarion_get_requirements` for `PROJ-X` whose ReadRequirements mode is Ask
  and the user chooses "Allow"
- **THEN** the call runs and the window closes

#### Scenario: Timeout

- **WHEN** the countdown reaches zero without a decision
- **THEN** the window closes and the call fails with "No answer – denied"

#### Scenario: Two requests

- **WHEN** two requests arrive while the window is open
- **THEN** the window shows the first and the number of waiting requests, and shows the second after
  the first is decided

### Requirement: Approval without the main window

Approvals SHALL work while the main window is closed and the Manager runs only in the tray; the tray
menu SHALL offer "Show open approval (n)" while requests are waiting.

#### Scenario: Only tray

- **WHEN** the main window is closed and an approval request arrives
- **THEN** the approval window opens
