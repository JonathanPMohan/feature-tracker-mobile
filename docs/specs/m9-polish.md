# Spec: polish and README (M9)

**Owner:** Claude builds it and writes the tests. M9 adds no permission checks and, with the recommended answer to decision D, no data model change; if you pick a data-model option there, that part is yours, as always. **Your pieces are the decisions (🧑 A–F), the iPhone checks, the screenshots, and one section of the README** (decision F).

PLAN.md: "Empty, loading, error and offline states; pull to refresh; README with screenshots and architecture; an optional Maestro end-to-end flow (needs Xcode's simulator, so we decide then)." Your old M10 (polish) is the reference for the spirit: keep it to what a reviewer would notice. Two items come from earlier reviews: the vote button while auth is unsettled (PR #10, finding 3) and deleted comments' submission keys (PR #11, findings 3 and 4).

## Where things stand

Surveyed on `main` after M8:

| Area                | Today                                                                                                                                                                                                                                                           |
| ------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Auth unsettled**  | The vote button says **"Sign in to vote"** while the app is still checking saved tokens, or can't reach the API to check them, and tapping it opens sign-in. A signed-in user with no network is told to sign in. (M7 fixed the comment box for the same case.) |
| **A hanging API**   | `apiFetch` has **no timeout**. When the phone can't route to the API at all (on cellular, or the Mac asleep), iOS waits about a minute before failing, and the spinner spins all that time. `ApiStatus` has its own timeout; nothing else does.                 |
| **Coming back**     | TanStack Query refetches stale data "on window focus", but React Native has no window: nothing tells it the app came back to the foreground. A board left open in the background stays as it was until you pull to refresh.                                     |
| **Pull to refresh** | The board has it (M5). The request page doesn't: a status change by an admin, or new comments, show only after leaving and coming back.                                                                                                                         |
| **Empty**           | "No requests here yet." for every filter: an empty "Shipped" says the same as an empty board, and nothing says what to do next. "No comments yet." doesn't invite the first one.                                                                                |
| **Not found**       | A request that doesn't exist (or was deleted) shows "This request doesn't exist." with no way back but the header's back button. An unknown link into the app (`/nope`) shows Expo Router's default "Unmatched Route" screen.                                   |
| **Crashes**         | No error boundary: a render error shows the red error screen in development and closes the app in a release build.                                                                                                                                              |
| **API errors**      | An unexpected exception in the API answers 500 with an **empty body** in Production (the developer page in Development). Every other refusal is Problem Details JSON (RFC 9457).                                                                                |
| **Loading**         | `ActivityIndicator` spinners, one per section. They're the platform's own, and nothing jumps much on a phone, since sections load top to bottom.                                                                                                                |
| **README**          | Setup and stack only. No screenshots, no architecture, no tour of the decisions, and it still says "Work in progress".                                                                                                                                          |

## Rules

**Server** means it holds even when someone skips the app and calls the API directly.

| #   | Rule                                                                                                                                                                                                                                                                                              |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| P1  | **Nobody is told to sign in unless they're signed out.** While auth is loading, the vote button shows the count, disabled, with no note. When the API can't be reached to check saved tokens, it shows the count, disabled, and "Can't reach the API". Only `signedOut` offers "Sign in to vote". |
| P2  | **No call to the API waits forever.** Every `apiFetch` gives up after the time in decision C and fails as an unreachable API does today ("Couldn't reach the API…"), so each section shows its message and Retry.                                                                                 |
| P3  | **Coming back to the app refreshes what's stale.** When the app returns to the foreground, queries older than their `staleTime` (30 s) refetch, as a browser tab does on focus.                                                                                                                   |
| P4  | **The request page has pull to refresh,** refetching the request and its comments.                                                                                                                                                                                                                |
| P5  | **Empty states say what's empty and what to do next.** Each filter names itself ("Nothing shipped yet."). The Active and All filters offer "Submit a request" (or "Sign in to submit one"). An empty thread says "No comments yet. Start the conversation below." when the viewer can comment.    |
| P6  | **Not found says so and leads back.** A missing request shows "This request doesn't exist. It may have been deleted." and a "Back to the board" button. An unknown route gets the app's own not-found screen with the same button.                                                                |
| P7  | **A crash shows a screen in the app's style,** with "Try again" and "Back to the board", never the error's details (they go to the console in development).                                                                                                                                       |
| P8  | **Server:** an unexpected exception answers **500 with Problem Details JSON** (`type`, `title`, `status`), never the exception's message or stack trace in Production, so the app (and anyone else) can always parse an error.                                                                    |
| P9  | **Server:** a comment retry whose earlier comment an admin deleted gets the answer in decision D, never "This request no longer exists".                                                                                                                                                          |
| P10 | **The README** shows the app (screenshots), explains the architecture (a diagram), the five-step endpoint order and the permission model, how to run and test it, and links each milestone's spec.                                                                                                |

## How

- **P1:** the same three branches as `CommentBox` (M7). The disabled-count look is the demo's (M6).
- **P2:** `AbortSignal.timeout(ms)` on every `fetch` in `client.ts`, combined with any signal the caller passes (TanStack Query passes one, so cancelling a query still works). A timed-out request becomes the same network error as today.
  - **A timeout doesn't mean nothing happened.** The server may have saved it after the app stopped waiting. Votes are a "set" (V4) and comments carry a submission key (M7), so a retry is safe for both. **Submitting a request is not:** a retry after a timeout could save it twice. That's already true of a dropped connection today; the timeout only makes it more likely on a slow network. Out of scope for M9 (listed below), unless you want it in.
  - **The limit covers the wait for an answer, not the body** (/code-review on PR #12, finding 3, skipped). The timer stops when the headers arrive, so an API that sends them and then stalls mid-body could still hold `response.json()`. Unlikely on a local network; covering it would mean reading every body inside `apiFetch`.
  - **The query functions pass TanStack Query's signal on** (PR #12, finding 5), so cancelling a query (`cancelQueries`, leaving a screen) aborts the request instead of letting it run to the timeout.
- **P3:** TanStack Query's `focusManager`, wired to React Native's `AppState` in the root layout, as TanStack's React Native guide shows. No package to install.
- **P4:** a `RefreshControl` on `FormScreen`'s `ScrollView`, as an optional prop, so the forms don't get one.
- **P5, P6:** text and a button in the existing empty and not-found branches. **P6's unknown route:** Expo Router's `+not-found.tsx` file convention.
- **P7:** Expo Router's `ErrorBoundary` export, which receives `error` and `retry` (checked against the current docs, per `mobile/AGENTS.md`). **Each screen exports its own** (`ScreenErrorBoundary.tsx`): a screen's boundary keeps the navigator and its header on screen, so "Back to the board" can work. The board's only offers "Try again". The root layout keeps a last-resort one with "Try again" only, because it replaces the whole navigator.
- **P8:** `builder.Services.AddProblemDetails()` and `app.UseExceptionHandler()`, the .NET 10 built-ins. In Development the developer exception page stays.
- **P9:** see decision D.
- **P10:** a Mermaid diagram (GitHub draws it), the request flow through the five steps, a "Who writes what" note about how it was built, and the screenshots you take on the iPhone.

## Who writes what

| File                                                        | What                                      | Who                                     |
| ----------------------------------------------------------- | ----------------------------------------- | --------------------------------------- |
| `mobile/src/components/VoteButton.tsx`                      | P1                                        | Claude                                  |
| `mobile/src/api/client.ts`                                  | P2, the timeout                           | Claude                                  |
| `mobile/src/app/_layout.tsx`                                | P3 (`focusManager`), P7 (`ErrorBoundary`) | Claude                                  |
| `mobile/src/components/FormScreen.tsx`, `requests/[id].tsx` | P4, P6                                    | Claude                                  |
| `mobile/src/app/index.tsx`, `CommentThread.tsx`             | P5                                        | Claude                                  |
| `mobile/src/app/+not-found.tsx`                             | P6                                        | Claude                                  |
| `api/FeatureTracker.Api/Program.cs`                         | P8                                        | Claude                                  |
| `Comments/CommentStore.cs`, `CommentEndpoints.cs`           | P9, as decision D says                    | Claude (🧑 the data model, if D2 or D3) |
| `README.md`                                                 | P10                                       | Claude, 🧑 one section (decision F)     |
| `docs/screenshots/`                                         | The README's screenshots                  | 🧑 Jonathan, on the iPhone              |
| Tests                                                       | Everything below                          | Claude                                  |

### 🧑 Your pieces

1. **Decisions A–F** below.
2. **The iPhone checks** (below): Jest can't see layout, the foreground, or a real network.
3. **Screenshots** for the README, on the iPhone: the board, a request page with comments, the admin controls, and an empty filter. Light mode is enough. Claude says exactly which, and where to save them.
4. **Your README section** (decision F).

## Tests (Claude)

| File                                   | Covers                                                                                                                                                                         |
| -------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `__tests__/vote-button.test.tsx`       | P1: loading shows a disabled count with no sign-in; unreachable shows the note, not "Sign in to vote"                                                                         |
| `__tests__/api-client.test.ts`         | P2: a fetch that never answers fails after the timeout with the network message (Jest's fake timers); one answered in time isn't cut off; a caller's abort still reaches fetch |
| `__tests__/app-focus.test.tsx`         | P3: returning to the app refetches a stale query, and not a fresh one; the listener is removed on unmount                                                                      |
| `__tests__/request-screens.test.tsx`   | P4: pulling refetches the request and the comments. P6: a missing request says so, and "Back to the board" goes to `/`                                                        |
| `__tests__/board.test.tsx`             | P5: each filter's empty text; Active offers "Submit a request" signed in and "Sign in to submit one" signed out; a status filter offers neither                                |
| `__tests__/comments.test.tsx`          | P5: the empty thread's invitation, only for someone who can comment                                                                                                            |
| `__tests__/error-screens.test.tsx`     | P6: the not-found screen. P7: the boundary hides the error's text; "Try again" calls `retry`; every screen exports a boundary                                                  |
| `Integration/ErrorHandlingTests.cs`    | P8: with the database unreachable, `GET /requests` throws inside EF Core and answers 500 Problem Details with no exception text; a bodiless 404 stays bodiless                  |
| `Integration/CommentStoreTests.cs`     | P9: an EF Core interceptor deletes the earlier comment just before the read-back: `Removed` (409). And decision D's accepted case: a retry after the delete is saved again (201) |

Each new test is checked by breaking the code on purpose and seeing it fail, as in M6–M8.

## Checked on the iPhone

- **P1:** stop the API, close and reopen Expo Go while signed in: the vote buttons show counts and "Can't reach the API", not "Sign in to vote".
- **P2:** turn Wi-Fi off (cellular on) and pull to refresh: a message within the timeout, not a minute of spinner.
- **P3:** leave the app on the board, add a vote from curl, wait 30 s, come back to Expo Go: the count updates by itself.
- **P4:** pull down on a request page after changing its status from another account.
- **P5, P6:** an empty filter; a deleted request; for the unknown route, open `exp://<your-ip>:8081/--/nope` in Safari on the phone (Expo Go opens it).
- The screenshots.

### Found by the P2 check

P2 failed on the iPhone, for two reasons the Jest tests couldn't see:

- **Retries.** The app's query cache kept TanStack Query's default of 3 more tries, and the test helper turns retries off. With the 15-second timeout, an unreachable API meant about a minute before any message. Now (`api/queryClient.ts`, `shouldRetry`) only a 5xx is tried again, once. "Couldn't reach the API" already offers Retry and pull to refresh. `query-client.test.tsx` uses the app's real client, so the setting can't hide behind the helper again.
- **A failed refresh said nothing.** With rows on screen, a failed pull to refresh stopped the spinner and left the old list looking current. On the request page, it replaced the whole page with "Couldn't load this request." Both now keep what's shown and add "Couldn't refresh. Showing what was loaded earlier." with Retry (`RefreshProblem`). The full-page message is only for a first load that failed (`isLoadingError`).
- **The request page's loading spinner was out of sight.** It sat at the top of the screen, under iOS 26's glass header, so a slow first load looked like an empty page for 15 seconds. It's centered now. (The same trap as M3's `FormScreen`; Jest can't see layout.)
- **The recheck** showed the message late once, before working twice: with the board fresh (6 seconds after loading) and stale (over 2 minutes). The likeliest cause of the late one is that the phone was still running the code from before the retry fix. Temporary logging, since removed, also showed why logs can't help here: with Wi-Fi off, the phone can't send them to Metro.

## Coming from Next.js

| Your old M10 (polish)                                     | Here                                                                                                     |
| --------------------------------------------------------- | -------------------------------------------------------------------------------------------------------- |
| `error.tsx` with `retry()`                                | Expo Router's `ErrorBoundary` export, with `retry`                                                       |
| `not-found.tsx`                                           | `+not-found.tsx`                                                                                         |
| The browser refetching on tab focus (TanStack, by itself) | `focusManager` + `AppState`: a phone app has no window, so you tell TanStack when it's "focused"         |
| Next's built-in error page for a server crash             | ASP.NET Core's `UseExceptionHandler` + `AddProblemDetails`: a JSON body the app can read, details hidden |
| Suspense fallbacks shaped like the content                | Spinners, or placeholders (decision A)                                                                   |
| Playwright end-to-end tests                               | Maestro, if decision E says so                                                                           |

## Decisions

### 🧑 A. Loading: spinners or placeholders?

| Option                                     | For                                                                               | Against                                                                  |
| ------------------------------------------ | --------------------------------------------------------------------------------- | ------------------------------------------------------------------------ |
| **1. Spinners stay** (`ActivityIndicator`) | The platform's own look. On a phone, sections load top to bottom, so little jumps | Plainer                                                                  |
| **2. Placeholders** shaped like the rows   | What your old M10 did; reads as "designed"                                        | A shimmer component to write and test, for a fraction of a second's view |

I'd pick **1**. Your old M10 needed placeholders because the browser page jumped; here it barely does.

### 🧑 B. Offline: messages, or also an "offline" banner?

| Option                                                                  | For                                                                                                               | Against                                                                                                                                                                                               |
| ----------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **1. Messages and Retry** (today's), plus P2's timeout and P3's refetch | No package. Each section already says it couldn't reach the API and offers Retry; P3 refreshes when you come back | No single "you're offline" signal                                                                                                                                                                     |
| **2. Also `onlineManager`** with `expo-network`, and a banner           | One clear banner; queries pause offline and resume by themselves when the network returns                         | A package to install. "Online" only means the phone has a network, not that it can reach a Mac on the Wi-Fi: the case that actually happens here (the API stopped, or the Mac asleep) shows no banner |

I'd pick **1**. Option 2's banner would be wrong in exactly the case you'll hit most while developing.

### 🧑 C. How long before a call gives up (P2)?

**15 seconds** is my suggestion: far above a normal answer on Wi-Fi (well under a second), and well below iOS's own minute. `ApiStatus`'s check keeps its own shorter limit.

### 🧑 D. A deleted comment's submission key (P9; /code-review on PR #11, findings 3 and 4)

Deleting a comment frees its key. Two effects:

- **Revive:** a retry after the delete inserts the comment again (201). No worse than posting a new one: it doesn't get around moderation, and it's rate-limited.
- **Wrong 404:** a repeat whose earlier comment is deleted between `ON CONFLICT` and the read-back gets "This request no longer exists".

| Option                                                                                                         | Revive           | Wrong 404 | Cost                                                                                                |
| -------------------------------------------------------------------------------------------------------------- | ---------------- | --------- | --------------------------------------------------------------------------------------------------- |
| **1. Fix the answer only:** an empty read-back gets **409** "Your comment was removed." (a new `AddOutcome`)   | Stays (harmless) | Fixed     | Small. The app already shows a 409's message and drops the key                                      |
| **2. Soft delete:** `comments.deleted_at`; deleting sets it, lists hide it, a retry finds the row and gets 409 | Fixed            | Fixed     | 🧑 Your entity change and migration; every comment query must filter, and deleted text stays stored |
| **3. Tombstones:** a table of used `(author_id, submission_key)` pairs, written on delete                      | Fixed            | Fixed     | 🧑 Your new table and migration, and the insert checks it in the same transaction                   |

I'd pick **1**. The revive is harmless, and options 2 and 3 add a table or column that every query must respect, for a race that needs a lost response and an admin's delete in the same moment.

**With option 1, the 409 covers only the race:** a delete that lands between `ON CONFLICT` and the read-back. A retry that arrives after the delete finds no row with its key, so the comment is saved again (201). Telling those apart needs a record of deleted keys (options 2 and 3).

### 🧑 E. Maestro end-to-end flow?

| Option                                                                      | For                                                                                   | Against                                                                                                                                                                          |
| --------------------------------------------------------------------------- | ------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **1. Skip it**                                                              | The Jest screen tests and 450+ API tests already cover the rules; no Xcode to install | No test that drives the real app                                                                                                                                                 |
| **2. One flow:** sign in as the demo, open a request, see "Sign up to vote" | Shows Maestro on the CV; catches what Jest can't (navigation, the real network)       | Xcode (about 10 GB) and an iOS simulator; a development build or Expo Go in the simulator; slow to run in CI (macOS runners, free for this public repo but much slower to start) |

I'd pick **1** for M9, and mention Maestro as a possible next step in the README. You said in PLAN.md you'd decide here.

### 🧑 F. Your section of the README

The README is the portfolio's front page. I'd write the setup, architecture and testing sections. **You write one short section in your own words**: "Why I built this" or "What I learned moving from Next.js to .NET and Expo". A reviewer can tell the difference, and the interview questions will be about exactly that. Your call on which, or neither.

## Out of scope

- **Submitting a request twice after a timeout** (P2's note): a submission key for `POST /requests`, like M7's for comments, would fix it. A later milestone, if you want it.
- Dark mode, a custom look or design system, app icons and a splash screen beyond Expo's defaults.
- Offline writes (queueing a vote until the network returns).
- Accessibility beyond what each change needs (labels and roles on new buttons are in).
- Deploying the API or publishing the app (PLAN.md: local only).

## Jonathan's decisions

**A.** Spinners stay. On a phone, placeholders that jump as content loads feel worse than a short spinner.

**B.** Messages and Retry only, no offline banner. The phone is usually online even when the API on my Mac isn't reachable, so a banner would mislead in the most common case.

**C.** A 15-second timeout on API calls: long enough for a slow connection, and much shorter than iOS's one-minute wait.

**D.** Fix only the wrong answer: a retry with a deleted comment's key gets 409 "Your comment was removed." The other options need a data-model change and a migration for a rare case.

**E.** Skip Maestro for now. It needs Xcode and a simulator. The README mentions it as a possible next step.

**F.** I'll write one short README section in my own words. The known gap (a timed-out request submit could save twice, since only comments have a submission key) goes in the README's known limitations.
