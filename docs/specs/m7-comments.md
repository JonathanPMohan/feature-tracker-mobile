# Spec: comments (M7)

**Owner:** Claude writes the comment endpoints' other steps, the queries, the validation, the app's thread and comment box, and all tests. **Jonathan writes `CanComment` and the comment endpoint's authorization and rate-limit steps** (🧑 below), makes decision D, and runs the walkthrough at the end.

The rules are your old M7's C1–C10. **Your old decisions carry over:** comments on every status (A), the demo account can't comment (B), and a submission key against double-submits (C). M4 already built C: `comments.submission_key` is a `uuid` with a unique index on `(author_id, submission_key)`, so **M7 needs no migration**. One question is new here, because the API is now a public HTTP endpoint and not a form: what to answer when the same key arrives twice (decision D).

## Rules

**Server** means it holds even when someone skips the app and calls the API directly.

| #   | Rule                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| C1  | **Server:** anyone can read a request's comments (`GET /requests/{id}/comments`), oldest first, like a conversation. Each shows the author's display name and the date, never the email.                                                                                                                                                                                                                                                                                 |
| C2  | Comments are shown as text, never as HTML, with the author's line breaks kept.                                                                                                                                                                                                                                                                                                                                                                                           |
| C3  | A signed-in user can add a comment from the request's page. A visitor sees "Sign in to comment" instead of the box; the demo account sees why it can't (decision B).                                                                                                                                                                                                                                                                                                     |
| C4  | **Server:** a visitor's comment is refused with **401**, before anything else. Nothing is saved and no quota is used.                                                                                                                                                                                                                                                                                                                                                    |
| C5  | **Server:** the body is validated like a request's description (M5): trimmed, `\r\n` counted once, 1 to 2,000 characters counted the way Postgres counts, at least one visible character. A bad body gets **400** with a field error on `body`, and uses no quota.                                                                                                                                                                                                       |
| C6  | Errors show under the box and keep what was typed. After a successful comment, it appears at once and the box is empty again.                                                                                                                                                                                                                                                                                                                                            |
| C7  | **Server:** 20 comments per user per 10 minutes (`RateLimitAction.Comment`, set in M5). Over the limit: **429** "Try again in N minutes", nothing saved.                                                                                                                                                                                                                                                                                                                 |
| C8  | **Server:** a request id that doesn't exist, or can't (`abc`, `0`, too big for `int`), gets **404** on both `GET` and `POST`, never a crash.                                                                                                                                                                                                                                                                                                                             |
| C9  | **Server:** the five steps, in order: who is this → are they allowed → is the input valid → under the limit → save. The visitor check comes first.                                                                                                                                                                                                                                                                                                                       |
| C10 | **Server:** decisions A and B hold. The demo's comment gets **403** with a message, and nothing is saved.                                                                                                                                                                                                                                                                                                                                                                |
| C11 | **Server:** every comment carries a submission key from the app. A missing or all-zero key (`00000000-…`) gets **400** with a field error on `submissionKey` (M4's `/code-review`: EF treats the all-zero `Guid` as "not set", leaves it out of the `INSERT`, and the database's random default would make every retry a new comment).                                                                                                                                   |
| C12 | **Server, safe against double-taps and retries:** the same key twice from one author saves **one** comment, even when both arrive at the same moment. A repeat on the **same request** with the **same text** (compared after C5's cleaning) gets **200** with the saved comment. With **different text**, or on another request, it gets **409** with a message, and nothing changes (decision D). The same key from two different authors is two comments (M4, D10).   |
| C13 | The app makes **one key per comment you write**: it keeps the key across retries until the comment is saved, and makes a new one after. A deliberate second "+1" is a new comment with a new key, and is allowed. On a **409** (you edited after a send whose answer was lost), the app says your earlier version was posted, reloads the thread so you can see it, **keeps your edited text** in the box, and makes a new key, so Send posts the edit as a new comment. |

### Why a key, when votes didn't need one

M6's double-tap was harmless because a vote is a **set**: "set my vote to yes" twice is still one vote, and the primary key on `(request_id, user_id)` said so. A comment isn't: **"add this comment" twice is two comments**, and two identical comments are fine in general ("+1", "Thanks!"). So the request has to carry something that says "this is the same comment as before": the key.

It matters more on a phone than it did in the browser. The classic case: you tap Send in a lift, the request reaches the server and is saved, but the answer never comes back. The app shows "Couldn't reach the API", and you tap Send again when the signal returns. Without the key, that's a second comment. With it, the server recognizes the retry.

| The retry carries | The database sees                         | Result                |
| ----------------- | ----------------------------------------- | --------------------- |
| No key            | Two inserts                               | Two comments          |
| The same key      | `ON CONFLICT (author_id, submission_key)` | One comment, any race |

The insert is `INSERT … ON CONFLICT (author_id, submission_key) DO NOTHING RETURNING …`, then a read of the comment that key already saved: no exception, no race, the same shape as M6's vote.

### The endpoints

| Request                        | Body                                         | Success                                                                                                          | Refusals                     |
| ------------------------------ | -------------------------------------------- | ---------------------------------------------------------------------------------------------------------------- | ---------------------------- |
| `GET /requests/{id}/comments`  | –                                            | **200** `{ "items": [{ "id", "body", "authorName", "createdAt" }] }`, oldest first                               | 404                          |
| `POST /requests/{id}/comments` | `{ "body": "…", "submissionKey": "<uuid>" }` | **201** with the new comment (same shape as an item); **200** with the saved one for a repeat with the same text | 400, 401, 403, 404, 409, 429 |

`GET` is the same for everyone (nothing in it is about _you_), so it ignores tokens altogether: no `CurrentUser`, no V2b 401, and the app's cache key has **no viewer** in it (`["comments", id]`), unlike M6's board (V2a). `{ "items": [...] }` rather than a bare array leaves room for paging later without breaking the app.

## Who writes what

| File                                                        | What                                                                                                                                                                         | Who                  |
| ----------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------- |
| `Permissions.cs`                                            | `CanComment(AppUser? user)` (with decision A unchanged, the status doesn't matter, so it isn't a parameter)                                                                  | 🧑 Jonathan          |
| `Comments/CommentEndpoints.cs`                              | `GET` and `POST /requests/{id}/comments`, with a marked method for steps 1 and 2 and another for step 4                                                                      | Claude, 🧑 the slots |
| `Comments/CommentInput.cs`                                  | C5 and C11: the body (sharing M5's text rules in `RequestInput`) and the key                                                                                                 | Claude               |
| `Comments/CommentStore.cs`                                  | Listing a request's comments; adding one with `ON CONFLICT` (C12)                                                                                                            | Claude               |
| `mobile/src/api/comments.ts`                                | `fetchComments`, `addComment`                                                                                                                                                | Claude               |
| `mobile/src/components/CommentThread.tsx`, `CommentBox.tsx` | The thread and the box: one key per comment (C13), errors kept, sign-in link                                                                                                 | Claude               |
| `mobile/src/app/requests/[id].tsx`                          | The thread and the box under the request. It becomes a form screen, so it moves into `FormScreen` (iOS 26's glass header and the keyboard) and joins `form-screens.test.tsx` | Claude               |
| OpenAPI, `schema.d.ts`                                      | Regenerated                                                                                                                                                                  | Claude               |
| Tests                                                       | All of them                                                                                                                                                                  | Claude               |

As in M5 and M6: Claude writes everything first, with your parts throwing `NotImplementedException`, and checks it on a throwaway copy with stand-ins for yours.

**One install, possibly (you run it):** the app needs a random UUID for each key. Before writing that code, Claude checks the SDK 58 docs for whether React Native's runtime already has `crypto.randomUUID()`. If it doesn't, the command is `cd mobile && npx expo install expo-crypto`, which adds Expo's crypto module at the version SDK 58 expects.

### 🧑 Your pieces

**1. `CanComment`**, a plain function of its input:

```csharp
public static bool CanComment([NotNullWhen(true)] AppUser? user)
```

| Who                                 | Result  |
| ----------------------------------- | ------- |
| Visitor                             | `false` |
| Signed-in user or admin, any status | `true`  |
| Demo account                        | `false` |

**Pick the return type that tells the truth**, as in M5 and M6. `[NotNullWhen(true)]` promises the compiler "true means not null", which holds here. But decision B refuses a signed-in user too, so a reader might take "false" to mean "a visitor". Your old M7 chose a plain `bool` for exactly that reason. If you revisit decision A, the status comes back as a parameter, as in `CanVote`.

**2. Steps 1 and 2** (`IdentifyAndAuthorizeAsync`), in the same order as M6:

1. **Who is this:** `await currentUser.GetAsync()`. A visitor gets **401**, before anything else (C4, C9).
2. **Are they allowed:** does the request exist? The provided `CommentStore.RequestExistsAsync(id)` says; no is **404** (C8). Then `CanComment`: no is **403**, with a message that says what they can do (C10).

**3. Step 4** (`CheckRateLimitAsync`): the same shape as M6's, with `RateLimitAction.Comment`.

**The same wrinkle as M6:** step 2 reads the database before step 3 validates the body. That's fine: nothing that can still refuse runs after step 4.

## Tests (Claude)

| File                                     | Type        | Covers                                                                                                                                                                                                                                                                                                                                                                                                                |
| ---------------------------------------- | ----------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Unit/PermissionsTests.cs`               | unit        | `CanComment`: visitor, user, admin, demo                                                                                                                                                                                                                                                                                                                                                                              |
| `Unit/CommentInputTests.cs`              | unit        | C5: the body's limits, sharing M5's rules (trim, `\r\n`, 2,000 by Postgres's count, whitespace only); C11: a missing key and the all-zero key refused                                                                                                                                                                                                                                                                 |
| `Integration/CommentStoreTests.cs`       | integration | C1: oldest first, the author's name and never the email, only this request's comments; C12: the same key twice → one comment; 20 at once with one key → one; the same key from two authors → two                                                                                                                                                                                                                      |
| `Integration/CommentEndpointTests.cs`    | integration | C4, C7–C12 through the real endpoints: a visitor saves nothing and uses no quota; odd ids; a bad body or key uses no quota; the 21st comment in 10 minutes refused; the demo refused on any status; comments on a shipped request allowed; decision D: a repeat with the same text → 200 and the same id, with different text → 409, one row either way                                                               |
| `Integration/OpenApiTests.cs`            | integration | Both endpoints list every response, and each refusal's body matches the document (PR #8's test)                                                                                                                                                                                                                                                                                                                       |
| `mobile/__tests__/comments.test.tsx`     | unit        | C2, C3, C6, C13: the thread oldest first with HTML shown as text and line breaks kept; a visitor's sign-in link; the demo's note; an error keeps the text; success appends and clears; a retry after a network failure sends the **same** key; the next comment gets a **new** one; a double-tap sends once; a 409 shows the message, reloads the thread, keeps the edited text and sends the next try with a new key |
| `mobile/__tests__/form-screens.test.tsx` | unit        | The request's page is inside `FormScreen`                                                                                                                                                                                                                                                                                                                                                                             |

## The walkthrough: the key from the command line

Once M7 works and its tests pass, you run this with me, as in M6:

1. Run the API. Get a token for **your** account (`/auth/login`) and pick a request id.
2. **Make a key:** `uuidgen`. Post a comment with it. Predict the status line first.
3. **Send exactly the same thing again.** Predict: the status line, the comment's `id`, and the number of rows in `comments` for that request. Then send the **same key with different text**, and predict again (decision D).
4. **Same body, new key:** a deliberate second "+1". What happens, and why is that right?
5. **The all-zero key** (`00000000-0000-0000-0000-000000000000`): predict, then send. Then ask why the server must refuse it rather than accept it (C11).
6. **A race, on purpose:** send one key five times at the same moment from the shell (`for i in 1 2 3 4 5; do curl … & done; wait`). How many rows? Who decided: your code, or Postgres?
7. **Write up what you saw** in a section at the end of this file. In particular: compare the key with your old M7's Server Action, and say what the app would have to do if the API had no key at all.

## Checked on the iPhone

Read a request's comments signed out, with a "Sign in to comment" link; sign in and add one: it appears at once and the box empties; a comment with `<b>bold</b>` and line breaks shows exactly as typed; an empty or whitespace-only comment shows the error and keeps the text; a fast double-tap on Send posts once; the box isn't hidden by the keyboard or the glass header; the demo sees why it can't comment; **turn on Airplane Mode, tap Send, see the error, turn it off, tap Send again: one comment**. (The 409 path needs a send that's saved but whose answer is lost, which Airplane Mode can't produce on cue; the Jest test and the walkthrough cover it.)

## Coming from Next.js

| Your old M7                                        | Here                                                                                               |
| -------------------------------------------------- | -------------------------------------------------------------------------------------------------- |
| `addComment` Server Action with a hidden key field | `POST /requests/{id}/comments` with `submissionKey` in the JSON body                               |
| `crypto.randomUUID()` in the browser               | The same call, or `expo-crypto`'s `randomUUID()` on the phone (see "One install")                  |
| Drizzle's `.onConflictDoNothing()`                 | `ON CONFLICT … DO NOTHING` through `ExecuteSqlInterpolatedAsync`, as M6's vote                     |
| `revalidatePath` after posting                     | Appending the server's comment to the `["comments", id]` cache                                     |
| The comment list rendered on the server            | `GET /requests/{id}/comments` + `useQuery`, with no viewer in the key (nothing in it is about you) |

## Decisions

### Carried over (say so below if you'd change one)

- **A. Comments on every status.** A conversation can continue after a decision.
- **B. The demo account can't comment.** It's shared, so its comments would be anonymous and an easy spam path.
- **C. A submission key, unique per author.** Built in M4.

### 🧑 D. What does a repeat with the same key get back?

The database guarantees one comment (C12). This is only about the **answer** to the second request.

| Option                                        | A repeat gets                                                                                       | For                                                                                                                                                                        | Against                                                                                                                  |
| --------------------------------------------- | --------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------ |
| **1. The saved comment**                      | **200** with the comment the key already saved, whatever the new body says (the first gets **201**) | A retry gets the same result as the original, so the app needs no special case: it shows what was saved                                                                    | If you edit the text after a failed send and retry, the edit is silently dropped: the server shows your first version    |
| **2. The saved comment, if the body matches** | **200** if the body is the same; **409 Conflict** if the key was used for a different body          | An edited retry isn't silently dropped: the app can say "your earlier version was posted". Stripe's API works this way: a key reused with different parameters is an error | One more case for the server (compare the trimmed bodies) and the app (a 409 message, a refetch, a new key for the edit) |
| **3. Always a refusal**                       | **409 Conflict**, every time                                                                        | Simple on the server                                                                                                                                                       | A retry looks like an error, though the comment _was_ saved. The app must special-case 409 as "it worked after all"      |

I'd pick **option 1**. The edited-retry case needs three things at once (the first send saved, its answer lost, and the text changed before retrying), and even then nothing is lost that the user can't see: the thread shows what was saved, and they can add the edit as a new comment. Option 2 is right for an API that strangers integrate with, like Stripe's, where a reused key with a different body usually means a bug in their code.

**Either way, a repeat uses quota:** step 4 runs before step 5 finds the key. Retries are rare, and 20 per 10 minutes leaves room.

**Option 2 refuses after step 4, on purpose.** CLAUDE.md's rule is that nothing that can still refuse runs after the rate limit. The 409 is the same exception M6 already has (a request deleted between step 2 and the save → 404): only the save itself can tell, race-free, whether the key was used. A check before step 4 would be a separate query, and two requests at the same moment could both pass it. So the 409 is decided in step 5, by the insert's conflict, and that attempt has used quota.

## Out of scope

Editing or deleting your own comment (not in v1), admin deletion (M8), replies and threads, comment counts on the board, and paging long conversations: the rate limit keeps them short for now, and `{ "items" }` leaves room to add it.

## Jonathan's decisions

**A.** Confirmed: comments are allowed on every status. Votes help decide, but comments are a conversation that can continue after a decision.

**B.** Confirmed: the demo account can't comment. It's shared, so its comments would be anonymous and an easy spam path.

**C.** Confirmed: a submission key per comment, unique per author, so a double-submit saves one comment.

**D.** Option 2: a repeat with the same key and the same text returns 200 with the saved comment, so retries look like success. The same key with different text returns 409, so an edit made after a dropped connection isn't silently lost. This matches how APIs like Stripe treat idempotency keys.

**CanComment returns bool**, because false means either a visitor or the demo account, so it can't promise that false means "no user". It uses [NotNullWhen(true)], since true always means a signed-in user.

## Walkthrough: what I saw

**Eight sends to POST /requests/51/comments with curl, signed in as me:**

| Step | What I sent                            | Answer                                 | Comments on request 51 |
| ---- | -------------------------------------- | -------------------------------------- | ---------------------- |
| 2    | A new key, "Hello from curl"           | 201 Created                            | 1                      |
| 3    | The same key and text again (a retry)  | 200, the same comment                  | 1                      |
| 3    | The same key, different text (an edit) | 409 Conflict; the first comment stands | 1                      |
| 4    | A new key                              | 201 Created                            | 2                      |
| 5    | The all-zero key                       | 400 Bad Request                        | 2                      |
| 6    | One new key, five times at once        | One 201, four 200s                     | 3                      |

**Retry, edit, or new comment.** The submission key decides, not the text. The same key means "the same comment I already tried to post." If the request and text match, it's a retry, so the server answers 200 with the saved comment. If the text differs, it's an edit after a lost response, so it's 409, and my edit isn't silently dropped. A new key is a new comment, even with identical text, so two deliberate "+1"s are both allowed.

**Who decided in the race.** Postgres did, through the unique index on (author_id, submission_key). All five requests passed every check, because none of them knew about the others. Then each one ran INSERT ... ON CONFLICT DO NOTHING, Postgres let exactly one write, and the other four found the key taken. If the code had checked "is this key used?" first and inserted afterward, all five could have checked before any of them inserted, and I'd have five rows. The constraint has to decide in the same statement that writes.

**Two surprises.**

- Comment ids 5, 6, and 8 were used up by attempts that saved nothing. Postgres takes a number from the sequence before it finds a conflict, so gaps in ids are normal.
- Every attempt counted against my rate limit, including the 200s and the 409.

**Compared with my Next.js tracker.** The old M7 put the key in a hidden form field and used Drizzle's .onConflictDoNothing(). Here the key is a JSON field and the API uses ON CONFLICT directly, but the idea is the same: let the database decide.

**Without a key at all.** The app couldn't retry safely. In my Airplane Mode test, the app doesn't know whether the first send reached the server. Without a key, a retry could post the comment twice. To be safe, the app would have to either not retry, risking a lost comment, or check the thread for the same text first, which is the "check, then insert" race again.
