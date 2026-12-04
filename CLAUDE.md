# Feature Tracker Mobile

A .NET API and an Expo mobile app for the feature request board. Jonathan is rebuilding his Next.js tracker in this stack to learn it before a new job. The plan, the product rules and the milestones are in `docs/PLAN.md`. Each milestone's spec is in `docs/specs/`.

## Working agreement

- **One milestone at a time**, on its own branch (`m<N>-<name>`), with a spec in `docs/specs/` written and read **before** any code.
- **Jonathan writes the data model and the permission checks**, including each endpoint's "who is this" and "are they allowed" steps. Claude writes everything around them and stubs his parts with `throw new NotImplementedException()`, so the tests fail until he fills them in. **Never write his parts for him**; review them instead.
- **Claude writes all tests**, with comments explaining what each test proves and why. Jonathan studies them.
- **Explain for someone rusty**, especially C# and .NET. Compare each new idea to his Next.js / Drizzle / Better Auth project (`docs/PLAN.md` has the concept map).
- **Jonathan runs installs himself.** Give him the command and what it does.
- **Claude makes the git commits.** Before each one, show `git status` and the exact commit message. **Never push without asking.**
- Ask first before installing packages, running migrations, pushing, anything on GitHub, or deleting files.
- **`~/Desktop/projects/feature-request-tracker` is read-only.** Read its docs for reference; never create, edit or delete anything there. `.claude/settings.json` denies the Edit, Write and NotebookEdit tools there. Shell commands can't be blocked by path reliably, so never aim a writing command (`sed -i`, `mv`, `cp`, `>`, `npm install`) at that folder; the approval prompt is only the last line of defense. Some allowed read commands can write too: never pass `--output` to `git diff`, `git show` or `git log`, and never `-u` (update snapshots) to tests without asking.
- Product rules and Jonathan's earlier decisions carry over from that project's specs unless a spec here says otherwise.

## The endpoint order (every write endpoint)

