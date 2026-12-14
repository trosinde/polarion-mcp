# 7. Approvals

When a call has the permission Ask, you decide before it runs: the call waits, you see which tool
wants to do what on which project, and you allow or deny it.

## Approve or deny a call

Polarion MCP Manager shows a window in front of all others, bottom right:

![Approval window: Claude Code wants to read links in PROJ-X, with tool, project, why asked, countdown and the buttons Allow and Deny](images/manager-approval.png)

- **Allow** runs the call; **Deny** refuses it with "Denied by the user".
- For a change of requirements the window lists every change, such as
  "PROJ-X-12 · status: draft → approved" or "PROJ-X-12 · add link PROJ-X-40 (verifies)". Long values are cut at 200 characters in the window. You
  approve the whole call; to change only some requirements, deny and tell the AI which ones.
  A preview needs no approval: it writes nothing.
- "Why asked" names the level that set Ask, so you know where to change it
  ([chapter 6](06-tools-and-permissions.md)).
- Without a decision the call is denied after two minutes: "No answer – denied".
- Further requests wait and come one after the other; the window shows how many are waiting.

Closing the window does not decide: the request stays open, the tray icon shows a yellow dot, and the
tray menu offers "Open approvals (n)". Approvals work while the main window is closed and the Manager runs only in
the tray.

## Pause all calls

"Pause" on the Overview, or "Stop all server instances" in the tray menu, stops every call of every client
until you choose "Resume" or "Resume all server instances". A paused call fails with "Paused by the user" and
is logged. While paused, the tray icon is grey with pause bars.

![Overview: server running, calls and requirements read today, errors, open approvals, connections and clients](images/manager-overview.png)

## Without the tray Manager

While the Manager is not running, every call with the permission Ask is refused with
"Polarion MCP Manager not running – approval not possible", and the activity log records it. Calls
with the permission Allowed work as usual.
