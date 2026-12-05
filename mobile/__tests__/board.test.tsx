// The board (M5, S1–S4 and decision A), with a fake API.

import { act, fireEvent, screen, waitFor } from "@testing-library/react-native";

import { Pressable, Text } from "react-native";

import { API_TIMEOUT_MS } from "@/api/client";
import BoardScreen from "@/app/index";
import { useAuth } from "@/auth/AuthContext";
import { saveTokens } from "@/auth/tokenStore";

import { fakeApi, respond, tokens } from "../test-utils/fakeApi";
import { reset } from "../test-utils/secureStoreMock";
import { renderWithProviders } from "../test-utils/renderWithProviders";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));
const { router, resetRouterMock } = jest.requireMock("expo-router") as typeof import("../test-utils/expoRouterMock");

beforeEach(() => {
  reset();
  resetRouterMock();
});

// A board row as the API sends it.
const row = (id: number, title: string, overrides: object = {}) => ({
  id,
  title,
  status: "open",
  voteCount: 2,
  authorName: "Ann",
  createdAt: new Date().toISOString(),
  hasVoted: false,
  ...overrides,
});
const page = (pageNumber: number, items: object[], hasMore = false) => ({ items, page: pageNumber, hasMore });

// Every board test also gets a /health answer, for ApiStatus in the header.
const health = { "GET /health": () => respond(200) };

test("shows each request's title, status, votes and author", async () => {
  fakeApi({ ...health, "GET /requests?page=1": () => respond(200, page(1, [row(1, "Dark mode", { status: "planned" })])) });

  await renderWithProviders(<BoardScreen />);

  expect(await screen.findByText("Dark mode")).toBeTruthy();
  // The status's label, not "planned". It appears twice: the row's badge,
  // and the filter chip with the same name.
  expect(screen.getAllByText("Planned")).toHaveLength(2);
  expect(screen.getByText("▲ 2")).toBeTruthy(); // the count, on the vote button (M6)
  expect(screen.getByText(/^Ann · /)).toBeTruthy();
});