1. **Who is this?** The token gives the current user.
2. **Are they allowed?** `Permissions` (Jonathan's).
3. **Is the input valid?**
4. **Under the rate limit?** This is the only step with a side effect (it uses quota), so nothing that can still refuse may run after it. **The one exception:** a refusal that only the save itself can detect without a race, decided by the database in step 5, such as a request deleted since step 2 (404, M6 and M7) or a submission key already used for a different comment (409, M7's decision D). A separate check before step 4 would be a second query that two requests at the same moment could both pass.
5. **Do it:** EF Core query or transaction.

Every rule is enforced **on the server**. Hiding a button in the app is a convenience, not a security control.

## Layout

```
api/FeatureTracker.slnx          the .NET solution
api/FeatureTracker.Api/          the API (Minimal APIs)
api/FeatureTracker.Api.Tests/    Unit/ (no database) · Integration/ (Testcontainers, from M2)
mobile/                          the Expo app. Screens in src/app/; tests in __tests__/, never in src/app/
docs/                            PLAN.md, specs/, csharp-primer.md
.githooks/pre-commit             format, type checks, lint, unit tests
global.json                      pins the .NET 10 SDK (.NET 11 is also installed)
```

## Commands

Run these from the repo root unless noted.

| What                | Command                                                                 |
| ------------------- | ----------------------------------------------------------------------- |
| Run the API         | `dotnet run --project api/FeatureTracker.Api` → http://localhost:5080   |
| API tests           | `dotnet test api/FeatureTracker.slnx` (integration tests need Docker running) |
| API unit tests only | `dotnet test api/FeatureTracker.slnx --filter "FullyQualifiedName~FeatureTracker.Api.Tests.Unit."` |
| Fix C# formatting   | `dotnet format api/FeatureTracker.slnx`                                 |
| Dev database        | `docker compose up -d` (Postgres 18 on `localhost:5433`), `docker compose stop` |
| New migration       | `dotnet ef migrations add <Name> --project api/FeatureTracker.Api --output-dir Data/Migrations` (Jonathan runs it) |
| Apply migrations    | `dotnet ef database update --project api/FeatureTracker.Api` (Jonathan runs it) |
| Make an admin       | `dotnet run --project api/FeatureTracker.Api -- make-admin <email>` (refuses the demo account) |
| Create the demo     | `dotnet run --project api/FeatureTracker.Api -- seed-demo` (safe to run twice) |
| Run the app         | `cd mobile && npx expo start`, then scan the QR code with the iPhone    |
| App checks          | `cd mobile && npm run typecheck && npm run lint && npm test`            |
| Regenerate API types | `cd mobile && npm run generate:api` after any change to an endpoint or a C# request/response record (CI fails if `api/openapi/` or `schema.d.ts` is stale). It runs openapi-typescript through `npx` at a pinned version, because no release supports the app's TypeScript 6 yet; switch to a dev dependency when one does. |
| Add an app package  | `cd mobile && npx expo install <pkg>` (never `npm install <pkg>`: Expo picks SDK-compatible versions) |

## Conventions

- **C#:** nullable reference types on and warnings as errors (`api/Directory.Build.props`). Style comes from `.editorconfig`: file-scoped namespaces, `_camelCase` private fields, braces always. Namespaces match folders.
- **Tests:** unit tests go in the `FeatureTracker.Api.Tests.Unit` namespace (the pre-commit hook selects them by name). Integration tests go in `…Tests.Integration` and join `[Collection(PostgresCollection.Name)]`. They call the API through `fixture.Factory.CreateClient()`, check the database through a scope from `fixture.Factory.Services`, and create their own `ApiFactory` only when they need different configuration (like `HealthTests`' unreachable database). **Exception:** tests of the database's own rules (`DataModelTests`) use raw SQL through `Integration/Sql.cs` (Npgsql on `fixture.ConnectionString`), on purpose: they must hold for code that bypasses the entities, they compile before the entities exist, and EF Core's `SqlQueryRaw` can't run `INSERT … RETURNING`. Test names read as sentences: `Anything_else_means_the_first_page`. Reference the old project's rule IDs (S3, V4, …) where a test proves one.
- **Migrations:** never edit an existing file in `Data/Migrations/` (a Claude Code hook in `.claude/settings.json` blocks it). Fix a migration with a new one.
- **Mobile tests:** React Native Testing Library 14: `render` **and `fireEvent`** are async, so always `await` them. Mock SecureStore with `test-utils/secureStoreMock` and the API with `test-utils/fakeApi`. Every API call goes through `apiFetch` (`mobile/src/api/client.ts`).
- **App data:** fetch through TanStack Query (`useQuery`, `useInfiniteQuery`) and the functions in `mobile/src/api/`, never `fetch` in a screen. Types come from the generated `schema.d.ts`. Test screens with `renderWithProviders` and the `expoRouterMock` stand-in (`test-utils/`).
- **Rate limits:** step 4 of a write endpoint calls `RateLimiter.TryConsumeAsync` with a subject from `RateLimitSubject` (never build `user:`/`ip:` strings by hand); the IP is always the connection's, never a header. **If the API is ever deployed behind a reverse proxy or load balancer,** the connection's IP is the proxy's, and every client would share one counter: configure `UseForwardedHeaders` with `KnownProxies`/`KnownNetworks` set to that proxy first, so only its header is trusted (/code-review on PR #7). Until then (local only), no forwarded header is read at all.
- **Form screens** scroll inside `FormScreen` (`mobile/src/components/FormScreen.tsx`), never a plain `ScrollView`: on iOS 26 the header is translucent glass over the content, and a plain one hides the first field under it (found on the iPhone in M3). Add each new form screen to `__tests__/form-screens.test.tsx`. Jest can't see layout, so check every new screen on the phone too.
- **Expo:** SDK 58. APIs change between SDKs, so check the versioned docs rather than memory; `mobile/AGENTS.md` explains how.
- **Specs** follow the old project's format: numbered rules (**Server** = it holds even when the UI is skipped), Who writes what, Your pieces, Tests, Decisions with "Jonathan's decisions", Out of scope, and Coming from Next.js.
