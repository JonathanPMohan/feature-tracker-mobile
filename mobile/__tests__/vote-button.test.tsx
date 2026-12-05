// The vote button on the board (M6, V1, V4–V6, V10), with a fake API.

import { fireEvent, screen, waitFor } from "@testing-library/react-native";

import BoardScreen from "@/app/index";
import { VoteButton } from "@/components/VoteButton";
import { saveTokens } from "@/auth/tokenStore";

import { fakeApi, respond, tokens, type FakeRequest } from "../test-utils/fakeApi";
import { reset } from "../test-utils/secureStoreMock";
import { renderWithProviders } from "../test-utils/renderWithProviders";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));
const { router, resetRouterMock } = jest.requireMock("expo-router") as typeof import("../test-utils/expoRouterMock");

beforeEach(() => {
  reset();
  resetRouterMock();
});

const row = (overrides: object = {}) => ({
  id: 7,
  title: "Dark mode",
  status: "open",
  voteCount: 2,
  authorName: "Ann",
  createdAt: new Date().toISOString(),
  hasVoted: false,
  ...overrides,
});

const me = (overrides: object = {}) => ({
  id: "u1",
  email: "ann@example.com",
  displayName: "Ann",
  role: "user",
  isDemo: false,
  ...overrides,
});

// The board, signed in as Ann (u1), with one row (or `rows`), and any extra
// routes (the vote). Returns the fake API, plus the query cache to inspect.
async function boardWith(
  routes: Parameters<typeof fakeApi>[0],
  options: { row?: object; rows?: object[]; me?: object } = {},
) {
  await saveTokens(tokens("access-1"));
  const api = fakeApi({
    "GET /health": () => respond(200),
    "GET /me": () => respond(200, me(options.me)),
    "GET /requests?page=1": () => respond(200, { items: options.rows ?? [row(options.row)], page: 1, hasMore: false }),
    ...routes,
  });
  const { queryClient } = await renderWithProviders(<BoardScreen />);
  await screen.findByText("Dark mode");
  return Object.assign(api, { queryClient });
}

// A response the test releases when it chooses: "the server is still thinking".
function later() {
  let release!: (response: ReturnType<typeof respond>) => void;
  const promise = new Promise<ReturnType<typeof respond>>((resolve) => (release = resolve));
  return { route: (_request: FakeRequest) => promise, release };
}

test("tapping changes the count at once, then settles on the server's answer", async () => {
  // V5: optimistic. The server says 5 (others voted meanwhile), not 3.
  const vote = later();
  await boardWith({ "PUT /requests/7/vote": vote.route });
  try {
    await fireEvent.press(screen.getByLabelText("Vote"));

    // findBy, not getBy: the button first cancels any board fetch in
    // flight (so it can't overwrite the new count), THEN changes the count.
    expect(await screen.findByText("▲ 3")).toBeTruthy(); // before the server answers
  } finally {
    // Always answer, even if the check above failed: a request left open
    // forever would keep Jest from finishing.
    vote.release(respond(200, { voteCount: 5, hasVoted: true }));
  }
  expect(await screen.findByText("▲ 5")).toBeTruthy();
  expect(screen.getByLabelText("Remove your vote")).toBeTruthy();
});

test("not voted sends PUT; voted sends DELETE: set, never flip", async () => {
  // V4: the button asks for the opposite of what it shows.
  const api = await boardWith(
    { "DELETE /requests/7/vote": () => respond(200, { voteCount: 1, hasVoted: false }) },
    { row: { hasVoted: true } },
  );

  await fireEvent.press(screen.getByLabelText("Remove your vote"));

  await screen.findByText("▲ 1");
  expect(api.calls.filter((c) => c.path === "/requests/7/vote").map((c) => c.method)).toEqual(["DELETE"]);
});

test("a second tap while the first is sending sends nothing", async () => {
  // Disabled while pending: a convenience (the server's "set" holds without it).
  const vote = later();
  const api = await boardWith({ "PUT /requests/7/vote": vote.route });
  try {
    await fireEvent.press(screen.getByLabelText("Vote"));
    // It shows "voted" now (optimistic), but is disabled until the answer.
    await fireEvent.press(await screen.findByLabelText("Remove your vote"));
  } finally {
    vote.release(respond(200, { voteCount: 3, hasVoted: true }));
  }
  await screen.findByText("▲ 3");
  expect(api.calls.filter((c) => c.path === "/requests/7/vote")).toHaveLength(1);
});

