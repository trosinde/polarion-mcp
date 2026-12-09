## Why

The manual from Change 3 is a reference, not a guide. Most chapters are tables and command lists:
nobody can follow it from "I have a token" to "the AI answered my question", it never shows what the
user will actually see, and it has no screenshots at all. A first-time user has to piece the flow
together from ten chapters.

## What Changes

- New chapter **"2. Getting started"**: one end-to-end walkthrough from installation to the first
  answer in an AI client. Each step says what to do, why, and what the user sees (with a screenshot),
  and ends with "if you see something else, go to …". The following chapters move up by one number
  (installation becomes chapter 3, …, data and privacy becomes chapter 11).
- Every command-line chapter is rewritten from reference to explanation: what the part is for, when
  you need it, a worked example with its real output, then the reference table. In particular:
  - connections and tokens: what a connection is, what the token test checks, what the detected
    features mean;
  - projects and requirement types: why the type mapping matters, with an example of a project
    where requirements come back empty until the types are set;
  - tools and permissions: a worked "reading in stages" example with the tool calls and answers,
    and three permission scenarios (read everything, read-only for one project, block one tool);
  - MCP clients: per client where the file is, what to paste, how to check that the tools appear;
  - troubleshooting: organised by symptom ("the AI says …", "the command says …") instead of one
    message table, each with a screenshot of the message where one exists.
- **Screenshots**, generated reproducibly against the Polarion simulator:
  - terminal screenshots of real `polarion-mcp` command runs (`--version`, `connection add`,
    `connection test`, `project types`, error cases);
  - AI-client pictures built from real MCP tool calls and their real results over stdio, drawn as a
    neutral chat view and captioned as an illustration, not as a picture of a specific product;
  - stored as SVG under `docs/manual/images/`, with only placeholders (`POLARION`,
    `https://polarion.example.local/polarion`, `PROJ-X`, "Max Muster");
  - one command regenerates all of them; a check fails when a screenshot no longer matches what the
    server prints.
- Documentation tests: every referenced image exists, every image is referenced, no image or
  chapter contains simulator names, local addresses or token values.
- The README quick start links the walkthrough and shows its key screenshot.

Not in this change: screenshots of the tray Manager (it does not exist yet; chapter 7 "Approvals"
keeps its placeholder line), the PDF build of the manual, and translations.

## Capabilities

### New Capabilities

(none)

### Modified Capabilities

- `user-documentation`: the manual gains a getting-started chapter (chapter numbers shift by one),
  chapters must explain and show examples instead of only listing, and screenshots become a
  requirement with rules: generated from the simulator, reproducible, checked for staleness, and
  placeholders only.

## Impact

- `docs/manual/`: new chapter, renumbered and rewritten chapters, new `images/` folder.
- `README.md`: quick start links the walkthrough.
- Tests: `tests/PolarionMcp.Tests/DocumentationTests.cs` gains the image and placeholder checks;
  `tests/PolarionMcp.IntegrationTests` gains the screenshot generator and staleness check (Windows,
  like the other stdio tests; part of the full set, not the fast set).
- No production code and no new NuGet package in `PolarionMcp.Core`, `PolarionMcp.Server` or
  `PolarionMcp.Manager.Core`. The SVG rendering is plain text output in the test project.
- `docs/developer.md`: how to regenerate the screenshots.
