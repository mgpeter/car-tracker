# Batch 2026-12-13-close-in-progress

- **Status:** done
- **Started:** 2026-12-13
- **Prompt:** "remaining in progress specs all real database browser tests - replace with synthetic tests in
  docker here on this box if you need, we need it all developed and closed so we can move forward."
- **Options:** tests=auto (by-hand real-database and browser passes replaced by synthetic tests run
  locally against Docker) · high-risk=assume · git=commit-per-task · review=end · run=sequential
  (wizard skipped: the prompt asked to just close the specs; recommended options used)
- **Branch:** batch/2026-12-13-close-in-progress (from 6975a31)
- **Test command:** `dotnet test` (repo root, needs Docker); `cd src/CarTracker.WebApp &&
  NODE_OPTIONS=--no-webstorage npx vitest run`; `npx tsc -b`
- **Baseline:** .NET 988/994 passing, 6 skipped, 0 failing (Domain 474, Chat 75+6 skipped, Data 439); web 888/892, 4 skipped, 0 failing; tsc clean
- **Repo rules for runners:** house-style commit subjects (imperative, no spec prefix, no AI trailer);
  bump `VERSION` once per spec that changes code (`-Patch` for fixes, minor for features) in that spec's
  first code commit; no em-dash (U+2014) in anything new

## Queue

| # | Spec | Mode | State | Tasks | Assumptions | Tests added | Commits |
|---|------|------|-------|-------|-------------|-------------|---------|
| 1 | 2026-11-27-photo-gallery-document-categories | execute (task 7) | done | 7/7 | A25 l | 5 int | 527b97c |
| 2 | 2026-11-27-assistant-photo-filing | execute (5.6 as synthetic tests) | done | 10/10 | A18 m | 6 int, 2 component | 7661fef |
| 3 | 2026-08-23-privacy-cookies-and-terms | execute (6.2, 6.3 as synthetic tests) | done | 6/6 | A1 m, A2 m, A3 l | 30 web, 9 int | 4eb87ce |

## Log

- 42bf8ff committed the owner's uncommitted tick of in-app chat assistant 10.2 before branching
- 4c9971d migrated all 34 legacy `> Status:` lines to frontmatter (`migrate --write`, 10 unmapped set by
  hand with `--force --note`); the first line of each multi-line status was kept as `> History:` so the
  blockquote still reads; `check` reports 0 findings

- baseline .NET 988/994, web 888/892, tsc clean
- #1 done, verified: .NET 993/999 (6 baseline skips), web 888/892, tsc clean; 527b97c exists, A25 logged;
  photo-gallery-document-categories in-progress -> testing (runner) -> done
- #2 done, verified: .NET 999/1005 (6 baseline skips), web 890/894, tsc clean; 7661fef exists, A18 logged;
  assistant-photo-filing in-progress -> testing (runner) -> done. Data.Tests now hosts the WebApi through
  WebApplicationFactory (new package Microsoft.AspNetCore.Mvc.Testing)
- #3 done, verified: .NET 1008/1014 (6 baseline skips, new Gateway.Tests 6/6), web 920/924, tsc clean;
  4eb87ce exists, A1-A3 logged; privacy-cookies-and-terms in-progress -> testing (runner) -> done
- final: .NET 1008/1014 vs baseline 988/994; web 920/924 vs 888/892; tsc clean; no failures

## Review

All five open assumptions accepted (Accept all): photo-gallery A25 (l); assistant-photo-filing A18 (m);
privacy-cookies-and-terms A1 (m), A2 (m), A3 (l). No follow-up tasks created.
