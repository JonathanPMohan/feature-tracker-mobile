# Spec: the data model (M4)

**Owner:** Jonathan designs and writes the entities, their configuration and the migration. Claude writes the tests and reviews. M4's Claude Code skill is **reviewing your own code with Claude**: before asking for review, run `/code-review` on your uncommitted changes, as in your old M4.

M5 to M8 build on these tables: submit and browse, voting, comments, admin. A good model here makes those milestones simple; a weak one makes every one of them work around it.

The rules are your old M4's D1–D9, plus the comment submission key from your old M7 (decided then, built now so M7 needs no migration). Your old decisions carry over; this spec flags where EF Core changes how they're expressed.

## Rules your design must satisfy

Tested in `Integration/DataModelTests.cs` with raw SQL, as before. **Database** rules must hold even if the API has a bug.

| #   | Rule                                                                                                                                                                                             |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| D1  | Every request has a title, description, author, status and creation time. None is ever null.                                                                                                     |
| D2  | **Database:** status is exactly one of `open`, `planned`, `in_progress`, `shipped`, `declined`. A new request is `open`.                                                                         |
| D3  | **Database:** text has visible content and a maximum length. Title 1–120 characters, description 1–5,000, comment 1–2,000. Whitespace only (spaces, tabs, line breaks) doesn't count as content. |
| D4  | **Database:** every request, vote and comment belongs to a user and a request that exist.                                                                                                        |
| D5  | **Database:** one vote per user per request.                                                                                                                                                     |
| D6  | **Database:** deleting a request deletes its votes and comments.                                                                                                                                 |
| D7  | **Database:** deleting a user deletes their votes, and (your old decision C) their requests and comments.                                                                                        |
| D8  | Every timestamp is `timestamp with time zone`, defaults to the current time, and is never null.                                                                                                  |
| D9  | The home page query stays fast: requests filtered by status, sorted by vote count, then newest, then id, 20 per page. Reviewed, not tested.                                                      |
| D10 | **Database:** every comment has a submission key (a `uuid`, defaulting to a random one), unique per author. Your old M7 decision C.                                                              |
| D11 | **Database:** the rate-limit table can't hold an unknown action or a count below 1.                                                                                                              |

"Submitting a request counts as the author's vote" is still **not** a database rule: M5 saves both in one transaction.

## Names the tests rely on

The tests use raw SQL, so they work with whatever C# you write, as long as these exact table and column names exist (decision G: plural):

| Table              | Columns the tests use                                                                 |
| ------------------ | ------------------------------------------------------------------------------------- |
| `feature_requests` | `id`, `title`, `description`, `status`, `author_id`, `created_at`                     |
| `votes`            | `user_id`, `request_id`, `created_at`                                                 |
| `comments`         | `id`, `request_id`, `author_id`, `body`, `created_at`, `submission_key`               |
| rate-limit table   | named by you (decision H); its D11 tests are added in M4 once your migration names it |

`author_id` and `user_id` hold `asp_net_users.id`, which is **text** (Identity's ids are GUID strings), not an integer.

## Carried-over decisions, and what EF Core changes

Your old M4 decisions stand. Two need a second look; the rest only change syntax.

| Old decision                    | In EF Core                                                                                                                                                                                                                                                                                                                                                                                                                  | Look again?               |
| ------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------- |
| **A. IDs: identity integers**   | An `int Id` key becomes an identity column automatically. **But** Npgsql's default is `GENERATED BY DEFAULT AS IDENTITY`, where an insert may supply its own id; your old migration used `GENERATED ALWAYS`, where it can't. `UseIdentityAlwaysColumn()` on the property gives the old behavior.                                                                                                                            | **Yes: decision A below** |
| **B. Votes counted on read**    | Nothing to store. `request.Votes.Count()` in LINQ becomes a `COUNT` subquery.                                                                                                                                                                                                                                                                                                                                               | No                        |
| **C. Deleting a user cascades** | `.OnDelete(DeleteBehavior.Cascade)` on each foreign key. EF already cascades required foreign keys by default; write it anyway, so the rule is visible. Postgres allows several cascade paths to one table (user → votes, and user → request → votes); SQL Server, which many .NET tutorials use, doesn't, so you may read warnings that don't apply here.                                                                  | No                        |
| **D. Status as text + CHECK**   | As `Role` in M3: an enum, a conversion, a CHECK. **But** `InProgress` must be stored as `in_progress`, and M3's `ToString().ToLowerInvariant()` produces `inprogress`. And the conversion's lambdas still can't contain a `switch` (CS8514).                                                                                                                                                                                | **Yes: decision D below** |
| **E. Rate limits as counters**  | One row per subject and action: a count and a window start. M3 added a twist: sign-up is limited **per IP address**, not per user, so the key must hold either.                                                                                                                                                                                                                                                             | **Small: decision H**     |
| **F. Indexes**                  | `HasIndex(...)` in configuration. Postgres still doesn't index foreign keys automatically, but **EF Core does**: it adds an index for every foreign key by convention (the `ix_…_user_id` indexes in M3's migration). EF skips its own index when another index or key already _starts with_ that foreign key's columns, so your old notes still decide which indexes exist; check the migration for any you didn't expect. | Review the migration      |

