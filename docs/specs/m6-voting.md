# Spec: voting (M6)

**Owner:** Claude writes the vote endpoints' other steps, the queries, the vote button and all tests. **Jonathan writes `CanVote` and the vote endpoint's authorization steps** (🧑 below), then runs the walkthrough at the end. M6's Claude Code skill is **debugging with Claude**: the walkthrough sends votes from the command line and watches the server refuse them.

**After M6, the app is the first shareable version** (PLAN.md): people can sign up, submit, browse and vote, with rate limits on.

The rules are your old M6's V1–V10. **Your old decisions carry over unchanged:** voting only on active requests, with votes on decided requests kept and frozen (A), and the demo account can't vote (B). This spec has no new decisions; say so under "Jonathan's decisions" if you'd change either.

## Rules

**Server** means it holds even when someone skips the app and calls the API directly.

| #   | Rule                                                                                                                                                                                                                                                                                                                                                                    |
| --- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| V1  | A signed-in user can vote for a request from the board and from its page, and take the vote back the same way. Authors can take back their own first vote too, so a request can reach 0.                                                                                                                                                                                |
| V2  | **Server:** `GET /requests` and `GET /requests/{id}` say whether _you_ have voted (`hasVoted`). For a visitor it's always `false`.                                                                                                                                                                                                                                      |
| V2a | The app caches the board **per signed-in user**: after signing out or switching accounts, no button shows someone else's vote.                                                                                                                                                                                                                                          |
| V2b | **Server** (added after /code-review on PR #8): browsing needs no token, but a token that is **sent and refused** (expired after its hour, tampered) gets **401** on `GET /requests` and `GET /requests/{id}`, never a visitor's answer. The app then refreshes and asks again, instead of caching "you voted for nothing" under your name. A valid token for a deleted account is still a visitor (M3). Also: a vote changes only **your** cached copies (V2a). |
| V3  | **Server:** a visitor's vote is refused with **401**, even sent directly. Nothing changes and no quota is used.                                                                                                                                                                                                                                                         |
| V4  | **Server, safe against double-taps:** the request says "set my vote to yes" (`PUT /requests/{id}/vote`) or "to no" (`DELETE /requests/{id}/vote`), never "flip it". Two identical taps leave one vote, never zero and never an error. Twenty `PUT`s at the same moment: still one vote. A mix of `PUT`s and `DELETE`s at the same moment: 0 or 1 votes, never an error. |
| V5  | The count and the button change the moment you tap (an optimistic update), then settle on the server's answer. If the server refuses, both go back, and the reason shows.                                                                                                                                                                                               |
| V6  | The board doesn't re-sort under your finger: your tap changes the count in place, and the order updates on the next load or pull to refresh.                                                                                                                                                                                                                            |
| V7  | **Server:** 60 vote changes per user per minute (PLAN.md), `RateLimitAction.Vote` (M5). Over the limit: **429** "Try again in 1 minute", nothing changes.                                                                                                                                                                                                               |
| V8  | **Server:** a request id that doesn't exist, or can't (`abc`, `0`, too big for `int`), gets **404**, never a crash.                                                                                                                                                                                                                                                     |
| V9  | **Server:** the five steps, in order: who is this → are they allowed → is the input valid → under the limit → save. The visitor check comes before the request lookup (your old M6's `/code-review` finding 6): a signed-out call is told to sign in whatever id it sends, without a database query.                                                                    |
| V10 | **Server:** decisions A and B hold. A vote on a shipped or declined request, or by the demo account, gets **403** with a message, and changes nothing. "Frozen" means both ways: no new votes, and no removing old ones.                                                                                                                                                |

### Why "set", not "flip" (V4)

A double-tap sends two requests before the first answer arrives.

| Each request says        | Two taps give                                            |
| ------------------------ | -------------------------------------------------------- |
| **"Flip my vote"**       | vote, then unvote: you tapped "vote" and ended with none |
| **"Set my vote to yes"** | yes, then yes: one vote, as intended                     |

HTTP already has this split. **`PUT`** means "make it so" and **`DELETE`** "make it gone", and both are defined as safe to repeat. The button knows what it shows, so it sends the opposite: `PUT` when it shows "not voted". The database does the rest: `INSERT … ON CONFLICT DO NOTHING` to vote (your M4 primary key decides), `DELETE` to unvote.

### The response

Both return **200** with `{ "voteCount": 13, "hasVoted": true }`: the server's answer, which the button settles on (V5). Refusals: 401, 403 with a `detail` message, 404, 429.

## Who writes what

| File                                   | What                                                                                                  | Who                  |
| -------------------------------------- | ----------------------------------------------------------------------------------------------------- | -------------------- |
| `Permissions.cs`                       | `CanVote(AppUser? user, RequestStatus status)`                                                        | 🧑 Jonathan          |
| `Votes/VoteEndpoints.cs`               | `PUT` and `DELETE /requests/{id}/vote`, with a marked method for steps 1 and 2 and another for step 4 | Claude, 🧑 the slots |
| `Votes/VoteStore.cs`                   | Setting a vote (insert or delete) and reading the new count                                           | Claude               |
| `Requests/RequestQueries.cs`           | `hasVoted` on the board and a request's page                                                          | Claude               |
| `mobile/src/components/VoteButton.tsx` | The button: optimistic count, disabled while sending, the refusal message                             | Claude               |
| OpenAPI, `schema.d.ts`                 | Regenerated                                                                                           | Claude               |
| Tests                                  | All of them                                                                                           | Claude               |

### 🧑 Your pieces

As in M5: Claude writes everything first, with your parts throwing `NotImplementedException`, and checks his code on a throwaway copy with stand-ins for yours.

**1. `CanVote`**, a plain function of its inputs:

```csharp
public static bool CanVote(AppUser? user, RequestStatus status)
```

A plain `bool`, **not** `[NotNullWhen(true)]` as on `CanSubmitRequest`. Here it would still be true ("true" always means "not null"), but `CanVote` refuses signed-in users too, so a reader might take "false" to mean "a visitor". Your old M6 made the same call about type predicates.

It takes the status, not the whole request, because that's all decision A needs, and it keeps the function free of the database. Decision A as an **allow-list** (open, planned, in progress), as your old M6 settled after review: a status added later can't take votes until someone decides it should.

| Who                     | Status                     | Result  |
| ----------------------- | -------------------------- | ------- |
| Visitor                 | any                        | `false` |
| Signed-in user or admin | open, planned, in progress | `true`  |
| Signed-in user or admin | shipped, declined          | `false` |
| Demo account            | any                        | `false` |

**2. Steps 1 and 2** (`IdentifyAndAuthorizeAsync`), in this order:

1. **Who is this:** `await currentUser.GetAsync()`. A visitor gets **401**, before anything else (V9).
2. **Are they allowed:** load the request's status with the provided `VoteStore.FindStatusAsync(id)`, which returns `null` for any id that isn't a request; that's **404**. Then `CanVote`; no is **403**, with a message that says why. `VoteRefusals.Forbidden("…")` builds it. The demo and a decided request deserve different messages; say what the user can do.

**3. Step 4** (`CheckRateLimitAsync`): the same shape as M5's, with `RateLimitAction.Vote`.

**4. Step 1 for browsing** (`IdentifyViewerAsync` in `BrowseEndpoints.cs`, added after /code-review on PR #8, finding 3): who is looking, and was a token sent that the server refused? Return `(viewer, tokenRefused)`; the endpoints turn `tokenRefused` into 401 (V2b). The method's comment lists the four cases and a hint.

**A wrinkle, as in your old M6:** "are they allowed" needs the request, so step 2 reads the database before step 3 validates the input. That's fine. The five-step order is about one thing: nothing that can still refuse may run after the rate limit, because only the rate limit uses up quota. Reads before it are free.

## Tests (Claude)

| File                                    | Type        | Covers                                                                                                                                                                                                                         |
| --------------------------------------- | ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `Unit/PermissionsTests.cs`              | unit        | `CanVote`: visitor, user, admin, demo × each status, including a status that might be added later                                                                                                                              |
| `Integration/VoteStoreTests.cs`         | integration | V4: two `PUT`s leave one vote; two `DELETE`s are fine; 20 `PUT`s at once → 1 vote; a mix at once → 0 or 1, no error; the count returned is right                                                                               |
| `Integration/VoteEndpointTests.cs`      | integration | V1, V3, V7–V10 through the real endpoints: a visitor changes nothing and uses no quota; odd ids; the author's own vote removable; frozen both ways on a decided request; the demo refused; the 61st change in a minute refused |
| `Integration/BrowseTests.cs`            | integration | V2: `hasVoted` true for the voter, false for others and for a visitor                                                                                                                                                          |
| `mobile/__tests__/vote-button.test.tsx` | unit        | V5, V6: the optimistic count, `PUT` when not voted and `DELETE` when voted, going back with the message on a refusal, disabled while sending, the board not refetched after a vote                                             |
| `mobile/__tests__/board.test.tsx`       | unit        | V2a: the board's cache is per user                                                                                                                                                                                             |
| `Integration/BrowseTokenTests.cs`       | integration | V2b on both browse endpoints: no token → visitor; a garbage token → 401; an expired token → 401, then a refreshed one sees your vote; a deleted account's token → visitor |
| `mobile/__tests__/vote-button.test.tsx` | unit        | /code-review on PR #8: a vote changes only your copies; a failed vote doesn't undo another row's; a copy already showing your vote isn't counted twice; an ended session signs you out; an interrupted refresh runs again |

## The walkthrough: votes from the command line (M6's skill)

Once M6 works and its tests pass, you run this with me in Claude Code. It replaces your old walkthrough, where a server action was a POST with a `Next-Action` header:

1. Run the API. Pick a request id from `curl -s localhost:5080/requests | python3 -m json.tool`.
2. **A signed-out vote:** `curl -i -X PUT localhost:5080/requests/<id>/vote`. Predict the answer first, then check it. Look at the status line, and at the `votes` table, which mustn't change.
3. **The demo's token:** `curl -s -X POST localhost:5080/auth/demo` and copy `accessToken`.
4. **Break the server on purpose:** comment out your `CanVote` check (step 2's 403). Restart the API. Send `curl -i -X PUT localhost:5080/requests/<id>/vote -H "Authorization: Bearer <token>"`. The vote is saved, though the demo's button in the app is disabled. Put the check back, restart, send it again: **403**, and nothing changes.
5. **Write up what you saw** in a section at the end of this file. In particular: how does a refused vote look on the wire here, compared with your old app's `200 OK` carrying `{"ok":false}`?

## Checked on the iPhone

Vote and unvote on the board and a request's page; the count changes at once and stays; a fast double-tap leaves one vote; the board doesn't jump; the demo's button is disabled with a note; a shipped request's button is disabled; signed out, the button leads to sign in; sign out and back in as someone else, and no button shows the first user's votes.

## Coming from Next.js

| Your old M6                                 | Here                                                                                              |
| ------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| `setVote(requestId, voted)` server action   | `PUT` / `DELETE /requests/{id}/vote`: HTTP's own "set" verbs                                      |
| `useOptimistic`                             | TanStack Query's `useMutation` with `onMutate` (change the cache now) and `onError` (put it back) |
| The board's query joined "did you vote?"    | The same, through `CurrentUser` on an endpoint that doesn't _require_ sign-in                     |
| A refused action: `200 OK`, `{ ok: false }` | `401` / `403` / `429` with a Problem body                                                         |
| The walkthrough's `Next-Action` header      | A plain URL and verb: nothing to copy from dev tools                                              |

## Out of scope

Admin status changes, and so the vote-versus-status-change race (your old issue #14), arrive in M8 with the row lock; comments (M7); showing _who_ voted.

## Jonathan's decisions

**A.** Confirmed: votes only on active requests (open, planned, in progress), using an allow-list so a new status stays closed until decided. Votes on a shipped or declined request are frozen both ways, so the count stays an honest record of the demand behind the decision.

**B.** Confirmed: the demo account can't vote. It's shared, so its votes wouldn't represent a real person, and any visitor could add or remove them.

## Walkthrough: what I saw

**Four requests to PUT /requests/52/vote with curl, bypassing the app:**

| Who                  | Server                      | Result                            | Database                  |
| -------------------- | --------------------------- | --------------------------------- | ------------------------- |
| No token (a visitor) | Normal                      | 401, empty body                   | Unchanged                 |
| The demo account     | Normal                      | 403, with my "can't vote" message | Unchanged                 |
| The demo account     | CanVote check commented out | 200, voteCount 2                  | The demo's vote was saved |
| The demo account     | Check restored              | 403                               | Unchanged                 |

**401 vs 403.** 401 means "I don't know who you are"; 403 means "I know who you are, and the answer is no." The visitor check runs before the request lookup, so a visitor gets 401 even for an id that doesn't exist. They can't use 404s to find out which requests exist.

**The disabled button stopped nothing.** In the app, the demo's vote button is disabled. But one curl command skipped the app, and with my CanVote check commented out, the demo's vote was saved. The only real protection is the check on the server.

**Compared with my Next.js tracker.** The old app returned 200 OK with {"ok": false}, so to the network a refusal looked like a success, and you had to read the body to know. Here a refusal is a 4xx status, so curl, proxies, logs, and TanStack Query's onError all see it as a failure without reading the body.

**Two surprises.**

- The demo token expired after an hour. The app refreshes tokens automatically, but with curl, I had to get a new one.
- An old dotnet watch process kept answering on port 5080 after I "restarted" the API, so my changes seemed to do nothing. When a change has no effect, check for an unsaved file or an old process first.
