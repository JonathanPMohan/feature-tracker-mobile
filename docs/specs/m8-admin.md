# Spec: admin (M8)

**Owner:** Claude writes the admin endpoints' other steps, the stores, the #14 lock, the app's admin controls and most tests. **Jonathan writes the three admin permission checks, each admin endpoint's authorization steps, the vote's check under the lock (#14), and the admin refusal tests** (🧑 below), makes decisions E and F, then runs `/security-review` on the finished branch.

PLAN.md: "Only admins change status. Admins can delete any request or comment." Admins are made with `make-admin` (M3); there's still no UI for roles. Until now, spam could only be removed in the database.

The rules are your old M8's A1–A10. **Your old decisions carry over:** any status to any status (A), fix #14 now (B), one check per action (C), you write the refusal tests and Claude the rest (D), and no rate limit on admin actions. Two questions are new here, because the API's five-step order and HTTP's `DELETE` shape the answers (E, F). And M8 closes the two races the PR #8 and PR #10 reviews deferred until something could delete.

## Rules

**Server** means it holds even when someone skips the app and calls the API directly.

| #   | Rule                                                                                                                                                                                                                                                   |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| A1  | On a request's page, an admin sees a status control, a "Delete request" button, and a "Delete" button on each comment. Nobody else sees them.                                                                                                          |
| A2  | **Server:** only an admin can change a status or delete anything. A visitor gets **401**; a user or the demo account gets **403**; nothing changes.                                                                                                    |
| A3  | **Server:** a status is one of the five. Anything else gets **400** with a field error on `status`, before the database's CHECK (M4) could turn it into a 500. Setting the status a request already has is fine (200, nothing changes).                |
| A4  | **Server:** deleting a request deletes its votes and comments (M4, D6: the cascade). In the app, the admin lands on the board afterwards.                                                                                                              |
| A5  | **Server:** deleting a comment deletes that comment only.                                                                                                                                                                                              |
| A6  | Deleting asks for confirmation first. Deleting can't be undone.                                                                                                                                                                                        |
| A7  | **Server:** a request or comment that doesn't exist, or can't (`abc`, `0`, too big for `int`), gets **404**, never a crash. Deleting something already deleted (two admins, or a double-tap) gets what decision E says, and the app treats it as done. |
| A8  | **Server, issue #14:** a vote and a status change at the same moment can't leave a vote on a decided request. Either the vote lands while the request is still active, or it's refused (**403**, the same message as M6's) because it no longer is.    |
| A9  | **Server:** a demoted admin loses admin rights on their very next request. (True already: `CurrentUser` reads the role from the database on every request, M3's U7. Tested anyway.)                                                                    |
| A10 | **Server:** the steps run in order: who is this → are they allowed → is the input valid → do it. No rate limit (see below). A visitor is told to sign in before anything else, and a non-admin is refused before the API says whether the id exists.   |
| A11 | **Server, deferred from PR #8 (finding 6):** an unvote racing a request's deletion gets **404**, never `200 {voteCount: 0}`.                                                                                                                           |
| A12 | **Server, deferred from PR #10 (finding 2):** a comment racing its request's deletion gets **404**, never a 500, and the test proves it instead of only reasoning about it.                                                                            |

### Not rate-limited

Carried over from your old M8: limits are for users (submit, vote, comment). Admins are a handful of trusted people made by a script, and a limit could stop an admin cleaning up a spam wave. If an admin account were taken over, the protection that matters is keeping admin accounts few and their passwords strong, not a rate limit.

### The endpoints

| Request                       | Body                      | Success                                                                                              | Refusals           |
| ----------------------------- | ------------------------- | ---------------------------------------------------------------------------------------------------- | ------------------ |
| `PATCH /requests/{id}/status` | `{ "status": "shipped" }` | **200** with the request as the admin sees it (M5's `RequestDetail`), so the app can show it at once | 400, 401, 403, 404 |
| `DELETE /requests/{id}`       | –                         | **204**                                                                                              | 401, 403, 404      |
| `DELETE /comments/{id}`       | –                         | **204**                                                                                              | 401, 403, 404      |

`PATCH`, not `PUT`: it changes one field of the request, not the whole thing. `status` arrives as a **string** and is parsed in step 3, as M7 did with the submission key: if it were the enum type, `"sideways"` would fail ASP.NET Core's binding before step 1, and a visitor would get 400 instead of 401 (A10).

## Issue #14: the vote and status race

Today the vote endpoint reads the status in step 2 (`FindStatusAsync`, then `CanVote`) and writes the vote in step 5, in separate statements. Once admins can change status, this can happen:

1. A vote reads the status: `open`. `CanVote` says yes.
2. An admin sets the request to `shipped`.
3. The vote is written anyway, onto a decided request. M6's decision A says those votes are frozen.

**The fix: in step 5, check and write in one transaction, with the request's row locked.**

```sql
BEGIN;
SELECT status FROM feature_requests WHERE id = @id FOR SHARE;  -- lock the row (no row: 404)
-- 🧑 your check, on the status as it is NOW
INSERT … ON CONFLICT DO NOTHING / DELETE …;                    -- the vote
SELECT count(*) …;                                              -- the new count
COMMIT;                                                         -- unlocks
```

`FOR SHARE` lets many votes hold the lock together, so votes don't wait for each other. But changing a status is an `UPDATE`, and deleting a request a `DELETE`; both need a lock that conflicts with `FOR SHARE`. So the status can't change, and the request can't vanish, while any vote holds the lock; and a vote that locks the row after the change sees the new status (or no row: 404, which also fixes A11).

The test doesn't rely on timing luck: a second database connection starts a status change and **holds it uncommitted**. A vote arrives and must **wait** (the test watches Postgres's `pg_stat_activity` until the vote is seen waiting on a lock, rather than sleeping and hoping). Then the change commits: the vote is refused, and no vote is written. A control test rolls the change back instead, and the vote lands.

### 🧑 F. Where does the lock go in the five steps?

The lock has to cover "check the status" and "write the vote". But step 4, the rate limit, sits between them.

| Option                                       | How                                                                                                                                                                                               | For                                                                                                      | Against                                                                                                                                                                                                                                         |
| -------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **1. Check early, and again under the lock** | Steps 1–4 unchanged (your step 2 still refuses a decided request with 403, before any quota is used). Step 5 opens the transaction, locks the row, and asks your check again on the locked status | The common refusals stay cheap and use no quota. The lock is held only for the write: a few milliseconds | Two checks. A vote that loses the race is refused in step 5, after step 4 used quota: the CLAUDE.md exception M7 wrote down (a refusal only the save can detect without a race)                                                                 |
| **2. One transaction from step 2 to step 5** | Step 2 opens the transaction and locks the row; steps 3–5 run inside it, including the rate limiter's statement                                                                                   | One check. Nothing is refused after the quota is used                                                    | The lock is held during the rate limiter too, so a status change waits longer. And the quota is then part of the vote's transaction: a vote that fails later rolls its quota back, which changes M5's rule that a counted attempt stays counted |

I'd pick **option 1**: it keeps M5's rate limiter and M6's step 2 exactly as they are, and adds the lock only where the race is. It's also what M7 already does: the database decides at the moment of writing, and CLAUDE.md now names that exception.

## The deferred races

Both were waiting for something that can delete. With the lock, both close the same way:

- **A11 (votes):** `SetVoteAsync`'s `FOR SHARE` finds no row once the request is deleted, so an unvote gets 404, like a vote. A deletion that comes first waits for the votes holding the lock. The foreign-key catch is gone from both stores: with the request locked, the insert can't hit a missing request.
- **A12 (comments):** `CommentStore.AddAsync` takes the same `FOR SHARE` lock before its insert and read-back, so the request can't be deleted between them. The test holds a `DELETE` uncommitted on a second connection, sends a comment that waits, commits, and expects 404.

### Deleted comments and their submission keys (deferred, /code-review on PR #11)

Deleting a comment also frees its submission key, which M7 never had to think about:

- **A retry brings it back.** The author's response is lost, so the app keeps the key (C13). An admin deletes the comment. The retry finds no row with that key, inserts it again, and gets 201. That's no worse than posting a new comment, so it doesn't get around moderation.
- **A repeat finds nothing to read back.** The retry's `ON CONFLICT` sees the earlier comment, an admin deletes it before the read-back, and the answer is 404. The app shows "This request no longer exists." for a request that still exists.

Both are the same question: should a key whose comment was deleted be refused, with a tombstone or a soft delete? The answer belongs in a later spec, not M8.

## Who writes what

| File                                                           | What                                                                                                                         | Who                                  |
| -------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------- | ------------------------------------ |
| `Permissions.cs`                                               | `CanChangeStatus(AppUser? user)`, `CanDeleteRequest(AppUser? user)`, `CanDeleteComment(AppUser? user)` (decision C)          | 🧑 Jonathan                          |
| `Admin/AdminEndpoints.cs`                                      | `PATCH /requests/{id}/status`, `DELETE /requests/{id}`, `DELETE /comments/{id}`, each with a marked method for steps 1 and 2 | Claude, 🧑 the slots                 |
| `Admin/AdminStore.cs`                                          | Setting a status, deleting a request, deleting a comment                                                                     | Claude                               |
| `Votes/VoteStore.cs`                                           | The transaction and the `FOR SHARE` lock in step 5 (#14, A11)                                                                | Claude                               |
| `Votes/VoteEndpoints.cs`                                       | `MayStillVote`: your check on the locked status (option 1 of F)                                                         | 🧑 Jonathan                          |
| `Comments/CommentStore.cs`                                     | The same lock around the comment insert (A12)                                                                                | Claude                               |
| `mobile/src/components/AdminControls.tsx`, `CommentThread.tsx` | The status control, "Delete request" with confirmation, "Delete" on each comment                                             | Claude                               |
| `Integration/AdminRefusalTests.cs`                             | The refusal tests: visitor, user and demo × each admin endpoint (decision D)                                                 | 🧑 Jonathan (Claude stubs the names) |
| The other tests                                                | Everything else, including the #14 lock tests                                                                                | Claude                               |
| OpenAPI, `schema.d.ts`                                         | Regenerated                                                                                                                  | Claude                               |

As before: Claude writes everything first, with your parts throwing `NotImplementedException`, and checks it on a throwaway copy with stand-ins for yours.

### 🧑 Your pieces

**1. The three checks** (decision C), each a plain function of the user:

| Who     | `CanChangeStatus` | `CanDeleteRequest` | `CanDeleteComment` |
| ------- | ----------------- | ------------------ | ------------------ |
| Visitor | `false`           | `false`            | `false`            |
| User    | `false`           | `false`            | `false`            |
| Demo    | `false`           | `false`            | `false`            |
| Admin   | `true`            | `true`             | `true`             |

They look the same today; that's decision C's point. If authors may one day delete their own comments, only `CanDeleteComment` changes (and gains the comment as a parameter). Pick each return type the way you did for `CanComment`: `[NotNullWhen(true)]` is honest here too, since true always means a signed-in admin.

**2. Steps 1 and 2 for each admin endpoint** (`IdentifyAndAuthorizeAsync` in each), in this order:

1. **Who is this:** a visitor gets **401**.
2. **Are they allowed:** the endpoint's own check; no is **403**, with a message (a non-admin calling the API directly should learn why). This comes **before** the existence lookup: a non-admin learns nothing about which ids exist (A10).
3. **Does it exist:** the provided store method (`RequestExistsAsync`, `CommentExistsAsync`); no is **404**.

Three near-identical methods. If you'd rather write one private helper that each calls with its own check (a `Func<AppUser?, bool>`), that's your call.

**3. `MayStillVote`** (#14, decision F option 1): given the user and the request's status as read **under the lock**, return `null` to let the vote go ahead, or the same 403 as your step 2c. The store calls it inside the transaction. A plain method, not `async`: it only decides, from what it's given.

**4. `AdminRefusalTests.cs`** (decision D): visitor (401), user (403) and demo (403) for each of the three endpoints, each also proving **nothing changed** in the database. Claude writes the file with the test names and one finished example, the rest throwing `NotImplementedException`. You've read seven endpoint test files; the building blocks (`SignedInUserAsync`, `DemoTokenAsync`, the `Sql` helpers) are the same.

## Tests (Claude, except 🧑)

| File                                | Type        | Covers                                                                                                                                                                                                                                                                   |
| ----------------------------------- | ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `Unit/PermissionsTests.cs`          | unit        | The three checks: visitor, user, demo, admin                                                                                                                                                                                                                             |
| `Integration/AdminStoreTests.cs`    | integration | Setting a status; deleting a request and its cascade (A4); deleting one comment only (A5)                                                                                                                                                                                |
| `Integration/AdminEndpointTests.cs` | integration | An admin changes a status (200, the request back) and votes freeze or reopen with it; A3's odd statuses; A7's odd ids and double deletes (decision E); A9 (an admin demoted with SQL is refused on the next request)                                                     |
| `Integration/AdminRefusalTests.cs`  | integration | 🧑 A2                                                                                                                                                                                                                                                                    |
| `Integration/RequestLockTests.cs`   | integration | A8 (#14): a vote waits for an uncommitted status change, then is refused with no vote written; the control (rolled back: the vote lands); A11: an unvote waiting on a deletion gets 404; A12: a comment waiting on a deletion gets 404                                   |
| `Integration/OpenApiTests.cs`       | integration | The three endpoints list every response, and each refusal's body matches the document                                                                                                                                                                                    |
| `mobile/__tests__/admin.test.tsx`   | unit        | A1: an admin sees the controls, others don't; a status change shows at once and the board is marked stale; "Delete request" asks first, then lands on the board; "Cancel" deletes nothing; a comment's delete removes only it; an already-deleted 404 is treated as done |

## The walkthrough: watch the lock

> **Skipped in M8 (Jonathan's call).** The automated tests in `Integration/RequestLockTests.cs` cover #14, A11 and A12: each one holds a change uncommitted on a second connection, confirms in `pg_stat_activity` that the API's request is waiting on the lock, and then checks the outcome. So M8 has no "Walkthrough: what I saw" section. The steps stay below for reference.

Once M8 works and its tests pass, you run this with me. It's the part of #14 the tests can show but can't make you feel:

1. In one terminal, open the database: `docker compose exec db psql -U postgres -d feature_tracker`.
2. Start a status change and **don't commit it**: `BEGIN; UPDATE feature_requests SET status = 'shipped' WHERE id = <id>;`
3. In another terminal, vote on that request with curl, as your own account. Predict: what does curl do?
4. Back in psql, look at Postgres's view of it: `SELECT pid, wait_event_type, state, left(query, 60) FROM pg_stat_activity WHERE datname = 'feature_tracker';`
5. `COMMIT;` Predict curl's answer, then check the `votes` table.
6. Repeat with `ROLLBACK;` instead. Predict again.
7. **Write up what you saw**: what the lock bought, what it costs (who waits for whom), and how your old M8 did the same thing with Drizzle's transaction.

## Checked on the iPhone

As an admin (`make-admin` yourself): change a request's status and see the badge change; set it to shipped and see the vote button freeze, then back to planned and see it reopen; delete a comment (confirm, then it's gone); delete a request (confirm, land on the board, it's gone); tap Cancel on each confirmation and see nothing change. As a normal user and as the demo: no admin controls anywhere.

## Then: `/security-review`

When everything passes, run **`/security-review`** in Claude Code. It looks for security problems in the branch's changes: missing authorization, injection, data exposure. Admin endpoints are where a missed check matters most. We go through its findings together, like `/code-review`.

## Coming from Next.js

| Your old M8                                                                    | Here                                                                                              |
| ------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------- |
| `setStatusAction`, `deleteRequestAction`, `deleteCommentAction` Server Actions | `PATCH /requests/{id}/status`, `DELETE /requests/{id}`, `DELETE /comments/{id}`                   |
| `withRequestLocked` with Drizzle's `db.transaction(...)` and `.for("share")`   | `db.Database.BeginTransactionAsync()` and `SELECT … FOR SHARE` through EF Core, in the vote store |
| `confirm()` in the browser                                                     | React Native's `Alert.alert` with Cancel and Delete buttons                                       |
| `redirect("/")` after deleting                                                 | `router.dismissTo("/")`                                                                           |
| `revalidatePath`                                                               | Invalidating `["requests"]`, and removing the deleted request's and comments' cache entries       |

## Decisions

### Carried over (say so below if you'd change one)

- **A. Any status to any status.** Admins can fix mistakes, and `CanVote`'s allow-list reopens or freezes voting by itself.
- **B. Fix #14 now.** M6 promised frozen votes.
- **C. One check per action.**
- **D. Split the admin tests:** you write the refusal tests; Claude writes the rest, including the #14 lock tests.
- **No rate limit on admin actions.**

### 🧑 E. What does a second `DELETE` get?

Two admins delete the same comment, or one double-taps. The first gets 204. The second:

| Option     | The second gets           | For                                                                                                                                                                                                 | Against                                                                                          |
| ---------- | ------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------ |
| **1. 404** | "There's no such comment" | Honest: the server can't tell "already deleted" from "never existed" (nothing remembers deleted rows), and a typo'd id gets the same answer. The app treats a 404 on delete as "already gone": done | The app needs that one special case                                                              |
| **2. 204** | "It's gone"               | `DELETE` as "make it gone", like M6's unvote (200 with no vote to remove)                                                                                                                           | A typo'd or made-up id also gets 204: the admin is told something was deleted that never existed |

I'd pick **option 1**. M6's unvote could answer 200 because "your vote on this request" always has a clear meaning; "comment 4812" with no row behind it doesn't.

### 🧑 F. Where does the lock go? (above, under #14)

## Out of scope

A UI for making admins (the script stays), an audit log of who changed what, editing requests or comments, restoring deleted content, and rate limits for admin actions.

## Jonathan's decisions

**A.** Confirmed: any status to any status, so admins can fix mistakes. canVote's allow-list reopens or freezes voting automatically.

**B.** Confirmed: the vote/status race (#14) is closed with a FOR SHARE row lock, and A11 and A12 use the same lock.

**C.** Confirmed: one check per action (CanChangeStatus, CanDeleteRequest, CanDeleteComment), so the rules can diverge later.

**D.** Confirmed: I write the refusal tests in AdminRefusalTests.cs.

**No rate limit on admin actions.** Confirmed: admins are trusted and few, and a limit would slow down cleaning up spam.

**E.** A second DELETE gets 404. The server can't tell "already deleted" from "never existed", and 204 every time would tell a made-up id it was deleted. The app treats a 404 on delete as done.

**F.** Option 1: keep step 2's early check, and check again under the lock in step 5. Common refusals stay cheap and use no quota, and the lock is held only for the write. The check under the lock is what closes the race.

**The three checks return bool with [NotNullWhen(true)].** False means either a visitor or a signed-in non-admin, so it can't promise "no user". True always means a signed-in admin, so the attribute is honest.