test("a refusal puts the count back and shows the reason", async () => {
  // V5, V10: the server said no.
  await boardWith({ "PUT /requests/7/vote": () => respond(403, { detail: "Voting has closed on this request." }) });

  await fireEvent.press(screen.getByLabelText("Vote"));

  expect(await screen.findByText("Voting has closed on this request.")).toBeTruthy();
  expect(screen.getByText("▲ 2")).toBeTruthy(); // back where it was
  expect(screen.getByLabelText("Vote")).toBeTruthy();
});

test("the rate limit's message is shown", async () => {
  // V7.
  await boardWith({ "PUT /requests/7/vote": () => respond(429, { detail: "Try again in 1 minute." }) });

  await fireEvent.press(screen.getByLabelText("Vote"));

  expect(await screen.findByText("Try again in 1 minute.")).toBeTruthy();
});

test("voting doesn't refetch the board, so it doesn't re-sort under your finger", async () => {
  // V6: the count changes in place; the order waits for the next load.
  const api = await boardWith({ "PUT /requests/7/vote": () => respond(200, { voteCount: 3, hasVoted: true }) });

  await fireEvent.press(screen.getByLabelText("Vote"));
  await screen.findByLabelText("Remove your vote");

  // Give any refetch a chance to start, then check none did.
  await waitFor(() => expect(api.calls.filter((c) => c.path === "/requests?page=1")).toHaveLength(1));
});

test("the demo account sees the count, a disabled button and a note", async () => {
  // Decision B in the app (the API refuses anyway).
  const api = await boardWith({}, { me: { isDemo: true } });

  expect(screen.getByText("Sign up to vote")).toBeTruthy();
  expect(screen.queryByLabelText("Vote")).toBeNull();
  expect(api.calls.some((c) => c.path === "/requests/7/vote")).toBe(false);
});

test("a decided request's button is disabled", async () => {
  // Decision A in the app: frozen both ways.
  await boardWith({}, { row: { status: "shipped", hasVoted: true } });

  expect(screen.getByText("Voting closed")).toBeTruthy();
  expect(screen.queryByLabelText("Remove your vote")).toBeNull();
});

test("a visitor's button leads to sign in", async () => {
  // Old V2: no token, so no /me; the board as a visitor.
  fakeApi({
    "GET /health": () => respond(200),
    "GET /requests?page=1": () => respond(200, { items: [row()], page: 1, hasMore: false }),
  });
  await renderWithProviders(<BoardScreen />);

  await fireEvent.press(await screen.findByLabelText("Sign in to vote"));

  expect(router.push).toHaveBeenCalledWith("/sign-in");
});

// ---------- M9, P1: "Sign in" only for someone signed out (PR #10, finding 3) ----------

test("while saved tokens are being checked, the button shows the count and no sign-in", async () => {
  // /me hasn't answered yet: you may well be signed in.
  await saveTokens(tokens("access-1"));
  fakeApi({ "GET /me": () => new Promise(() => {}) });
  await renderWithProviders(<VoteButton requestId={7} voteCount={2} hasVoted={false} status="open" />);

  expect(screen.getByLabelText("2 votes")).toBeTruthy();
  expect(screen.queryByLabelText("Sign in to vote")).toBeNull();
  expect(screen.queryByText("Can't reach the API")).toBeNull();
});