test("asks for active requests by default, and for one status when a filter is tapped", async () => {
  // S4: no status parameter means "active" (old decision A).
  const api = fakeApi({
    ...health,
    "GET /requests?page=1": () => respond(200, page(1, [row(1, "Active one")])),
    "GET /requests?page=1&status=shipped": () => respond(200, page(1, [row(2, "Shipped one", { status: "shipped" })])),
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("Active one");

  await fireEvent.press(screen.getByText("Shipped"));

  expect(await screen.findByText("Shipped one")).toBeTruthy();
  expect(api.calls.map((c) => c.path).filter((p) => p.startsWith("/requests"))).toEqual([
    "/requests?page=1",
    "/requests?page=1&status=shipped",
  ]);
});

test("loads the next page near the end, and drops a request already shown", async () => {
  // Decision A: infinite scroll on top of ?page=N. Between pages, request 3
  // moved (votes changed), so page 2 sends it again.
  const api = fakeApi({
    ...health,
    "GET /requests?page=1": () => respond(200, page(1, [row(1, "First"), row(2, "Second"), row(3, "Moved")], true)),
    "GET /requests?page=2": () => respond(200, page(2, [row(3, "Moved"), row(4, "Fourth")], false)),
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("First");

  // What scrolling near the end does: FlatList calls onEndReached.
  await fireEvent(screen.getByTestId("board"), "onEndReached");

  expect(await screen.findByText("Fourth")).toBeTruthy();
  expect(screen.getAllByText("Moved")).toHaveLength(1); // shown once, not twice
  expect(api.calls.some((c) => c.path === "/requests?page=2")).toBe(true);
});

test("if the next page fails, it says so with Retry", async () => {
  // /code-review on PR #7: a failed page 2 used to look like the end of the list.
  let page2Works = false;
  fakeApi({
    ...health,
    "GET /requests?page=1": () => respond(200, page(1, [row(1, "First")], true)),
    "GET /requests?page=2": () => (page2Works ? respond(200, page(2, [row(2, "Second")])) : respond(500)),
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("First");

  await fireEvent(screen.getByTestId("board"), "onEndReached");
  expect(await screen.findByText("Couldn't load more requests.")).toBeTruthy();

  page2Works = true;
  await fireEvent.press(screen.getByText("Retry"));

  expect(await screen.findByText("Second")).toBeTruthy();
});

test("a background refresh doesn't show the pull-to-refresh spinner", async () => {
  // /code-review on PR #7: refreshing was tied to ANY refetch, so the
  // spinner appeared after a submit without the user pulling.
  //
  // The refetch is held open (a response that never arrives), so the check
  // happens while it's really in progress. Checking right after starting it
  // would pass even without the fix: React hadn't re-rendered yet. (This
  // test's first version did exactly that.)
  let calls = 0;
  const api = fakeApi({
    ...health,
    "GET /requests?page=1": () => (++calls === 1 ? respond(200, page(1, [row(1, "First")])) : new Promise(() => {})),
  });
  const { queryClient } = await renderWithProviders(<BoardScreen />);
  await screen.findByText("First");

  void queryClient.invalidateQueries({ queryKey: ["requests"] }); // what a submit does
  await waitFor(() => expect(api.calls.filter((c) => c.path === "/requests?page=1")).toHaveLength(2));

  expect(screen.getByTestId("board").props.refreshing).toBe(false);
});

test("stops asking when there are no more pages", async () => {
  const api = fakeApi({ ...health, "GET /requests?page=1": () => respond(200, page(1, [row(1, "Only one")], false)) });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("Only one");

  await fireEvent(screen.getByTestId("board"), "onEndReached");

  expect(api.calls.filter((c) => c.path.startsWith("/requests"))).toHaveLength(1);
});

test("says so when there are no requests", async () => {
  fakeApi({ ...health, "GET /requests?page=1": () => respond(200, page(1, [])) });

  await renderWithProviders(<BoardScreen />);

  expect(await screen.findByText("No active requests.")).toBeTruthy();
});

test("shows an error with Retry, and Retry loads the board", async () => {
  let apiIsUp = false;
  fakeApi({
    ...health,
    "GET /requests?page=1": () => (apiIsUp ? respond(200, page(1, [row(1, "Back again")])) : respond(500)),
  });
  await renderWithProviders(<BoardScreen />);
  expect(await screen.findByText("Couldn't load requests.")).toBeTruthy();

  apiIsUp = true;
  await fireEvent.press(screen.getByText("Retry"));

  expect(await screen.findByText("Back again")).toBeTruthy();
});

test("a visitor sees no New request button", async () => {
  fakeApi({ ...health, "GET /requests?page=1": () => respond(200, page(1, [])) });

  await renderWithProviders(<BoardScreen />);
  await screen.findByText("No active requests.");

  expect(screen.queryByText("New request")).toBeNull();
  expect(screen.getByText("Sign in")).toBeTruthy(); // AuthStatus's link instead
});

test("a signed-in user's New request button opens the form", async () => {
  await saveTokens(tokens("access-1"));
  fakeApi({
    ...health,
    "GET /requests?page=1": () => respond(200, page(1, [])),
    "GET /me": () => respond(200, { id: "1", email: "ann@example.com", displayName: "Ann", role: "user", isDemo: false }),
  });
  await renderWithProviders(<BoardScreen />);

  await fireEvent.press(await screen.findByText("New request"));

  expect(router.push).toHaveBeenCalledWith("/requests/new");
});

test("tapping a request opens its page", async () => {
  fakeApi({ ...health, "GET /requests?page=1": () => respond(200, page(1, [row(7, "Dark mode")])) });
  await renderWithProviders(<BoardScreen />);

  await fireEvent.press(await screen.findByText("Dark mode"));

  await waitFor(() =>
    expect(router.push).toHaveBeenCalledWith({ pathname: "/requests/[id]", params: { id: 7 } }),
  );
});

test("the board is cached per user: the next person never sees the last one's votes", async () => {
  // M6, V2a. Ann voted; Bob didn't. Ann signs out and Bob signs in on the
  // same phone: Bob's board must be Bob's.
  //
  // It has to be another USER: a visitor's button says "Sign in to vote"
  // whatever the cache holds, so a user-then-visitor test passes even when
  // the cache is shared. (This test's first version did exactly that.)
  await saveTokens(tokens("access-ann"));
  const users: Record<string, object> = {
    "access-ann": { id: "ann", email: "ann@example.com", displayName: "Ann", role: "user", isDemo: false },
    "access-bob": { id: "bob", email: "bob@example.com", displayName: "Bob", role: "user", isDemo: false },
  };
  fakeApi({
    ...health,
    "GET /requests?page=1": (request) =>
      respond(200, page(1, [row(1, "Dark mode", { hasVoted: request.token === "access-ann" })])),
    "GET /me": (request) => respond(200, users[request.token ?? ""]),
    "POST /auth/login": () => respond(200, tokens("access-bob")),
  });

  // The board, plus a button standing in for the sign-in screen.
  function BoardThenBob() {
    const { signIn } = useAuth();
    return (
      <>
        <BoardScreen />
        <Pressable onPress={() => void signIn("bob@example.com", "correct horse")}>
          <Text>Sign in as Bob</Text>
        </Pressable>
      </>
    );
  }
  await renderWithProviders(<BoardThenBob />);
  expect(await screen.findByLabelText("Remove your vote")).toBeTruthy(); // Ann's vote

  await fireEvent.press(screen.getByText("Sign out"));
  await fireEvent.press(screen.getByText("Sign in as Bob"));

  expect(await screen.findByText(/Signed in as Bob/)).toBeTruthy();
  expect(await screen.findByLabelText("Vote")).toBeTruthy(); // Bob's own: not voted
  expect(screen.queryByLabelText("Remove your vote")).toBeNull();
});

// ---------- M9, P5: empty states say what's empty, and what to do next ----------

test.each([
  ["Open", "open", "No open requests."],
  ["Planned", "planned", "Nothing planned yet."],
  ["In progress", "in_progress", "Nothing in progress."],
  ["Shipped", "shipped", "Nothing shipped yet."],
  ["Declined", "declined", "Nothing declined."],
  ["All", "all", "No requests yet."],
])("an empty %s filter says so in its own words", async (label, status, text) => {
  // Before M9, every filter said "No requests here yet.": an empty
  // "Shipped" read like an empty board.
  fakeApi({
    ...health,
    "GET /requests?page=1": () => respond(200, page(1, [])),
    [`GET /requests?page=1&status=${status}`]: () => respond(200, page(1, [])),
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("No active requests.");

  await fireEvent.press(screen.getByText(label));

  expect(await screen.findByText(text)).toBeTruthy();
});

test("an empty board offers a signed-in user to submit one", async () => {
  await saveTokens(tokens("access-1"));
  fakeApi({
    ...health,
    "GET /me": () => respond(200, { id: "u1", email: "ann@example.com", displayName: "Ann", role: "user", isDemo: false }),
    "GET /requests?page=1": () => respond(200, page(1, [])),
  });
  await renderWithProviders(<BoardScreen />);

  await fireEvent.press(await screen.findByText("Submit a request"));

  expect(router.push).toHaveBeenCalledWith("/requests/new");
  expect(screen.queryByText("Sign in to submit one")).toBeNull();
});

test("an empty board offers a visitor to sign in first", async () => {
  fakeApi({ ...health, "GET /requests?page=1": () => respond(200, page(1, [])) });
  await renderWithProviders(<BoardScreen />);

  await fireEvent.press(await screen.findByText("Sign in to submit one"));

  expect(router.push).toHaveBeenCalledWith("/sign-in");
  expect(screen.queryByText("Submit a request")).toBeNull();
});

test("an empty status filter offers nothing to submit", async () => {
  // A new request is always open, never shipped: "Submit" there would mislead.
  fakeApi({ ...health, "GET /requests?page=1": () => respond(200, page(1, [])), "GET /requests?page=1&status=shipped": () => respond(200, page(1, [])) });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("No active requests.");

  await fireEvent.press(screen.getByText("Shipped"));
  await screen.findByText("Nothing shipped yet.");

  expect(screen.queryByText("Sign in to submit one")).toBeNull();
});

// ---------- M9: a refresh that fails keeps the old list, and says so ----------

test("a failed pull to refresh keeps the rows and says they're from earlier", async () => {
  // Found on the iPhone (P2's check): the spinner stopped, and the old list
  // looked current, with no message.
  let apiIsUp = true;
  fakeApi({
    ...health,
    "GET /requests?page=1": () =>
      apiIsUp ? respond(200, page(1, [row(1, "Dark mode")])) : Promise.reject(new TypeError("Network request failed")),
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("Dark mode");

  apiIsUp = false;
  await act(() => screen.getByTestId("board").props.onRefresh());

  expect(await screen.findByText("Couldn't refresh. Showing what was loaded earlier.")).toBeTruthy();
  expect(screen.getByText("Dark mode")).toBeTruthy(); // still there

  apiIsUp = true;
  await fireEvent.press(screen.getByText("Retry"));
  await waitFor(() => expect(screen.queryByText("Couldn't refresh. Showing what was loaded earlier.")).toBeNull());
});

test("a pull to refresh the API never answers shows the message when the timeout passes", async () => {
  // The iPhone's P2 check: Wi-Fi off, so the request hangs until the
  // 15-second timeout. The message must appear then, on this screen.
  let apiIsUp = true;
  fakeApi({
    ...health,
    "GET /requests?page=1": () => (apiIsUp ? respond(200, page(1, [row(1, "Dark mode")])) : new Promise(() => {})),
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("Dark mode");

  jest.useFakeTimers();
  try {
    apiIsUp = false;
    const pull = act(() => screen.getByTestId("board").props.onRefresh());
    await act(() => jest.advanceTimersByTimeAsync(API_TIMEOUT_MS));
    await pull;

    expect(screen.getByText("Couldn't refresh. Showing what was loaded earlier.")).toBeTruthy();
    expect(screen.getByTestId("board").props.refreshing).toBe(false); // the spinner stopped too
  } finally {
    jest.useRealTimers();
  }
});

test("an empty filter whose refresh failed shows one message, not two", async () => {
  // /code-review on PR #12, finding 4: the header said "Showing what was
  // loaded earlier" above "Couldn't load requests.".
  let apiIsUp = true;
  fakeApi({
    ...health,
    "GET /requests?page=1": () => respond(200, page(1, [])),
    "GET /requests?page=1&status=shipped": () =>
      apiIsUp ? respond(200, page(1, [])) : Promise.reject(new TypeError("Network request failed")),
  });
  await renderWithProviders(<BoardScreen />);
  await screen.findByText("No active requests.");
  await fireEvent.press(screen.getByText("Shipped"));
  await screen.findByText("Nothing shipped yet.");

  apiIsUp = false;
  await act(() => screen.getByTestId("board").props.onRefresh());

  expect(await screen.findByText("Couldn't refresh. Showing what was loaded earlier.")).toBeTruthy();
  expect(screen.getByText("Nothing shipped yet.")).toBeTruthy();
  expect(screen.queryByText("Couldn't load requests.")).toBeNull();
});
