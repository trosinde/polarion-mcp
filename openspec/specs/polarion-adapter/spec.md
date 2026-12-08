# polarion-adapter Specification

## Purpose
All Polarion access goes through one REST API v1 client: bearer token, HTTPS only, paging within the detected limit, load limits, retries and short English error texts without secrets.

## Requirements

### Requirement: REST access

The adapter SHALL call the Polarion REST API under `<server URL>/rest/v1` with the header
`Authorization: Bearer <token>`, over HTTPS only, trusting the certificates of the Windows
certificate store (company CAs included). It SHALL use no SOAP web services.

#### Scenario: Company certificate

- **WHEN** the Polarion server uses a certificate issued by a company CA that is in the Windows
  certificate store
- **THEN** the call succeeds without extra configuration

#### Scenario: Redirect to HTTP refused

- **WHEN** the server answers with a redirect to an `http://` URL
- **THEN** the adapter does not follow it and reports "Redirect to HTTP refused"

### Requirement: Paging

The adapter SHALL read lists page by page with `page[size]` and `page[number]`, never request more
than the page size limit detected for the connection (default 100), and report the total count from
the response meta data.

#### Scenario: Limit respected

- **WHEN** the detected page size limit of a connection is 50 and a caller asks for 200 items
- **THEN** the adapter requests 4 pages of 50

### Requirement: Load limits

Per server instance and connection the adapter SHALL run at most 4 Polarion calls in parallel, end a
call after 30 seconds, and retry once after HTTP 429 or 503, waiting for `Retry-After` (at most 30
seconds) or 2 seconds without that header.

#### Scenario: Retry after 429

- **WHEN** Polarion answers 429 with `Retry-After: 3` and then 200
- **THEN** the adapter waits 3 seconds, retries once and returns the result

#### Scenario: Second 503

- **WHEN** Polarion answers 503 twice
- **THEN** the call fails with "503 Polarion unavailable – try again later"

#### Scenario: Parallel limit

- **WHEN** 10 calls to the same connection are started at once
- **THEN** at most 4 requests are open at any time

### Requirement: Error mapping

The adapter SHALL map HTTP errors to short English messages: 401 "401 Token expired or invalid",
403 "403 No access", 404 "404 Not found", timeout "Polarion did not answer within 30 s", connection
failure "Server unreachable". The detail of a JSON:API error body MAY be appended after scrubbing
secrets.

#### Scenario: Expired token

- **WHEN** Polarion answers 401
- **THEN** the error is "401 Token expired or invalid" and the connection status turns red

### Requirement: Read-only by construction

The read part of the adapter SHALL send only GET requests. Methods that change data SHALL exist only
in code that write tools use (phase 2). A test SHALL check that no request of the read tools and of
the detection uses another method than GET.

#### Scenario: Detection sends only GET

- **WHEN** the connection test and the capability detection run against the fake Polarion
- **THEN** every recorded request has the method GET
