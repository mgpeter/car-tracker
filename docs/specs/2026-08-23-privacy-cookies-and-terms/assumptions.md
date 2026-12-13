# Assumptions

## A1 · accepted · medium
- **Batch:** 2026-12-13-close-in-progress
- **Task:** 6, 6.2, 6.3
- **Question:** 6.2 and 6.3 ask for a by-hand browser pass on a real database and a real Auth0 tenant. Can automated tests that run on this box stand in for them so the spec can close?
- **Assumed:** Yes, per the batch owner's instruction. Each by-hand leg is replaced by the cheapest test that exercises it: vitest tests that mount the real `routeConfig` through `createMemoryRouter` with Auth0 mocked (signed out, loading and signed in), the theme provider in both themes and an axe sweep in each, history-driven Back, the footer on a deep screen, and `meta.legal == null`; CSS source assertions for phone width and for theme tokens (jsdom has no layout or colour); a WebApi integration test over real PostgreSQL for `GET /api/meta` with `Legal:` blank and set; and a Gateway test for the SPA fallback that answers a hard refresh on `/privacy`. Auth0 itself (the hosted login page, the tenant's callback URL list) and pixel rendering on a real phone in both themes stay untested.
- **Why:** The owner asked for synthetic tests in place of by-hand passes. The defect the browser pass once found (0.27.1, a write that never left the browser) is a request-level failure, which these tests assert at the request and route level.
- **Touches:** src/CarTracker.WebApp/src/legal/legal.journeys.test.tsx, src/CarTracker.WebApp/src/styles/overflow.test.ts, tests/CarTracker.Data.Tests/MetaLegalEndpointTests.cs, tests/CarTracker.Gateway.Tests/, docs/specs/2026-08-23-privacy-cookies-and-terms/tasks.md
- **If wrong:** Untick 6.2 and 6.3 and run the browser pass by hand; the new tests stay as regression cover (small).

## A2 · accepted · medium
- **Batch:** 2026-12-13-close-in-progress
- **Task:** 6.2
- **Question:** "A hard refresh directly onto /privacy" is answered by the Gateway's `MapFallbackToFile("index.html")`, and there is no Gateway test project. Where should the test live?
- **Assumed:** A new `tests/CarTracker.Gateway.Tests` project (xunit, `Microsoft.AspNetCore.Mvc.Testing`, no Docker), added to `CarTracker.slnx`, hosting the real Gateway in the Production environment with a temporary web root. It cannot go in `CarTracker.Data.Tests`, which already hosts the WebApi: both hosts expose a public top-level `Program`, and one assembly cannot reference both without extern aliases.
- **Why:** The fallback is configuration in `CarTracker.Gateway/Program.cs` and only runs outside Development, so the cheapest real check is the Gateway itself on a `TestServer`. A project of its own keeps the two hosts apart and needs no new package versions.
- **Touches:** tests/CarTracker.Gateway.Tests/CarTracker.Gateway.Tests.csproj, tests/CarTracker.Gateway.Tests/SpaFallbackTests.cs, CarTracker.slnx
- **If wrong:** Move the test into Data.Tests with an extern alias for the Gateway reference, or delete the project and keep the web-side "cold load onto /privacy" test only (small).

## A3 · accepted · low
- **Batch:** 2026-12-13-close-in-progress
- **Task:** 6.2
- **Question:** The legal pages offer no sign-in control, so what does "an Auth0 round trip started from /privacy" exercise?
- **Assumed:** Three things a round trip touches: a signed-out visitor on `/privacy` is never sent to Auth0 and sees the document rather than the gate; while Auth0 is still settling the session the document renders rather than the "Checking your session" splash; and a sign-in that comes back with `/privacy` as its `returnTo` lands on the garage (legal paths are not restorable, per `lib/returnTo.ts`), after which `/privacy` still renders for the signed-in visitor.
- **Why:** `returnToFrom` already refuses legal paths by design (they need no return), so the observable behaviour is the landing route and that the session state never blocks the document.
- **Touches:** src/CarTracker.WebApp/src/legal/legal.journeys.test.tsx
- **If wrong:** If a sign-in should return to the document, add the three legal paths to `isAppRoute` in `lib/returnTo.ts` and flip one assertion (small).
