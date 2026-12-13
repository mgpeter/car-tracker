import { QueryClientProvider } from '@tanstack/react-query'
import { act, render, screen, waitFor, within } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

// A controllable Auth0 for this file, overriding the signed-in default in test/setup, so each journey can run
// signed out, mid-sign-in and signed in. The same shape AuthGate.test.tsx uses.
const h = vi.hoisted(() => ({
  loginWithRedirect: vi.fn(),
  state: { isAuthenticated: false, isLoading: false },
}))

vi.mock('@auth0/auth0-react', () => ({
  useAuth0: () => ({
    isAuthenticated: h.state.isAuthenticated,
    isLoading: h.state.isLoading,
    error: undefined,
    user: { email: 'owner@example.test', name: 'Test Owner' },
    loginWithRedirect: h.loginWithRedirect,
    logout: vi.fn(),
    getAccessTokenSilently: vi.fn(async () => 'journey-token'),
  }),
}))

import { setAccessTokenProvider } from '../api/client'
import { createQueryClient } from '../api/queries'
import { IconSprite } from '../components/IconSprite'
import { restoreAfterSignIn } from '../lib/returnTo'
import { storeTheme } from '../lib/theme'
import { routeConfig } from '../routes'
import { ToastProvider } from '../shell/Toast'
import { axe } from '../test/axe'
import { ThemeProvider } from '../theme/ThemeProvider'

/**
 * The by-hand browser pass of tasks 6.2 and 6.3, as tests (assumed: A1).
 *
 * Every test here mounts the app's real route table - the same `routeConfig` `main.tsx` hands to
 * `RouterProvider` - so the public branch, `LegalRoute`, the gate and the shell are the shipped ones rather
 * than the hand-built `<Routes>` the component tests use. What is faked is the network (`fetch`, routed by
 * path) and Auth0's session state. What is not reached: Auth0's hosted pages and tenant settings, and pixels
 * on a real phone; `overflow.test.ts` and the theme-token test below hold what can be held of those from
 * source.
 */

const PUBLICATION = {
  controllerName: 'Journey Test Ltd',
  controllerContact: 'privacy@example.test',
  controllerAddress: null,
  jurisdiction: 'United Kingdom',
  hostingSummary: null,
  version: '2026-08-23',
}

const META = {
  applicationName: 'CarTracker',
  version: '0.28.0',
  environment: 'Test',
  serverTimeUtc: '2026-12-13T12:00:00Z',
  identityDeletionConfigured: false,
  vehicleLookupConfigured: false,
  chatConfigured: false,
  signupInviteOnly: false,
}

/** Every path the app asked for, in order, so a test can say what was and was not requested. */
let requested: string[] = []

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

/**
 * The API as the app sees it through the gateway. `legal` is the one thing a journey varies; the rest answers
 * what a signed-in deep screen asks for with an empty but valid garage.
 */
function mockApi({ legal = PUBLICATION as unknown }: { legal?: unknown } = {}) {
  requested = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string | URL | Request) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
      const path = new URL(url, 'http://localhost').pathname
      requested.push(path)

      if (path === '/api/meta') return json({ ...META, legal })
      if (path === '/api/meta/authenticated') return json({ authenticated: true })
      if (path === '/api/vehicles') return json([])
      if (path.endsWith('/tasks')) return json({ tasks: [], bundleCost: 0, bundleCount: 0, openEstimateTotal: 0 })
      return json({ title: 'Not found', status: 404 }, 404)
    }),
  )
}

/** The app as `main.tsx` mounts it, below Auth0: theme, query cache, toasts, the icon sprite and the router. */
function renderApp(entries: string[], initialIndex = entries.length - 1) {
  const router = createMemoryRouter(routeConfig, { initialEntries: entries, initialIndex })
  const result = render(
    <ThemeProvider>
      <QueryClientProvider client={createQueryClient()}>
        <ToastProvider>
          <IconSprite />
          <div id="root">
            <RouterProvider router={router} />
          </div>
        </ToastProvider>
      </QueryClientProvider>
    </ThemeProvider>,
  )
  return { router, ...result }
}

const DOCUMENTS = [
  { path: '/privacy', heading: /privacy/i },
  { path: '/cookies', heading: /cookies/i },
  { path: '/terms', heading: /terms/i },
] as const

/** Waits for a document to render with the controller on it, which only happens once `meta` has answered. */
async function expectDocument(heading: RegExp) {
  // waitFor rather than `expect(await findBy...)`: the loading splash carries the same h1, and React swaps it
  // for the document's own between a find resolving and an assertion on the node it returned.
  await waitFor(() => {
    expect(screen.getAllByText(new RegExp(PUBLICATION.controllerName)).length).toBeGreaterThan(0)
    expect(screen.getByRole('heading', { level: 1, name: heading })).toBeInTheDocument()
  })
}

