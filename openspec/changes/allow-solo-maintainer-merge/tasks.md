# Tasks: allow-solo-maintainer-merge

## 1. Desired state and ruleset

- [x] 1.1 `build/RepositoryState.ps1`: `required_approving_review_count = 0`, `require_last_push_approval = $false`, `require_extra_approval_for_unattributed_changes = $false`. Verify: review in the pull request.
- [ ] 1.2 Apply the ruleset on GitHub (`pwsh ./build/Setup-Repository.ps1` or repository settings). Verify: `pwsh ./build/Test-RepositorySetup.ps1` reports no deviation.

## 2. Finish

- [ ] 2.1 `openspec validate --all --strict`, pull request green, merge, archive. Verify: change under `openspec/changes/archive/`.
