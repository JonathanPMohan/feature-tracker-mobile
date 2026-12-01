# Spec: auth, roles and the demo account (M3)

**Owner:** Claude writes Identity's setup, the auth endpoints, the commands, the app's sign-in flow and all tests, explaining Identity step by step the way Better Auth was explained in your old M3. **Jonathan writes his first C#:** the `Role` and `IsDemo` fields, the database rules that protect them, and `CanBecomeAdmin` (🧑 below). He also makes the decisions at the end. M3's Claude Code skill is **plan mode**.

After M3, people can sign up, sign in and sign out from the phone, every user has a role, the demo account exists and can never be an admin, and admins are made with a command.

The rules carry over from your old project's M3 (roles R1–R6 and `canBecomeAdmin`), renumbered here as U-rules.

## Rules

Each rule is tested. **Server** means it holds even when someone skips the app and calls the API directly. **Database** means it holds even if the API has a bug.

### Accounts and tokens

| #   | Rule                                                                                                                                                                                                                                                                                                               |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| U1  | **Server:** `POST /auth/register` takes email, password and display name, and creates an account. Emails are unique (case-insensitive), and the **database** enforces it with a unique index on the normalized email (Jonathan's step 3), so two registrations at the same moment can't both succeed. The display name is 1–50 visible characters. Passwords are at least 8 characters, with no "must contain a symbol" rules (current NIST guidance: length beats composition). |
| U2  | **Server:** `POST /auth/login` returns an access token and a refresh token. A wrong email and a wrong password get the **same** answer, so it can't be used to discover who has an account.                                                                                                                        |
| U3  | **Server:** `POST /auth/refresh` swaps a valid refresh token for new tokens. An expired or tampered token is refused.                                                                                                                                                                                              |
| U4  | **Server:** `GET /me` returns your id, email, display name, role and whether you're the demo account. Without a valid token: 401. It never returns the password hash or any other internal field.                                                                                                                  |
| U5  | **Server:** passwords are stored only as a salted hash. The plain password never reaches the database or the logs.                                                                                                                                                                                                 |
| U6  | **Server:** access tokens expire after 1 hour; refresh tokens after 14 days. An expired access token gets a 401. (Identity's defaults, tested with a fake clock, not by waiting.)                                                                                                                                  |
| U7  | **Server:** permission checks read the user's role **from the database on every request**, never from the token. A token can live for an hour; a demoted admin must lose rights on their very next request (your old M8's A9, designed in from the start).                                                         |
| U8  | Decision C (lockout after failed logins) holds, on the server.                                                                                                                                                                                                                                                     |

### Roles and the demo account (your old R1–R6)

| #   | Rule                                                                                                                                                                         |
| --- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| U9  | Every user has a `role` that's exactly `user` or `admin`. Never null. (R1)                                                                                                   |
| U10 | **Database:** a new account is `user`, **however it's created**: register, a command, or a raw SQL insert. (R2)                                                              |
| U11 | **Server:** no request can set `role` or `is_demo`: not register, and not anything later. Sending `"role": "admin"` to register creates a normal user. (R3, mass assignment) |
| U12 | **Database:** any other role value is rejected, even from SQL that bypasses the API. (R4)                                                                                    |
| U13 | **Database:** the demo account can never have `role = 'admin'`: not by insert, update, or the `make-admin` command. (R5)                                                     |
| U13a | **Database:** there is at most one demo account. `/auth/demo` signs into "the" demo account; with two, it couldn't know which. *(Added during phase 3, when a test leaked a second demo row; accepted by Jonathan: a partial unique index.)* |
| U14 | Any non-demo account can become an admin. Don't over-constrain. (R6)                                                                                                         |

### Commands

| #   | Rule                                                                                                                                                                                                                                                                                                         |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| U15 | `dotnet run --project api/FeatureTracker.Api -- make-admin <email>` promotes an account. It asks `CanBecomeAdmin` first, and refuses the demo account with a clear message. If your check had a bug, the database (U13) still refuses. Promoting an admin again changes nothing and says "already an admin". |
| U16 | `dotnet run --project api/FeatureTracker.Api -- seed-demo` creates the demo account, or does nothing if it exists. Running it twice is safe.                                                                                                                                                                 |

### The app

