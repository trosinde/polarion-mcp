# Security policy

Please report vulnerabilities confidentially through
[GitHub Security Advisories](https://github.com/trosinde/polarion-mcp/security/advisories/new)
("Report a vulnerability"). Please do not open a public issue.

Do not copy real tokens, server URLs or customer data into the report; placeholders are enough.

You will get an answer as soon as the maintainer has reviewed the report.

## Code signing certificate

Releases are signed with a self-signed certificate. Its public part is in
[`build/signing/PolarionMcp.cer`](build/signing/PolarionMcp.cer), so IT can allow the application by
certificate instead of by path.

| Subject | Thumbprint (SHA-1) | Valid until |
|---|---|---|
| `CN=Polarion MCP Manager` | `0E783F058CE7E3D64D9C62AEA5A45FD6273A45E4` | 2029-12-08 |