test("with the API unreachable at startup, the button doesn't offer to sign in", async () => {
  // Tokens are saved, but /me couldn't be asked. Before M9, the button said
  // "Sign in to vote" and opened the sign-in screen.
  await saveTokens(tokens("access-1"));
  fakeApi({
    "GET /health": () => respond(200),
    "GET /me": () => Promise.reject(new TypeError("Network request failed")),
    "GET /requests?page=1": () => respond(200, { items: [row()], page: 1, hasMore: false }),
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("Dark mode");

  expect(await screen.findByText("Can't reach the API")).toBeTruthy();
  expect(screen.getByLabelText("2 votes")).toBeTruthy();
  expect(screen.queryByLabelText("Sign in to vote")).toBeNull();
});

// ---------- /code-review on PR #8 ----------
// Each of these failed before its fix.

test("a vote changes only your copies, never another account's or the visitor's", async () => {
  // Finding 1, V2a: hasVoted is about the viewer. Ann (u1) votes; the board
  // cached for the visitor and Bob's (u2) copy of the request's page must
  // stay exactly as they were. Before the fix, both said Ann's vote was theirs.
  const { queryClient } = await boardWith({
    "PUT /requests/7/vote": () => respond(200, { voteCount: 3, hasVoted: true }),
  });
  const visitorsBoard = { pages: [{ items: [row()], page: 1, hasMore: false }], pageParams: [1] };
  const bobsPage = { ...row(), description: "d" };
  queryClient.setQueryData(["requests", "active", "visitor"], visitorsBoard);
  queryClient.setQueryData(["request", 7, "u2"], bobsPage);

  await fireEvent.press(screen.getByLabelText("Vote"));
  await screen.findByLabelText("Remove your vote");

  // toBe: the very same objects, untouched.
  expect(queryClient.getQueryData(["requests", "active", "visitor"])).toBe(visitorsBoard);
  expect(queryClient.getQueryData(["request", 7, "u2"])).toBe(bobsPage);
});

test("a failed vote doesn't undo a vote on another row that succeeded", async () => {
  // Finding 2: vote on Dark mode (held), then on Offline mode (succeeds),
  // then Dark mode fails. Before the fix, its rollback restored a copy of
  // the whole list taken before either tap, wiping out Offline mode's vote.
  const darkMode = later();
  await boardWith(
    {
      "PUT /requests/7/vote": darkMode.route,
      "PUT /requests/8/vote": () => respond(200, { voteCount: 6, hasVoted: true }),
    },
    { rows: [row(), row({ id: 8, title: "Offline mode", voteCount: 5 })] },
  );
  try {
    await fireEvent.press(screen.getAllByLabelText("Vote")[0]);
    await screen.findByText("▲ 3"); // Dark mode, optimistic
    await fireEvent.press(screen.getByLabelText("Vote")); // only Offline mode still says "Vote"
    await screen.findByText("▲ 6"); // Offline mode, the server's answer
  } finally {
    darkMode.release(respond(429, { detail: "Try again in 1 minute." }));
  }

  await screen.findByText("Try again in 1 minute.");
  expect(screen.getByText("▲ 2")).toBeTruthy(); // Dark mode: back where it was
  expect(screen.getByText("▲ 6")).toBeTruthy(); // Offline mode: keeps its vote
});

test("a copy that already shows your vote isn't counted twice", async () => {
  // Finding 4: the request's page was loaded after an earlier vote, so it
  // already says "voted, 3"; the board row is older ("not voted, 2"). Voting
  // from the board sets both to "voted": the page must stay at 3, not 4.
  const vote = later();
  const { queryClient } = await boardWith({ "PUT /requests/7/vote": vote.route });
  queryClient.setQueryData(["request", 7, "u1"], { ...row({ voteCount: 3, hasVoted: true }), description: "d" });
  try {
    await fireEvent.press(screen.getByLabelText("Vote"));
    await screen.findByText("▲ 3"); // the board row, optimistic

    // Checked before the server answers: its answer would hide the mistake.
    expect(queryClient.getQueryData<{ voteCount: number }>(["request", 7, "u1"])?.voteCount).toBe(3);
  } finally {
    vote.release(respond(200, { voteCount: 3, hasVoted: true }));
  }
  await screen.findByLabelText("Remove your vote");
});

test("when the session has ended, the button signs you out and leads to sign in", async () => {
  // Finding 5, U19: the vote got 401, and the refresh failed too, so
  // apiFetch deleted the tokens. Before the fix, the app still looked
  // signed in, and every tap failed again with nowhere to go.
  await boardWith({
    "PUT /requests/7/vote": () => respond(401),
    "POST /auth/refresh": () => respond(401),
  });

  await fireEvent.press(screen.getByLabelText("Vote"));

  await fireEvent.press(await screen.findByLabelText("Sign in to vote"));
  expect(router.push).toHaveBeenCalledWith("/sign-in");
});

test("a board refresh the vote interrupted runs again once the vote settles", async () => {
  // Finding 7: the vote cancels a board fetch in progress (it would
  // overwrite the new count). Before the fix, that fetch was simply lost: a
  // pull to refresh ended quietly on the old rows. The third load has the
  // newest count (9), so it shows only if the refresh really runs again.
  let loads = 0;
  const pull = later();
  const api = await boardWith({
    "GET /requests?page=1": (request) => {
      loads += 1;
      if (loads === 2) {
        return pull.route(request); // the refresh, held open
      }
      const fresh = loads === 1 ? row() : row({ voteCount: 9, hasVoted: true });
      return respond(200, { items: [fresh], page: 1, hasMore: false });
    },
    "PUT /requests/7/vote": () => respond(200, { voteCount: 3, hasVoted: true }),
  });
  try {
    void fireEvent(screen.getByTestId("board"), "refresh"); // pull to refresh
    await waitFor(() => expect(api.calls.filter((c) => c.path === "/requests?page=1")).toHaveLength(2));

    await fireEvent.press(screen.getByLabelText("Vote"));

    expect(await screen.findByText("▲ 9")).toBeTruthy();
  } finally {
    pull.release(respond(200, { items: [row()], page: 1, hasMore: false })); // cancelled: ignored
  }
});
