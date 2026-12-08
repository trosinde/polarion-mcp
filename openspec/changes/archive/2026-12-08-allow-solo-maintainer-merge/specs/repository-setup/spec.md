## RENAMED Requirements

- FROM: `### Requirement: Ruleset requires reviewed pull requests`
- TO: `### Requirement: Ruleset requires pull requests`

## MODIFIED Requirements

### Requirement: Ruleset requires pull requests

The ruleset `main protection` SHALL require a pull request without a required approval (the
repository has a single maintainer), dismiss stale approvals on push, require all review threads to be
resolved, and allow squash as the only merge method.

#### Scenario: Pull request rules after setup

- **WHEN** the setup script has run
- **THEN** the `pull_request` rule of `main protection` has `required_approving_review_count: 0`,
  `dismiss_stale_reviews_on_push: true`, `require_last_push_approval: false`,
  `require_extra_approval_for_unattributed_changes: false`, `required_review_thread_resolution: true`
  and `allowed_merge_methods: [squash]`

#### Scenario: Maintainer merges their own pull request

- **WHEN** the maintainer opened a pull request and both required checks are green
- **THEN** the pull request can be squash-merged without an approval and without bypassing the ruleset