## 🧑 Decisions

Write a sentence for each under "Jonathan's decisions". **G** comes first: the tests are written against its names.

### A (again). Identity: `BY DEFAULT` or `ALWAYS`?

| Option                                     | For                                                            | Against                                                                            |
| ------------------------------------------ | -------------------------------------------------------------- | ---------------------------------------------------------------------------------- |
| **`ALWAYS`** (`UseIdentityAlwaysColumn()`) | Same as your old project: ids only ever come from the database | Seeding fixed ids for tests or demos needs `OVERRIDING SYSTEM VALUE`               |
| **`BY DEFAULT`** (Npgsql's default)        | Nothing to write                                               | An insert that sets `id` by mistake works, and the sequence later collides with it |

I'd keep **`ALWAYS`**: it's one call per key, and it matches the rule you already chose.

### D (again). Mapping `InProgress` to `in_progress`

The conversion must turn each status into exactly the text your CHECK allows, and back. Options: a conversion with a ternary per value, a small static helper method the lambdas call (method calls are allowed in expression trees), or naming the enum value so a simple rule works. Pick one; the tests check the stored text for every status, including `in_progress`. Use plan mode to have the design critiqued.

### G. Table names: singular or plural?

EF names a table after its `DbSet` property, so `DbSet<FeatureRequest> FeatureRequests` becomes `feature_requests`.

| Option                        | Tables                                  | For                                                            | Against                                                                          |
| ----------------------------- | --------------------------------------- | -------------------------------------------------------------- | -------------------------------------------------------------------------------- |
| **Plural** (EF's convention)  | `feature_requests`, `votes`, `comments` | No configuration; matches `asp_net_users` in the same database | Different from your old project                                                  |
| **Singular** (your old names) | `feature_request`, `vote`, `comment`    | Same as before                                                 | A `ToTable(...)` per entity, and a mixed database (`asp_net_users` stays plural) |

I'd pick **plural**: one convention per database beats matching a project this one doesn't share a database with.

### H. The rate-limit key

| Option                   | Columns                                                  | For                                                                            | Against                                                                                                                                    |
| ------------------------ | -------------------------------------------------------- | ------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------ |
| **One `subject` column** | `subject` = `user:<id>` or `ip:<address>`, plus `action` | One primary key `(subject, action)`, one `INSERT … ON CONFLICT` for both kinds | The prefix is a convention the database doesn't check (a CHECK on the prefix can)                                                          |
| **Two nullable columns** | `user_id` or `ip_address`, exactly one set               | Each column means one thing                                                    | A CHECK for "exactly one", and a primary key can't include nullable columns, so you'd need a surrogate key plus two partial unique indexes |

I'd pick **one `subject` column** with a CHECK on its prefix. Actions so far: `sign_up` (by IP), `submit`, `vote`, `comment`, and `demo_sign_in` (M3 noted `/auth/demo` needs a limit). M5 sets the numbers.

## Where your code goes

| What               | Where                                                                                                                            |
| ------------------ | -------------------------------------------------------------------------------------------------------------------------------- |
| Entities           | `Data/FeatureRequest.cs`, `Data/Vote.cs`, `Data/Comment.cs`, `Data/RateLimitCounter.cs` (or your names), `Data/RequestStatus.cs` |
| Configuration      | One `IEntityTypeConfiguration<T>` per entity in `Data/Configurations/`, picked up automatically, as `AppUserConfiguration` is    |
| `DbSet` properties | In `AppDbContext`, where the M4 comment is. (Claude's file; these lines are yours.)                                              |
| Migration          | `dotnet ef migrations add AddRequestsVotesComments ...`, then read the script, as in M3                                          |

**Navigation properties are optional.** `public AppUser Author { get; set; } = null!;` on a request lets LINQ write `r.Author.DisplayName` instead of a join. Relationships to `AppUser` can be one-way (`HasOne(r => r.Author).WithMany()`), so `AppUser` doesn't grow a list of everything a user wrote. Your call; the tests don't depend on it.

**EF Core tools you haven't used yet:**

- `HasKey(v => new { v.RequestId, v.UserId })`: a composite primary key (D5)
- `HasOne(...).WithMany(...).HasForeignKey(...).OnDelete(...)`: a foreign key and what deleting does (D4, D6, D7)
- `HasMaxLength(n)`: `character varying(n)`; Postgres counts characters, not bytes (D3's upper bound)
- `HasDefaultValueSql("now()")` and `HasDefaultValueSql("gen_random_uuid()")`: database defaults that are SQL, not constants (D8, D10)
- `UseIdentityAlwaysColumn()`: decision A
- A CHECK for "has visible content" is raw SQL; your old one used a regular expression. EF Core can't express it any other way, which is fine.

**The M3 trap, again:** a database default plus a C# property holding its type's default value means EF leaves the column out of the INSERT. For `created_at` that's what you want (`DateTimeOffset`'s default → the database's `now()`). For `status`, make sure `Open` is the enum's first value (`= 0`), as you did with `UserRole.User`.

## Tests (Claude)

**Order of work:** after your decisions (G first), Claude writes `Integration/DataModelTests.cs`. It fails until your migration exists, then you work until it passes. The tests use only SQL, so they compile before your entities exist (no phases this time).

| Covers | How                                                                                                                                                |
| ------ | -------------------------------------------------------------------------------------------------------------------------------------------------- |
| D1, D8 | Null in each required column refused; `created_at` filled in and `timestamptz`                                                                     |
| D2     | Every status stored as its exact text, including `in_progress`; a new request is `open`; any other value refused                                   |
| D3     | Both sides of every limit; whitespace only (spaces, tabs, line breaks) refused; an emoji counts as 1                                               |
| D4     | A request, vote or comment pointing at a missing user or request refused                                                                           |
| D5     | A second vote by the same user on the same request refused                                                                                         |
| D6, D7 | Deleting a request removes its votes and comments; deleting a user removes their votes, requests and comments, and others' votes on those requests |
| D10    | A comment gets a random key; the same key twice for one author refused; the same key for two authors allowed                                       |
| D11    | An unknown action, a bad subject prefix, and a count of 0 refused                                                                                  |
| Model  | M2's `The_model_matches_the_migrations` catches a forgotten migration                                                                              |

## Then: review your own code with Claude Code

When the tests pass, run **`/code-review`** on your uncommitted changes before asking me. It's how you'd check your own work before opening a PR in a team, and it's M4's skill. Then we go through its findings, and I review.

## Coming from Next.js

| Your old M4                                                                           | Here                                                                                            |
| ------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------- |
| `pgTable("vote", { ... }, (t) => [primaryKey({ columns: [t.requestId, t.userId] })])` | `builder.HasKey(v => new { v.RequestId, v.UserId })`                                            |
| `.references(() => featureRequest.id, { onDelete: "cascade" })`                       | `HasOne(...).WithMany(...).HasForeignKey(...).OnDelete(DeleteBehavior.Cascade)`                 |
| `check("name", sql\`...\`)`                                                           | `ToTable(t => t.HasCheckConstraint("name", "..."))`                                             |
| A hand-written `--custom` SQL migration for what Drizzle couldn't express             | Nothing: EF expresses CHECKs, partial indexes and SQL defaults itself                           |
| Foreign keys unindexed unless you add one                                             | EF adds one per foreign key, unless an index or key you defined already starts with its columns |

## Out of scope

Any endpoint or screen (M5 onward); the rate-limit helper and its limits (M5); editing requests or comments (not in v1).

## Jonathan's decisions

**G.** Plural table names (feature_requests, votes, comments), following EF Core's convention and matching asp_net_users. Consistency within this project matters more than matching my Next.js tracker.

**A.** Identity integer keys with GENERATED ALWAYS, as in my first project, so only the database assigns IDs. Requests are public, so guessable IDs are fine.

**D.** Status as a C# enum (Open = 0 first) stored as snake_case text, with an explicit mapping in two helper methods that the conversion calls, so InProgress becomes in_progress. A CHECK guards the five values. I'll review the design in plan mode before writing it.

**H.** One subject column, user:<id> or ip:<address>, with a CHECK on the prefix, so sign-up limits by IP and action limits by user share one table. Because it isn't a foreign key, a deleted user's counters remain until they expire, which is harmless.

**B, C, E, F.** Unchanged from my first project: votes counted when read, deleted users' content cascades, counters for rate limits, and indexes for the home page query, a request's comments, and lookups by user.

**Known limit.** The visible-content CHECKs refuse text that's only spaces, tabs, or line breaks, but some invisible characters, like non-breaking and zero-width spaces, still pass. Input validation (TextRules.HasVisibleCharacter) catches those before saving, as in my first project.