/** The landing page is the gate's signed-out face: its two CTAs are the tell. */
async function expectLandingPage() {
  expect((await screen.findAllByRole('button', { name: /log in/i })).length).toBeGreaterThan(0)
  expect(screen.getAllByRole('button', { name: /sign up/i }).length).toBeGreaterThan(0)
}

function footerLegalLinks(): HTMLAnchorElement[] {
  const footer = screen.getByRole('contentinfo')
  return within(footer)
    .queryAllByRole('link')
    .filter((a): a is HTMLAnchorElement => ['/privacy', '/cookies', '/terms'].includes(a.getAttribute('href') ?? ''))
}

function signedOut() {
  h.state = { isAuthenticated: false, isLoading: false }
}

function signedIn() {
  h.state = { isAuthenticated: true, isLoading: false }
}

beforeEach(() => {
  localStorage.clear()
  document.documentElement.removeAttribute('data-theme')
  vi.stubGlobal(
    'matchMedia',
    vi.fn(() => ({ matches: false, media: '', addEventListener: () => {}, removeEventListener: () => {} })),
  )
  signedOut()
  mockApi()
})

afterEach(() => {
  h.loginWithRedirect.mockClear()
  setAccessTokenProvider(null)
  vi.unstubAllGlobals()
})

describe('6.2 the three documents through the real route table', () => {
  for (const doc of DOCUMENTS) {
    it(`${doc.path} renders the document for a signed-out visitor, not the landing page`, async () => {
      renderApp([doc.path])

      await expectDocument(doc.heading)
      expect(screen.queryByRole('button', { name: /log in/i })).not.toBeInTheDocument()
      // Public means the gate never ran: no access check went out, and nobody was sent to Auth0.
      expect(requested).not.toContain('/api/meta/authenticated')
      expect(h.loginWithRedirect).not.toHaveBeenCalled()
    })

    it(`${doc.path} renders the same document for a signed-in visitor`, async () => {
      signedIn()
      renderApp([doc.path])

      await expectDocument(doc.heading)
      // The public branch does not wear the app shell, signed in or not: no menu, no garage.
      expect(screen.queryByRole('navigation')).not.toBeInTheDocument()
    })
  }

  it('renders on a cold load straight onto /privacy, splash first and the document once meta answers', async () => {
    // What a hard refresh is from the SPA's side: a fresh router whose first location is /privacy and an empty
    // query cache. The server half - that the gateway answers /privacy with index.html at all - is
    // SpaFallbackTests in CarTracker.Gateway.Tests.
    let answer!: () => void
    const held = new Promise<void>((resolve) => (answer = resolve))
    const inner = vi.fn(async () => json({ ...META, legal: PUBLICATION }))
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => {
        await held
        return inner()
      }),
    )

    const { router } = renderApp(['/privacy'])

    expect(screen.getByRole('heading', { level: 1, name: /privacy/i })).toBeInTheDocument()
    expect(screen.getByText(/loading/i)).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/privacy')

    await act(async () => answer())

    await expectDocument(/privacy/i)
    expect(router.state.location.pathname).toBe('/privacy')
  })
})

describe('6.2 both themes', () => {
  for (const theme of ['light', 'dark'] as const) {
    for (const doc of DOCUMENTS) {
      it(`${doc.path} in the ${theme} theme lands the theme on <html> and has no axe violations`, async () => {
        storeTheme(theme)
        const { container } = renderApp([doc.path])
        await expectDocument(doc.heading)

        expect(document.documentElement.getAttribute('data-theme')).toBe(theme)
        expect(await axe(container)).toHaveNoViolations()
      })
    }
  }
})

describe('6.2 Back from a document to the landing page', () => {
  it('returns to the landing page with its CTAs, and Forward reopens the document', async () => {
    // The footer's legal links are plain anchors, so following one is a full load and Back is the browser's
    // history. A memory router started on [/, /privacy] is that history; going back renders whatever the
    // route table puts at `/` for a signed-out visitor.
    const { router } = renderApp(['/', '/privacy'])
    await expectDocument(/privacy/i)

    await act(() => router.navigate(-1))
    expect(router.state.location.pathname).toBe('/')
    await expectLandingPage()
    expect(screen.queryByRole('heading', { level: 1, name: /privacy/i })).not.toBeInTheDocument()

    await act(() => router.navigate(1))
    await expectDocument(/privacy/i)
  })

  it('the landing page links to every document from its footer, so the outbound leg exists', async () => {
    renderApp(['/'])
    await expectLandingPage()

    await waitFor(() => expect(footerLegalLinks().map((a) => a.getAttribute('href'))).toEqual(['/privacy', '/cookies', '/terms']))
  })
})

