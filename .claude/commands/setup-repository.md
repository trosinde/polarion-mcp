---
description: Apply and audit the GitHub repository setup of trosinde/polarion-mcp (ruleset, settings, signing secrets) – owner only, needs gh with admin rights
---

Bring trosinde/polarion-mcp to the repository state of the capability `repository-setup` (`openspec/specs/repository-setup`)
and prove it with the audit. This needs admin rights on the repository through the owner's own `gh` login, so it runs
only in a local Claude Code session of the owner, never in a cloud session.

The certificate `CN=Polarion MCP Manager` and its public part `build/signing/PolarionMcp.cer` already exist (thumbprint
in `SECURITY.md`). The setup reuses them while the secrets exist and the certificate is valid. It creates a new one
when the secrets are missing or the certificate expired, or with `-RenewCertificate` – pass that only when the owner
asked for it.

Work step by step and stop at the first failure; report what failed and the exact output.

1. **Preconditions** – check, do not install anything without asking:
   - `pwsh --version` is 7 or later.
   - `gh auth status` shows the account `trosinde`, and
     `gh api repos/trosinde/polarion-mcp --jq .permissions.admin` prints `true`. If it prints `false` (or fails),
     stop here and tell the owner that admin rights on the repository are needed; do not run the dry run.
   - The working tree is clean (`git status --porcelain` is empty) and `build/Setup-Repository.ps1` exists.
2. **Dry run**: `pwsh ./build/Setup-Repository.ps1 -WhatIf`. Show the owner the list of changes it would make and ask
   for a go before continuing. If it lists no change, say so and go on with step 4.
3. **Apply**: `pwsh ./build/Setup-Repository.ps1`. It is idempotent. It sets the repository settings, security
   features, Actions settings and the ruleset "main protection" (required checks `Build and test (Windows)` and
   `OpenSpec validate`), reuses or creates the signing certificate and the secrets `SIGNING_PFX_BASE64` and
   `SIGNING_PFX_PASSWORD` as described above, and ends with an audit. Never print, log or commit
   the PFX or its password. Exit code 0 = everything matches; 1 = deviations (they are listed with `DIFF`): report
   them and stop.
4. **Audit**: `pwsh ./build/Test-RepositorySetup.ps1` must report only `OK`.
5. **Only if a new certificate was made** (the output says "Signing certificate: created") – `main` is protected, so through a pull request:
   - Read the thumbprint and expiry with
     `pwsh -c "$c = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new('build/signing/PolarionMcp.cer'); '{0} {1:yyyy-MM-dd}' -f $c.Thumbprint, $c.NotAfter"`.
   - Update the row of the certificate table in `SECURITY.md` (thumbprint and "Valid until").
   - Branch `chore/signing-certificate`, commit `build/signing/PolarionMcp.cer` and `SECURITY.md` only
     (check `git status` – no `.pfx` anywhere), push, open a pull request "Renew public signing certificate" with
     `gh pr create`, wait for the checks (`gh pr checks --watch`) and tell the owner the PR is ready to merge.
6. **Report**: dry-run result, audit result, and – if renewed – thumbprint, expiry and PR link. Tags are created only
   after the owner says so.
