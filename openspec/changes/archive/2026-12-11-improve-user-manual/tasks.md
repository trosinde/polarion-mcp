## 1. Screenshot generator

- [x] 1.1 Add the SVG renderer for terminal and chat views in `tests/PolarionMcp.IntegrationTests` (frame, monospace text, prompt/output/error colours, XML escaping, fixed size per line count); verify with a unit-style test in the same project that renders a fixed text twice to identical bytes and escapes `<`, `&`.
- [x] 1.2 Add the placeholder mapping and the forbidden-value check (`SIM_`, `127.0.0.1`, `localhost`, `sim-token`, user profile path); verify with a test that a text containing each forbidden value fails with its name and that the mapped text passes.
- [x] 1.3 Add `ManualScreenshots` (trait `Set=Full`): capture `--version`, `connection add`, `connection test`, `project types`, an expired-token `connection test`, and the tool calls `polarion_list_projects`, `polarion_list_requirement_ids`, `polarion_get_requirements`, `polarion_get_links`, `polarion_ping`, and a blocked tool; compare with `docs/manual/images/` or write when `POLARIONMCP_WRITE_SCREENSHOTS=1`; verify by running the class twice in write mode on Windows and seeing `git status` clean after the second run.

## 2. Getting started and renumbering

- [x] 2.1 Rename chapters 2–10 to 3–11 with `git mv`, update the index, all cross-links, the README and `DocumentationTests`; verify with `dotnet run --project tests/PolarionMcp.Tests -c Release -- -class "*DocumentationTests*"`.
- [x] 2.2 Write `docs/manual/02-getting-started.md`: install check, add connection, test, project types, register in Claude Code (others linked), first question, each step with screenshot, "if you see something else" and a link to its chapter; verify by reading it top to bottom against the spec scenarios and by the documentation tests.
- [x] 2.3 Link the walkthrough and its key screenshot from the README quick start; verify with the documentation tests and the rendered README on GitHub.

## 3. Chapters rewritten

- [x] 3.1 Rewrite "Connections and tokens" and "Projects and requirement types": purpose, when needed, worked example with screenshot, then reference; include the empty-requirements example before and after `--set`; verify against the "Chapters explain before they list" scenarios.
- [x] 3.2 Rewrite "Tools and permissions": staged reading as a sequence of tool calls with chat screenshots, three permission examples each with `permissions.json` and a one-sentence meaning; verify with `Permissions_example_of_chapter_5_means_what_the_text_says` adapted to the new chapter number and extended to all three examples.
- [x] 3.3 Rewrite "MCP clients": per client the file location, the snippet, and how to check that the tools appear; verify that every snippet parses as JSON or TOML in `DocumentationTests`.
- [x] 3.4 Rewrite "Troubleshooting" by symptom (in the AI client, on the command line), keeping every message of the old table and adding screenshots where the generator has one; verify with a documentation test that every message string from the old table still appears.
- [x] 3.5 Revise "Introduction", "Installation", "Activity log" and "Data and privacy" to start with purpose and an example; leave "Approvals" with its placeholder line; verify by review against the spec.

## 4. Checks and developer guide

- [x] 4.1 Extend `DocumentationTests`: every referenced image exists, every image is referenced, every image has alternative text, no forbidden value in any chapter or image, and every chat image is followed by the illustration caption; verify by running the tests and by a temporary broken reference that makes them fail.
- [x] 4.2 Document the regenerate command and the staleness check in `docs/developer.md`; verify the command by running it on Windows.
- [x] 4.3 Run the full checks: `dotnet build PolarionMcp.sln -c Release`, unit tests, the fast and the full integration set on Windows CI, `openspec validate --all --strict`; verify all green in the pull request.

## Workflow follow-up

- Pull request, squash merge with green checks, then `/opsx:archive`.