describe('6.2 an Auth0 round trip that starts on /privacy (assumed: A3)', () => {
  it('shows the document while Auth0 is still settling the session, never the gate splash', async () => {
    h.state = { isAuthenticated: false, isLoading: true }
    renderApp(['/privacy'])

    await expectDocument(/privacy/i)
    expect(screen.queryByText(/checking your session/i)).not.toBeInTheDocument()
  })

  it('comes back from the callback to the garage, and the document still opens signed in', async () => {
    signedIn()
    // Auth0 returns to the origin with code and state (redirect_uri is the origin), and main.tsx hands the
    // carried appState to restoreAfterSignIn. A legal path is not one it restores: those pages need no return.
    const { router, unmount } = renderApp(['/?code=abc&state=xyz'])
    let target: string | undefined
    restoreAfterSignIn({ returnTo: '/privacy' }, (to) => (target = to))
    expect(target).toBe('/')
    act(() => void router.navigate(target!, { replace: true }))

    // The callback's code and state are gone from the address, and the entry was replaced rather than pushed.
    await waitFor(() => expect(router.state.location.pathname + router.state.location.search).toBe('/'))
    expect(router.state.historyAction).toBe('REPLACE')
    // Through the gate with the session: the access check ran, then the garage asked for the vehicles.
    await waitFor(() => expect(requested).toContain('/api/meta/authenticated'))
    await waitFor(() => expect(requested).toContain('/api/vehicles'))
    expect(screen.queryByRole('button', { name: /log in/i })).not.toBeInTheDocument()
    unmount()

    renderApp(['/privacy'])
    await expectDocument(/privacy/i)
  })
})

describe('6.2 every legal link from the footer on a deep screen', () => {
  it('a signed-in vehicle screen carries all three links, and each opens its document', async () => {
    signedIn()
    const { unmount } = renderApp(['/bt53akj/tasks'])

    await waitFor(() => expect(footerLegalLinks()).toHaveLength(3))
    const hrefs = footerLegalLinks().map((a) => a.getAttribute('href')!)
    expect(hrefs).toEqual(['/privacy', '/cookies', '/terms'])
    unmount()

    // Plain anchors, so following one is a full load: a fresh app at that address, still signed in.
    for (const href of hrefs) {
      const doc = DOCUMENTS.find((d) => d.path === href)!
      const { unmount: close } = renderApp([href])
      await expectDocument(doc.heading)
      close()
    }
  })

  it('each document links to the other two, so no document is a dead end', async () => {
    for (const doc of DOCUMENTS) {
      const { unmount } = renderApp([doc.path])
      await expectDocument(doc.heading)
      // The cross-links under the document, not the shared footer, which links to all three everywhere.
      const crossLinks = screen.getByRole('main').querySelector<HTMLElement>('.legal-meta')!
      const others = DOCUMENTS.filter((d) => d.path !== doc.path).map((d) => d.path as string)
      const linked = new Set(
        within(crossLinks)
          .getAllByRole('link')
          .map((a) => a.getAttribute('href') ?? '')
          .filter((href) => DOCUMENTS.some((d) => d.path === href)),
      )
      // The other two, and never itself.
      expect([...linked].sort()).toEqual([...others].sort())
      unmount()
    }
  })
})

describe('6.3 a deployment with Legal: blank (meta.legal is null)', () => {
  beforeEach(() => mockApi({ legal: null }))

  for (const doc of DOCUMENTS) {
    it(`${doc.path} lands on the landing page`, async () => {
      const { router } = renderApp([doc.path])

      await expectLandingPage()
      await waitFor(() => expect(router.state.location.pathname).toBe('/'))
      expect(screen.queryByRole('heading', { level: 1, name: doc.heading })).not.toBeInTheDocument()
    })
  }

  it('renders no legal link on the landing page, and the rest of it is unchanged', async () => {
    renderApp(['/'])
    await expectLandingPage()
    // Wait for meta to have answered (the version line), so "no links" is not just "not yet".
    await waitFor(() => expect(screen.getByText(`cambelt.app v${META.version}`)).toBeInTheDocument())

    expect(footerLegalLinks()).toHaveLength(0)
    expect(screen.queryByRole('link', { name: /privacy policy/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /terms/i })).not.toBeInTheDocument()
    expect(within(screen.getByRole('contentinfo')).getByRole('link', { name: /send feedback/i })).toBeInTheDocument()
  })

  it('renders no legal link on a signed-in deep screen, and the screen itself still renders', async () => {
    signedIn()
    renderApp(['/bt53akj/tasks'])
    await waitFor(() => expect(screen.getByText(`cambelt.app v${META.version}`)).toBeInTheDocument())
    expect(footerLegalLinks()).toHaveLength(0)
    // The screen is there: the shell's primary nav and the screen's own request.
    expect(screen.getByRole('navigation', { name: 'Primary' })).toBeInTheDocument()
    expect(requested).toContain('/api/vehicles/bt53akj/tasks')
    expect(within(screen.getByRole('contentinfo')).getByRole('link', { name: /send feedback/i })).toBeInTheDocument()
  })
})
