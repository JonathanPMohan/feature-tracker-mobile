# Spec: submit and browse (M5)

**Owner:** Claude writes the endpoints, queries, validation, the rate-limit helper, the app's screens and all tests. **Jonathan writes the permission check and the submit endpoint's authorization steps** (🧑 below), and makes the decisions at the end. M5's Claude Code skill is **writing and reviewing tests with Claude**.

M5 is the first app code on top of the M4 tables. After it, anyone can browse the board on the phone, and signed-in users can submit requests. The rules are your old M5's S1–S16, adapted for an API and a phone; your old decisions A (active requests by default) and B ("try again in N minutes") carry over.

## Rules

**Server** means it holds even when someone skips the app and calls the API directly.

### Browsing (anyone, signed in or not)

| #   | Rule                                                                                                                                                                                                           |
| --- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| S1  | `GET /requests` lists requests with id, title, status, vote count, author's display name and creation time. No sign-in needed.                                                                                 |
| S2  | Sorted by votes (highest first), then newest, then id, so ties never shuffle between pages.                                                                                                                    |
| S3  | 20 per page, chosen with `?page=N`. A bad value (`0`, `-1`, `abc`) means page 1 (M0's `PageParam.Parse`, finally used). A page past the end returns an empty list, not an error.                               |
| S3a | **Server:** a huge page (`?page=2147483647`) returns an empty list, never a 500. The offset `(page - 1) * 20` overflows `int`, so it's computed safely. _(M0's `/code-review` finding #4, carried here.)_      |
| S4  | With no filter, only **active** requests (open, planned, in progress: old decision A). `?status=shipped` gives one status; `?status=all` gives every status. An unknown value means the default, not an error. |
| S5  | `GET /requests/{id}` returns one request with its description. Any id that isn't an existing request, including `abc`, `0` and one too big for `int`, gets **404**.                                            |
| S6  | **Server:** no response ever includes an email. Text is returned as text; the app shows it as text.                                                                                                            |

### Submitting (signed in)

| #   | Rule                                                                                                                                                                                                                                                                    |
| --- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| S7  | **Server:** `POST /requests` refuses a visitor with **401**, even sent directly, and saves nothing.                                                                                                                                                                     |
| S8  | **Server:** title 1–120 and description 1–5,000 characters, counted as Postgres counts, trimmed, with `\r\n` counted once, and at least one visible character, using M3's `TextRules`. This is also what catches the invisible characters M4 recorded as a known limit. |
| S9  | Errors show next to the field, and the form keeps what was typed (as M3's screens do).                                                                                                                                                                                  |
| S10 | **Server:** the request and the author's vote are saved in one transaction, so a new request starts at 1 vote. If either insert fails, neither is saved.                                                                                                                |
| S11 | After submitting, the app opens the new request, and the board shows it straight away (no stale list).                                                                                                                                                                  |

### Rate limits (PLAN.md, plus the actions M3 and M4 added)

| #   | Rule                                                                                                                                                                                                                                                                                                      |
| --- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| S12 | **Server:** 10 submits per user per hour; the 11th gets **429** with "Try again in N minutes" (rounded up, never 0) and a `Retry-After` header, and saves nothing.                                                                                                                                        |
| S13 | **Server:** the check and the increment are one SQL statement (`INSERT … ON CONFLICT … DO UPDATE … WHERE count < limit`), so 15 submits at the same moment let exactly 10 through.                                                                                                                        |
| S14 | A refused attempt uses no quota. Neither does invalid input or a visitor's attempt, because the endpoint checks those first (S15).                                                                                                                                                                        |
| S15 | Every write endpoint runs PLAN.md's five steps in order: **who is this → are they allowed → is the input valid → under the limit → save.**                                                                                                                                                                |
| S16 | Limits are per subject and per action: one user hitting a limit doesn't affect another, and submits don't use up sign-ups. When the window ends, the count starts again. The demo account shares one limit (PLAN.md).                                                                                     |
| S17 | **Server:** register is limited to 5 per hour **per IP address** (PLAN.md), and `/auth/demo` per IP too (decision B). The address comes from the connection itself, **never** from a request header such as `X-Forwarded-For`, which anyone can fake; M4 tightened the `subject` column for exactly this. |
| S18 | The helper reads "now" from the app's `TimeProvider`, not from the database's `now()`, so tests move time with M3's fake clock.                                                                                                                                                                           |

## The API's shape for the app

- **Status codes, not `ok: false`:** 401 visitor, 403 not allowed, 400 invalid (errors per field), 404 not found, 429 rate limited, 201 created (with a `Location` header).
- **OpenAPI → TypeScript:** the API describes itself (`/openapi/v1.json`, .NET 10's built-in OpenAPI), and `openapi-typescript` turns that into `mobile/src/api/schema.d.ts`. The app's types for requests, errors and responses come from the C# records, so a renamed field breaks the app's type check, not the app at runtime. CI checks the generated file is up to date.
- **TanStack Query** in the app: caching, loading and error states, pull to refresh, and "refresh the board after submitting" (S11). It's what `ApiStatus` did by hand in M2.

## Who writes what

| File                                                                | What                                                                  | Who                  |
| ------------------------------------------------------------------- | --------------------------------------------------------------------- | -------------------- |
| `Permissions.cs`                                                    | `CanSubmitRequest(AppUser? user)`                                     | 🧑 Jonathan          |
| `Requests/SubmitRequestEndpoint.cs`                                 | `POST /requests`, with marked slots for steps 1, 2 and 4              | Claude, 🧑 the slots |
| `RateLimiting/RateLimiter.cs`                                       | `TryConsumeAsync(subject, action)`, the limits, the one SQL statement | Claude               |
| `Requests/RequestInput.cs`                                          | S8's validation                                                       | Claude               |
| `Requests/RequestQueries.cs`, `Requests/BrowseEndpoints.cs`         | `GET /requests`, `GET /requests/{id}`                                 | Claude               |
| `Auth/AuthEndpoints.cs`                                             | Register and demo sign-in rate limits (S17)                           | Claude               |
| OpenAPI, `schema.d.ts`, CI check                                    | The generated types                                                   | Claude               |
| `mobile/src/app/index.tsx`, `requests/[id].tsx`, `requests/new.tsx` | The board, a request's page, the submit form                          | Claude               |
| Tests                                                               | All of them                                                           | Claude               |

### 🧑 Your pieces

As in M3: Claude writes everything first, with your parts throwing `NotImplementedException`, so the tests that need them fail until you fill them in.

**1. `CanSubmitRequest`**, a plain function of its input:

```csharp
public static bool CanSubmitRequest(AppUser? user)
```

| Who              | Result                                                 |
| ---------------- | ------------------------------------------------------ |
| Visitor (`null`) | `false`                                                |
| Signed-in user   | `true`                                                 |
| Admin            | `true`                                                 |
| Demo account     | `true` (reviewers need to try submitting; your old M5) |

**2. Steps 1, 2 and 4** in `SubmitRequestEndpoint`. Steps 3 (valid) and 5 (save) are written:

1. **Who is this:** `await currentUser.GetAsync()` (M3).
2. **Are they allowed:** a visitor gets 401; anyone `CanSubmitRequest` refuses gets 403. _(Visitor before validation: your old M5's `/code-review` finding 7.)_
3. _(valid: written)_
4. **Under the limit:** `await rateLimiter.TryConsumeAsync(RateLimitSubject.ForUser(user), RateLimitAction.Submit)`, and return the 429 it describes if refused.
5. _(save: written)_

The result types for each refusal are in the file. Why this order: only step 4 has a side effect (it counts), so it runs after every step that can refuse.

## The rate-limit helper (Claude)

```csharp
Task<RateLimitResult> TryConsumeAsync(string subject, RateLimitAction action);
// RateLimitResult: Allowed, or Refused(TimeSpan retryAfter)
```

One statement on your `rate_limit_counters` table:

- no row, or the old window ended → a row with count 1 and a new `window_start`
- otherwise add 1, **only if** the count is under the limit (a `WHERE` on the update)
- no row returned → refused, with the time until the window ends

Postgres locks the row during the update, so two calls can't both read 9 and write 10. Subjects come from `RateLimitSubject.ForUser(user)` (`user:<id>`) and `ForIp(address)` (`ip:<address>`, IPv4-mapped addresses normalized to plain IPv4), so the `user:`/`ip:` format is written in one place.

| Action         | Limit             | Subject           |
| -------------- | ----------------- | ----------------- |
| `sign_up`      | 5 per hour        | IP                |
| `submit`       | 10 per hour       | user              |
| `demo_sign_in` | decision B        | IP                |
| `vote`         | 60 per minute     | user (used in M6) |
| `comment`      | 20 per 10 minutes | user (used in M7) |

Login keeps M3's lockout and no rate limit: `login` isn't in your M4 CHECK, and adding it would be a new decision.

## Tests (Claude)

| File                                                          | Type        | Covers                                                                                                                                                                               |
| ------------------------------------------------------------- | ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `Unit/PermissionsTests.cs`                                    | unit        | `CanSubmitRequest`: the four rows                                                                                                                                                    |
| `Unit/RequestInputTests.cs`                                   | unit        | S8: trimming, `\r\n` once, emoji, both sides of each limit, invisible characters                                                                                                     |
| `Unit/RateLimitSubjectTests.cs`                               | unit        | `user:`/`ip:` subjects; IPv4-mapped IPv6 normalized                                                                                                                                  |
| `Integration/RateLimiterTests.cs`                             | integration | S12, S13, S16, S18: the 10th allowed and 11th refused, 15 at once → exactly 10, the window resetting (fake clock), per subject, per action, "N minutes" never 0                      |
| `Integration/BrowseTests.cs`                                  | integration | S1–S6: sort with ties, paging, the huge page, filters and the unknown filter, 404 for odd ids, no emails                                                                             |
| `Integration/SubmitRequestTests.cs`                           | integration | S7, S10, S12, S14, S15 through the real endpoint: a visitor saves nothing and uses no quota; invalid input uses no quota; a new request starts at 1 vote; the transaction rolls back |
| `Integration/AuthRateLimitTests.cs`                           | integration | S17: the 6th sign-up from one IP refused; another IP fine; a header can't change the IP                                                                                              |
| `mobile/__tests__/board.test.tsx`, `request-screens.test.tsx` | unit        | Board rows, filter, empty and error states, paging per decision A; the submit form's field errors; a visitor sent to sign in                                                         |
| `form-screens.test.tsx`                                       | unit        | The submit form added to the M3 guard (`FormScreen`)                                                                                                                                 |

**M5's skill:** for one test file of your choice, read it before it's finished and ask me why each case is there, or which case is missing. Then for `SubmitRequestTests`, which tests your slots, ask Claude Code to list what it _doesn't_ cover. Writing and reviewing tests with Claude means questioning them, not just running them.

## Checked on the iPhone

The board loads; the filter changes it; scrolling or paging works per decision A; pull to refresh; open a request; submit as a signed-in user and land on it with 1 vote; it's on the board; as a visitor, "New request" leads to sign in; the 11th submit in an hour says "Try again in N minutes" (or check with `curl`).

## Coming from Next.js

| Your old M5                               | Here                                                     |
| ----------------------------------------- | -------------------------------------------------------- |
| A server component reading `searchParams` | `GET /requests?status=&page=`, called by the app         |
| The submit server action                  | `POST /requests`: a real endpoint with real status codes |
| `notFound()`                              | 404                                                      |
| `revalidatePath("/")` after submitting    | TanStack Query's `invalidateQueries`                     |
| `useActionState` returning errors         | A 400 with errors per field (M3's pattern)               |
| Zod                                       | `RequestInput` validation, reusing M3's `TextRules`      |
| `parsePageParam`                          | `PageParam.Parse`, written in M0 for exactly this        |
| Page numbers in links                     | Decision A                                               |

## 🧑 Decisions

Write a sentence for each under "Jonathan's decisions".

### A. Paging on a phone

Your old board had page numbers. Phones usually scroll.

| Option                                     | How                                                                              | For                                                              | Against                                                                                                                                                                                              |
| ------------------------------------------ | -------------------------------------------------------------------------------- | ---------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Infinite scroll on top of page numbers** | The app loads page 1, then page 2 when you near the end; the API stays `?page=N` | What people expect on a phone; the API and its tests stay simple | The order is by votes, which change: between loading page 1 and page 2, a request can move and appear twice or not at all. The app drops duplicates by id; a skipped one shows after pull to refresh |
| **Page numbers**                           | "Page 2 of 7" with Previous and Next                                             | Same as your old app; no duplicates                              | Tapping small buttons to browse is unusual on a phone                                                                                                                                                |
| **Infinite scroll with a cursor**          | "Requests after this one" instead of a page number                               | No duplicates or skips                                           | Hard here: the sort key is a vote count computed on read (your old decision B), so the cursor must carry the count, the date and the id, and still can't stop votes changing underneath              |

I'd pick **infinite scroll on top of page numbers**, with duplicates dropped by id. It's what TanStack Query's `useInfiniteQuery` is built for.

### B. The demo sign-in limit

`/auth/demo` needs no password, so it's the easiest endpoint to hammer. Each call issues tokens, which is cheap, but unlimited calls still cost something.

| Option                              | For                                                            | Against                                          |
| ----------------------------------- | -------------------------------------------------------------- | ------------------------------------------------ |
| **20 per hour per IP**              | Plenty for a reviewer trying the app, signing out and in again | A classroom or office behind one IP could hit it |
| **5 per hour per IP**, like sign-up | Consistent with sign-up                                        | A reviewer testing sign-out could run out        |

I'd pick **20 per hour**. It's an M4 action already (`demo_sign_in`), so only the number is new.

## Out of scope

Voting (M6), including "have I voted" on the board; comments (M7); admin status changes and deletes (M8); text search (not in v1); login rate limits (M3's lockout covers it); sample data on the board.

## Jonathan's decisions

**A.** Infinite scroll on top of page numbers: the app loads the next page as you near the end, and the API keeps ?page=N. Duplicates are dropped by id, and pull to refresh fixes any request skipped when votes change. A cursor wouldn't fully solve the problem, since votes change underneath it.

**B.** 20 demo sign-ins per hour per IP, so a reviewer can sign out and back in freely. The demo can't vote, comment, or become an admin, so the higher limit adds little risk.
