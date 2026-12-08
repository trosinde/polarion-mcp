# Design: setup-repository

## Context

The concept (`docs/konzept/polarion-mcp-konzept.md`, section "Übergabe an Claude Code und
Repo-Einrichtung") asks for a repository equivalent to `trosinde/AzDO-mcp`. The desired values below
were read from `trosinde/AzDO-mcp` with the GitHub API on 2026-12-08, including the Actions settings
that the concept could not read yet.

## Goals / Non-Goals

**Goals**
- One idempotent script that brings `trosinde/polarion-mcp` to the desired state and proves it.
- A read-only audit that can run at any time and detects drift.
- CI with the required checks before any product code exists, so the ruleset is active from day one.

**Non-Goals**
- No product code, no solution, no NuGet packages (Change 1).
- No release, integration, signing-test or screenshot workflows (Changes 3–5).
- No generic tool for other repositories; the target and the desired state are fixed for this repo.

## Decisions

### D1 – Desired state lives in the script, not read from the template at runtime

The script holds the desired values as one PowerShell hashtable (`$Desired`). It does not copy them
live from `trosinde/AzDO-mcp`.
*Why:* the state is reviewable in the pull request, the audit has a fixed reference, and a later change
in AzDO-mcp does not silently change this repository. *Alternative:* live copy – rejected, the result
would depend on the day of the run.

| Area | Endpoint | Desired values |
|---|---|---|
| Repo | `PATCH repos/{r}` | squash only, `PR_TITLE`/`PR_BODY`, delete branch on merge, issues on, wiki/projects/discussions off, no web sign-off, auto-merge off |
| Security | `PATCH repos/{r}` (`security_and_analysis`), `PUT …/private-vulnerability-reporting` | Dependabot security updates, secret scanning, push protection on; validity checks, non-provider patterns off; PVR on |
| Dependabot alerts | `PUT repos/{r}/vulnerability-alerts` | on (prerequisite for security updates) |
| Actions | `PUT …/actions/permissions`, `…/workflow`, `…/fork-pr-contributor-approval` | enabled, all actions, no SHA pinning; token `read`, no PR approval; `first_time_contributors` |
| Ruleset | `POST`/`PUT repos/{r}/rulesets[/{id}]` | as in the spec; found by name `main protection`, updated in place |

### D2 – Status checks are bound to the GitHub Actions app

Required checks carry `integration_id: 15368` (GitHub Actions), as in AzDO-mcp, so a check with the
same name from another app cannot satisfy the rule.

### D3 – CI placeholder until Change 1

`ci.yml` already has the final job names. The Windows job checks for `PolarionMcp.sln`; without it the
job prints `No solution yet – nothing to build` and ends successfully. Change 1 replaces the
placeholder with restore, build and test. *Alternative:* add the required checks only in Change 1 –
rejected, Change 1 would then be merged without the gate.

### D4 – Signing step runs on Windows only

`New-SelfSignedCertificate` and `Cert:\CurrentUser\My` exist only on Windows. On other systems the
script applies and audits the GitHub part and skips the certificate with a clear message (exit code 2
unless `-SkipSigning`). The PFX password is created with `RandomNumberGenerator` (32 bytes, Base64),
kept in a `SecureString`/local variable, and handed to `gh secret set --body -` via stdin, never as a
command-line argument. The temporary PFX is written to `$env:TEMP` with a random name and removed in a
`finally` block.

### D5 – Ordering and the first pull request

The ruleset requires an approval by someone other than the last pusher; the owner is the only
maintainer and uses the admin bypass in mode `pull_request` (merge via pull request, never a direct
push). Order:

1. This change is opened as pull request and merged while no ruleset exists yet.
2. The owner runs `./build/Setup-Repository.ps1` on Windows (all steps), or Claude Code runs it on
   Linux with `-SkipSigning` and the owner runs `-SigningOnly` on Windows afterwards.
3. The certificate thumbprint goes into `SECURITY.md` in a small follow-up pull request (needs the
   certificate, which exists only after step 2).

### D6 – Script parameters

`-Repository` (default `trosinde/polarion-mcp`), `-WhatIf`, `-SkipSigning`, `-SigningOnly`,
`-RenewCertificate`. Requires PowerShell 7 and an authenticated `gh` with the `repo` scope; it checks
both at the start and stops with a clear message otherwise.

## Risks / Trade-offs

- **Required checks before they ever ran:** GitHub accepts the ruleset; the first pull request after
  setup shows the checks as expected until CI reports. → CI runs on every pull request, so this
  resolves itself.
- **Owner locks himself out:** a wrong ruleset could block merges. → Admin bypass in mode
  `pull_request` is part of the desired state, and the audit verifies it.
- **Fork PR approval endpoint is new and may change:** → the audit reports it as `DIFF` instead of
  failing the whole script, and the script prints the UI path to set it manually.

## Open Questions

None.
