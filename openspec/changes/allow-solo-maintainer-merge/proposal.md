# Proposal: allow-solo-maintainer-merge

## Why

The repository has a single maintainer. The ruleset `main protection` requires 1 approval of the last
push by someone else, and GitHub does not let the author approve their own pull request. Every merge
therefore needs "bypass rules", which defeats the purpose of the rule and blocks merges by tools that
may not bypass. The checks (`Build and test (Windows)`, `OpenSpec validate`) are the real gate.

## What Changes

- The `pull_request` rule of `main protection` requires 0 approvals, no approval of the last push and
  no extra approval for unattributed changes.
- Unchanged: a pull request is required, stale approvals are dismissed, review threads must be
  resolved, squash is the only merge method, both status checks are required with the branch up to
  date, no deletion, no force push.
- `build/RepositoryState.ps1` (desired state used by `Setup-Repository.ps1` and
  `Test-RepositorySetup.ps1`) follows the spec.

## Capabilities

### Modified Capabilities

- `repository-setup`: "Ruleset requires reviewed pull requests" becomes "Ruleset requires pull
  requests" without a required approval.

## Impact

- `build/RepositoryState.ps1`, the live ruleset on GitHub (applied with `Setup-Repository.ps1` or in
  the repository settings).
- A second maintainer later means setting the approval count back to 1.