| #   | Rule                                                                                                                                                                                  |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| U17 | Sign-in and sign-up screens, with errors shown next to the right field and what you typed kept. Browsing stays open to everyone: signing in is never required just to look (PLAN.md). |
| U18 | Tokens are kept in **SecureStore** (the iPhone's Keychain), never in plain storage. Signed-in survives closing the app.                                                               |
| U19 | When the access token has expired, the app refreshes it once and retries the request. If the refresh fails too, you're signed out, with a message.                                    |
| U20 | The home screen shows who you are ("Signed in as Jonathan · admin", or "· demo") and a Sign out button. Signing out deletes the tokens from the phone.                                |
| U21 | The sign-in screen has a "Use the demo account" button (decision D).                                                                                                                  |

## How Identity works (the Better Auth comparison)

| Better Auth (old M3)                                              | ASP.NET Core Identity (here)                                                                                                          |
| ----------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------- |
| `betterAuth({ ... })` config                                      | `AddIdentityCore<AppUser>()` + options in `Program.cs`                                                                                |
| `npm run auth:generate` writes the user table                     | `AppDbContext : IdentityUserContext<AppUser>`: Identity's user tables become part of your model (not `IdentityDbContext`, which would add Identity's own roles tables: our role is a column), and `dotnet ef migrations add` creates them |
| The `user` table                                                  | `asp_net_users`, plus the claims, logins and tokens tables Identity uses internally. Identity names its tables and indexes itself, which the M2 naming convention leaves alone, so `AppDbContext` converts them to snake_case (found by Jonathan in the generated SQL)                          |
| `user.additionalFields` with `input: false`                       | Properties on `AppUser` that **no request DTO contains** (U11)                                                                        |
| A hand-written `--custom` SQL migration for the CHECK constraints | `HasCheckConstraint(...)` in the entity configuration: EF Core can express these, so no hand-written SQL                              |
| Session cookie                                                    | Bearer tokens in the `Authorization` header (phones don't use cookies the way browsers do)                                            |
| `getCurrentUser()`                                                | The token gives a `ClaimsPrincipal` (who), then `CurrentUser` loads them from the database (what they're allowed, U7)                 |
| `npm run make-admin`                                              | `dotnet run -- make-admin`                                                                                                            |

Identity's bearer tokens aren't JWTs: they're encrypted with ASP.NET Core's **Data Protection** keys, so the phone can't read them, only send them back. On your Mac the keys live in your user profile, so tokens survive restarting the API.

## Who writes what

| File                                                             | What                                                        | Who                 |
| ---------------------------------------------------------------- | ----------------------------------------------------------- | ------------------- |
| `Data/AppUser.cs`                                                | The user class, with `DisplayName`                          | Claude              |
| `Data/AppUser.cs`                                                | **`Role` and `IsDemo`**                                     | 🧑 Jonathan         |
| `Data/Configurations/AppUserConfiguration.cs`                    | **Defaults and CHECK constraints** (U9, U10, U12, U13)      | 🧑 Jonathan         |
| A migration                                                      | **`AddUserRules`**, created with `dotnet ef migrations add` | 🧑 Jonathan runs it |
| `Permissions.cs`                                                 | **`CanBecomeAdmin(user)`**                                  | 🧑 Jonathan         |
| `AppDbContext.cs`, `Program.cs`                                  | Identity, bearer tokens, password and lockout options       | Claude              |
| `Auth/AuthEndpoints.cs`                                          | Register, login, refresh, demo sign-in (decision A, D)      | Claude              |
| `Auth/CurrentUser.cs`, `Me/MeEndpoint.cs`                        | Loading the user per request (U7), `GET /me`                | Claude              |
| `Commands/MakeAdminCommand.cs`, `Commands/SeedDemoCommand.cs`    | U15, U16                                                    | Claude              |
| `mobile/src/auth/*`, `mobile/src/app/sign-in.tsx`, `sign-up.tsx` | Token storage, refresh, the screens                         | Claude              |
| Tests                                                            | All of them                                                 | Claude              |

### 🧑 Your pieces

**Order of work (changed during M3):** the plan was "Claude writes everything first", but C# won't compile code that reads `user.Role` before `Role` exists, and a migration made before your configuration would store the enum as a number. So it ran in phases: (1) Claude: Identity's setup; (2) you: `AddIdentity`, then the bare properties; (3) Claude: everything else, proven on a throwaway copy with stand-ins for your parts (deleted afterwards); (4) you: configuration, `AddUserRules`, `CanBecomeAdmin`. Your parts throw `NotImplementedException` or are marked `// TODO (Jonathan)`, so their tests fail until you fill them in.

1. **Identity's tables first:** once my code is in, run `dotnet ef migrations add AddIdentity --project api/FeatureTracker.Api --output-dir Data/Migrations`. Read it with me: it's Identity's whole schema, generated from `IdentityDbContext`.
2. **`Role` and `IsDemo` on `AppUser`.** Your type for `Role` is decision B.
3. **`AppUserConfiguration`:** the defaults and the CHECK constraints for U9, U10, U12 and U13. The class and its comments are there; you write the body of `Configure`. EF Core's tools for this, all on `builder` (the table) and `builder.Property(...)` (a column):
   - `.HasDefaultValue(...)`: the database default (U10's "however it's created")
   - `.IsRequired()`: `NOT NULL`
   - `builder.ToTable(t => t.HasCheckConstraint("name", "SQL condition"))`: a CHECK. The condition is raw SQL, and the column names are snake_case.
   - `builder.HasIndex(u => u.NormalizedEmail).IsUnique()`: U1's database half. Identity already defines an index on that column (non-unique); this makes the same index unique.
   - `.HasConversion(...)`: decision B's enum-to-text conversion, so the column holds `'user'`/`'admin'`, not a number.
   - `builder.HasIndex(...).IsUnique().HasFilter("SQL condition")`: a *partial* unique index, unique only for rows matching the condition. That's U13a's tool.
4. **Your migration:** `dotnet ef migrations add AddUserRules ...`, then read the SQL it will run with `dotnet ef migrations script AddIdentity AddUserRules --project api/FeatureTracker.Api`. Check your CHECKs are there before applying.
5. **`CanBecomeAdmin`** in `Permissions.cs`, a plain function of its input, like your old one:

   ```csharp
   public static bool CanBecomeAdmin(AppUser user)
   ```

   | Account                     | Result                                            |
   | --------------------------- | ------------------------------------------------- |
   | Normal user                 | `true`                                            |
   | Demo account                | `false`                                           |
   | Already an admin (not demo) | `true` (the command then says "already an admin") |

**Use plan mode for step 3 (M3's skill).** Before writing your configuration, press **Shift+Tab** until Claude Code shows _plan mode_, describe your design, and ask me to critique it. In plan mode I can read and think but can't edit files, so I can review your approach without any risk of writing your part for you. Then leave plan mode and write it yourself.

## Tests (Claude)

| File                                  | Type        | Covers                                                                                                                                                                                                    |
| ------------------------------------- | ----------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Unit/PermissionsTests.cs`            | unit        | `CanBecomeAdmin`: the three rows above                                                                                                                                                                    |
| `Unit/RegisterRequestTests.cs`        | unit        | U1's validation: display name length and visible characters, email shape, password length                                                                                                                 |
| `Integration/AuthTests.cs`            | integration | U1–U4: register, duplicate email (any case), login, the same refusal for a wrong email and a wrong password, refresh, `/me` with and without a token, no internal fields in `/me`                         |
| `Integration/TokenLifetimeTests.cs`   | integration | U6 with a fake clock: `/me` works at 59 minutes, 401 at 61; refresh works at 13 days, refused at 15                                                                                                       |
| `Integration/PasswordStorageTests.cs` | integration | U5: the stored hash isn't the password, is in Identity's hashed format, and differs for two users with the same password (salt)                                                                           |
| `Integration/RoleConstraintTests.cs`  | integration | U1's database half: a duplicate email by raw SQL is refused, and two registrations with one email sent at the same moment create exactly one account. U9–U14 with raw SQL: the default on a raw insert, an invalid role refused, the demo refused as admin by insert and by update, a normal user promoted fine; U11 by sending `role` and `isDemo` to register |
| `Integration/CurrentUserTests.cs`     | integration | U7: demote an admin in the database, and the very next request with the same token sees `user`                                                                                                            |
| `Integration/LockoutTests.cs`         | integration | U8 per decision C                                                                                                                                                                                         |
| `Integration/CommandTests.cs`         | integration | U15, U16: promote, already admin, demo refused, unknown email; seeding twice                                                                                                                              |
| `mobile/__tests__/auth-*.test.tsx`    | unit        | U18–U21: tokens saved to and deleted from SecureStore (mocked), the refresh-once-then-retry flow, sign-out, field errors, the demo button                                                                 |

The fake clock is `FakeTimeProvider` (the `Microsoft.Extensions.TimeProvider.Testing` package): the tests replace the app's clock and move it forward, the way Vitest's fake timers do.

## Install (you run these)

```
dotnet add api/FeatureTracker.Api package Microsoft.AspNetCore.Identity.EntityFrameworkCore --version 10.0.15
dotnet add api/FeatureTracker.Api.Tests package Microsoft.Extensions.TimeProvider.Testing --version 10.11.1
cd mobile && npx expo install expo-secure-store
```

## Coming from Next.js

Most of the comparison is in "How Identity works" above. Two more:

| Then                                                  | Now                                                                                                                |
| ----------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------ |
| A server action read the session cookie automatically | Every API call from the app adds `Authorization: Bearer <token>` itself, in one shared `apiFetch` function         |
| The browser kept the cookie                           | The app keeps the tokens in SecureStore, and has to handle expiry and refresh itself (U19). Cookies hid that work. |

## 🧑 Decisions

Write a sentence for each under "Jonathan's decisions".

### A. Identity's ready-made endpoints, or our own?

The plan said Identity's ready-made endpoints (`MapIdentityApi`). Looking closer, they don't fit as well as I said:

| Option                                                                                                                | For                                                                                                  | Against                                                                                                                                                                                                                                                                                                                 |
| --------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **`MapIdentityApi`**                                                                                                  | Zero endpoint code                                                                                   | It maps **all** of Identity's endpoints at once, including ones v1 must not have: password reset and email confirmation (no email in v1), two-factor setup, and `/manage/info`, which **changes a user's email**. Register can't take a display name. And rate limits (M5) can't go inside them in our five-step order. |
| **Our own three endpoints** (register, login, refresh), using the same Identity services `MapIdentityApi` uses inside | Only what v1 needs; register takes a display name; the five-step order holds; every line is readable | About 100 lines of code, mine to write and test                                                                                                                                                                                                                                                                         |

I'd pick **our own**: the same proven password hashing and tokens, without endpoints we'd have to remember are there. It's also what a reviewer would ask about: "why is there a change-email endpoint?"

### B. How `Role` is typed in C#

The old project used `text` + a CHECK. The database side stays that way either way; the question is the C# type.

| Option                      | C#                                                                        | For                                                        | Against                                                              |
| --------------------------- | ------------------------------------------------------------------------- | ---------------------------------------------------------- | -------------------------------------------------------------------- |
| **An enum, stored as text** | `enum UserRole { User, Admin }` + a value converter to `'user'`/`'admin'` | The compiler refuses `"amdin"`; `switch` checks every case | A converter to write (two lambdas), and one more concept             |
| **A string**                | `string Role`                                                             | Simplest, closest to the old code                          | A typo is a runtime bug (and a CHECK violation), not a compile error |
| **A Postgres enum**         | an enum, mapped by Npgsql to `create type`                                | The database type itself restricts values                  | The same removal pain you weighed in your old M3, and more setup     |

I'd pick **an enum stored as text**: the CHECK still guards the database, and the compiler guards the code.

### C. Lock accounts after failed logins?

Identity can lock an account for a few minutes after repeated wrong passwords. It slows password guessing, but anyone who knows an email can lock that person out.

| Option                                                           | For                             | Against                                                    |
| ---------------------------------------------------------------- | ------------------------------- | ---------------------------------------------------------- |
| **Lockout on, except the demo account** (5 failures → 5 minutes) | Slows guessing on real accounts | Someone could lock a real user out for 5 minutes           |
| **Lockout off; rely on M5's rate limits**                        | Nobody can lock anyone out      | Until M5, nothing slows guessing (local only, so low risk) |

The demo must never lock, or one visitor could break it for everyone. I'd pick **lockout on, except the demo**.

### D. How "Use the demo account" signs in

| Option                      | How                                                                            | For                                                                                                                | Against                                                                                   |
| --------------------------- | ------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------- |
| **A demo sign-in endpoint** | `POST /auth/demo`: no password; the API signs you in as the demo               | No demo password anywhere (not in the app, not in the repo); the demo can't be signed into through `/login` at all | One more endpoint (it'll need M5's rate limit)                                            |
| **A published password**    | The sign-in screen shows the demo's email and password, as in your old project | Exactly like the old app                                                                                           | The password lives in the app's config and the seed command's config, and they must match |

I'd pick **the demo endpoint**: a public password that must be kept in sync in two places is a chore, and with the endpoint, the demo has no password to leak or lock.

## Out of scope

Sign-up rate limiting by IP (M5, with the rate-limit helper, as PLAN.md says); server-side token revocation (sign-out deletes the phone's tokens; an access token stays valid until it expires, at most an hour); email verification, password reset, sign-in with GitHub (v2 ideas); an admin UI for roles (the command stays); the demo's restrictions on voting and commenting (M6, M7).

## Jonathan's decisions

**A.** Our own register, login, and refresh endpoints on Identity's services, instead of MapIdentityApi. It avoids exposing endpoints v1 doesn't need, like password reset and email changes, and lets us add a display name and rate limits. Please update PLAN.md to match.

**B.** Role as a C# enum stored as text. The compiler catches typos, and the database CHECK still guards the data.

**C.** Lockout on after repeated failed logins, but never for the demo account. The lockout should be short (a few minutes), so no one can lock a real user out for long.

**D.** A passwordless demo sign-in endpoint that can only ever sign into the demo account, instead of a published password kept in sync in two places.
