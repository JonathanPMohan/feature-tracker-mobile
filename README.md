# Feature Tracker Mobile

A feature request board. Submit ideas, vote on them, discuss them, and see what's planned, in progress or shipped. It's built as a **.NET API** and a **React Native app with Expo**.

It's a rebuild of my Next.js feature request tracker in a new stack, with the same product rules. I wrote it milestone by milestone with Claude Code: each milestone had a spec, its own branch and PR, CI, and a code review.

<table>
  <tr>
    <td><img src="docs/screenshots/board.png" alt="The board: requests sorted by votes, with status filters" width="230"></td>
    <td><img src="docs/screenshots/request.png" alt="A request's page, with its votes and comments" width="230"></td>
    <td><img src="docs/screenshots/admin.png" alt="An admin's status control and delete buttons" width="230"></td>
    <td><img src="docs/screenshots/empty-filter.png" alt="An empty filter saying what's empty" width="230"></td>
  </tr>
  <tr>
    <td align="center">The board</td>
    <td align="center">A request</td>
    <td align="center">Admin controls</td>
    <td align="center">An empty filter</td>
  </tr>
</table>

## What it does

- **Browse** the board without an account: requests sorted by votes, filtered by status, with infinite scroll and pull to refresh.
- **Sign up or sign in** (email and password), or try the **demo account** in one tap. The demo can look around but can't vote, comment or become an admin.
- **Submit** a request, **vote** on active ones (the button responds at once and settles on the server's answer), and **comment** on any of them.
- **Admins** change a request's status (open, planned, in progress, shipped, declined) and delete requests or comments.
- **Rate limits** on sign-up (per IP), and on submitting, voting and commenting (per user).

## Architecture

```mermaid
flowchart TB
    phone["<b>iPhone</b> · Expo Go<br/>Expo Router screens<br/>TanStack Query cache<br/>token in the Keychain (expo-secure-store)"]
    api["<b>ASP.NET Core API</b> · .NET 10 Minimal APIs<br/>Identity bearer tokens<br/>Permissions.cs · RateLimiter<br/>EF Core 10"]
    db[("<b>PostgreSQL 18</b><br/>Docker")]
    openapi["OpenAPI document"]
    types["schema.d.ts<br/>(the app's TypeScript types)"]

    phone -- "HTTP over Wi-Fi<br/>Authorization: Bearer &lt;token&gt;" --> api
    api -- "JSON · Problem Details for errors" --> phone
    api --> db
    api -. "written on every build" .-> openapi
    openapi -. "openapi-typescript" .-> types
    types -. "imported by" .-> phone
```

| Part         | Technology                                                                                               |
| ------------ | -------------------------------------------------------------------------------------------------------- |
| API          | ASP.NET Core (.NET 10, Minimal APIs), C#, ASP.NET Core Identity with bearer and refresh tokens           |
| Database     | PostgreSQL 18 with Entity Framework Core 10 and code-first migrations                                    |
| Mobile       | React Native, Expo (SDK 58), Expo Router, TanStack Query, TypeScript (strict)                            |
| Shared types | The API's OpenAPI document generates the app's TypeScript types, so the two can't drift apart            |
| Tests        | xUnit with `WebApplicationFactory` and Testcontainers (API); Jest and React Native Testing Library (app) |
| CI           | GitHub Actions: an API job and a Mobile job, both required on `main`                                     |

### Every write endpoint runs five steps, in this order

1. **Who is this?** The token gives the user, and the role is read from the database on every request, so a demoted admin loses access at once.
2. **Are they allowed?** One function per action in [`Permissions.cs`](api/FeatureTracker.Api/Permissions.cs). A visitor gets 401. A signed-in user who isn't allowed gets 403, with a message that says why.
3. **Is the input valid?** If not, 400 with an error for each field.
4. **Under the rate limit?** One atomic `INSERT … ON CONFLICT` on a Postgres counter. It's the only step with a side effect (it uses quota), so nothing that can still refuse runs after it.
5. **Do it.** An EF Core query or transaction.

Every rule is enforced **on the server**. The app hides buttons that won't work, but that's a convenience, not a security control.

A few details worth a look:

- **Votes are "set", not "toggle":** `PUT` and `DELETE /requests/{id}/vote`, so a retry can never undo a vote.
- **A comment carries a submission key** (a UUID the app makes), so a retry after a lost response never posts it twice.
- **A vote and a status change at the same moment can't leave a vote on a decided request.** The vote locks the request's row (`SELECT … FOR SHARE`) and checks the status again under the lock. The tests prove it by holding a change uncommitted on a second connection, and watching the API wait for it in `pg_stat_activity`.

## How it was built

Each milestone in [`docs/PLAN.md`](docs/PLAN.md) has a spec in [`docs/specs/`](docs/specs), written and agreed **before** any code: numbered rules, who writes what, the tests, and my decisions with their reasons.

- **I wrote the data model and every permission check,** including each endpoint's "who is this" and "are they allowed" steps, and the tests that prove who gets refused.
- **Claude Code wrote the rest** around stubs of my parts, and every other test, with comments explaining what each one proves. I reviewed all of it.
- **Each PR** went through CI, `/code-review` (and `/security-review` for the admin endpoints), and an iPhone check before a squash merge.

| Milestone | Spec                                                      |
| --------- | --------------------------------------------------------- |
| M0        | [Setup and C# primer](docs/specs/m0-setup.md)             |
| M1        | [GitHub and CI](docs/specs/m1-github-ci.md)               |
| M2        | [Database foundation](docs/specs/m2-database.md)          |
| M3        | [Auth, roles and the demo account](docs/specs/m3-auth.md) |
| M4        | [Data model](docs/specs/m4-data-model.md)                 |
| M5        | [Submit and browse](docs/specs/m5-submit-and-browse.md)   |
| M6        | [Voting](docs/specs/m6-voting.md)                         |
| M7        | [Comments](docs/specs/m7-comments.md)                     |
| M8        | [Admin](docs/specs/m8-admin.md)                           |
| M9        | [Polish and README](docs/specs/m9-polish.md)              |

## Why I built this

I'm a product manager returning to hands-on development, and I'm starting a role on a team that builds with React, .NET, React Native, and Expo, and works heavily with Claude. I'd already revisited my coding skills with a feature request tracker in Next.js, so I rebuilt the same product in this stack to learn it before day one.

Keeping the product the same let me focus on the stack. Every rule from the first version carried over, and the interesting part was how each one changed: a Server Action became an API endpoint with real status codes, Drizzle became Entity Framework Core, and a web form became a phone app that has to handle dropped connections and expired tokens.

I designed the data model, wrote the permission checks and the authorization steps in every endpoint, and made the product and design decisions. Claude Code wrote the rest under specs I approved, and I reviewed all of it. The walkthroughs in each spec are where I tested the rules myself: voting with curl around a disabled button, replaying submission keys, and racing five comments at once.

## Run it locally

You need the .NET 10 SDK, Node 26, Docker, and Expo Go on a phone on the same Wi-Fi as your computer.

```sh
# The database: Postgres 18 on localhost:5433
docker compose up -d

# The API → http://localhost:5080 (and your computer's address on the Wi-Fi)
dotnet tool restore
dotnet ef database update --project api/FeatureTracker.Api
dotnet run --project api/FeatureTracker.Api -- seed-demo   # the demo account (safe to run twice)
dotnet run --project api/FeatureTracker.Api

# The app
cd mobile
cp .env.example .env.local   # then set your computer's address: ipconfig getifaddr en0
npm ci
npx expo start               # scan the QR code with the phone's camera
```

To make yourself an admin: `dotnet run --project api/FeatureTracker.Api -- make-admin <your email>` (it refuses the demo account).

## Tests

```sh
dotnet test api/FeatureTracker.slnx   # needs Docker: each run gets a fresh Postgres (Testcontainers)
cd mobile && npm run typecheck && npm run lint && npm test
```

The API's tests call the real endpoints in memory, against a real database, and check both the answer and what was (or wasn't) saved. A pre-commit hook runs formatting, type checks, lint and the unit tests: enable it in a fresh clone with `git config core.hooksPath .githooks`.

## Known limitations

- **Local only.** The API runs on your computer, and the phone reaches it over Wi-Fi without HTTPS. Deploying it would need HTTPS, a hosted database, and `UseForwardedHeaders` configured for the proxy in front of it (the per-IP rate limits read the connection's address).
- **Submitting a request can save it twice** if the network drops (or the 15-second timeout passes) after the server saved it and the app retries. Votes and comments are safe to retry; requests have no submission key yet.
- **A deleted comment can come back** if its author's app retries an earlier send after an admin deleted it. It's no worse than posting it again, and it's still rate-limited.
- **iOS only, in Expo Go.** The app hasn't been checked on Android, and there's no standalone build.

## Possible next steps

- **An end-to-end test with [Maestro](https://maestro.mobile.dev)** that drives the real app in the iOS simulator (sign in as the demo, open a request, see that voting is closed to it).
- **A React web client** against the same API and the same generated types.
- **A submission key for new requests,** like the comments have.
