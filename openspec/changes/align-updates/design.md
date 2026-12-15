# Design

## D1 Family update standard

Same rules in every server of the family:

1. Source: GitHub releases of the server's own repository, built in; no setup needed.
2. Channel: a prerelease installation (version with `-`) also gets prereleases, a regular one only regular releases.
3. Only the installed copy updates itself; portable zip and development builds show "Portable" and never check.
4. Check silently at start and every six hours while running; a click on the footer checks with an answer.
5. Never install without a yes/no question that names both versions.
6. Before swapping files, ask running server instances to exit over the Manager pipe (at most 5 s), then download,
   apply and restart the Manager minimized in the tray.
7. On failure show the reason; the running version stays.

## D2 Timer

A `DispatcherTimer` with `UpdateCheckInterval` (6 h) runs only for the installed copy and calls the same silent check
as the start. It stops on exit.
