// The vote button on the board (M6, V1, V4–V6, V10), with a fake API.

import { fireEvent, screen, waitFor } from "@testing-library/react-native";

import BoardScreen from "@/app/index";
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

// The board, signed in, with one row, and any extra routes (the vote).
async function boardWith(routes: Parameters<typeof fakeApi>[0], options: { row?: object; me?: object } = {}) {
  await saveTokens(tokens("access-1"));
  const api = fakeApi({
    "GET /health": () => respond(200),
    "GET /me": () => respond(200, me(options.me)),
    "GET /requests?page=1": () => respond(200, { items: [row(options.row)], page: 1, hasMore: false }),
    ...routes,
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("Dark mode");
  return api;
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
