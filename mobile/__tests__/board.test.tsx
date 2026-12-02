// The board (M5, S1–S4 and decision A), with a fake API.

import { fireEvent, screen, waitFor } from "@testing-library/react-native";

import BoardScreen from "@/app/index";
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
  expect(screen.getByText(/2 votes · Ann/)).toBeTruthy();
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

  expect(await screen.findByText("No requests here yet.")).toBeTruthy();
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
  await screen.findByText("No requests here yet.");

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
