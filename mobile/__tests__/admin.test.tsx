// An admin's controls on a request's page (M8: A1, A3–A7, decisions A and E),
// with a fake API.

import { fireEvent, screen, waitFor } from "@testing-library/react-native";
import { Alert } from "react-native";

import RequestScreen from "@/app/requests/[id]";
import { saveTokens } from "@/auth/tokenStore";

import { fakeApi, respond, tokens, type FakeRequest } from "../test-utils/fakeApi";
import { reset } from "../test-utils/secureStoreMock";
import { renderWithProviders } from "../test-utils/renderWithProviders";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));
jest.mock("expo-crypto", () => ({ randomUUID: () => "key-1" }));
const { router, setParams, resetRouterMock } = jest.requireMock("expo-router") as typeof import("../test-utils/expoRouterMock");

// Alert.alert shows the phone's own dialog, which Jest can't tap. This
// stand-in taps the button the test chose ("Delete" or "Cancel") and
// records each dialog's title, so a test can check one was shown at all.
let tap: "Delete" | "Cancel" = "Delete";
const dialogs: string[] = [];
beforeEach(() => {
  reset();
  resetRouterMock();
  setParams({ id: "7" });
  tap = "Delete";
  dialogs.length = 0;
  jest.spyOn(Alert, "alert").mockImplementation((title, _message, buttons) => {
    dialogs.push(title ?? "");
    buttons?.find((b) => b.text === tap)?.onPress?.();
  });
});

afterEach(() => jest.restoreAllMocks());

const request = (overrides: object = {}) => ({
  id: 7,
  title: "Dark mode",
  description: "Please",
  status: "open",
  voteCount: 3,
  authorName: "Ann",
  createdAt: "2026-11-30T10:00:00Z",
  hasVoted: false,
  ...overrides,
});

const comment = (id: number, body: string) => ({ id, body, authorName: "Bob", createdAt: "2026-12-01T10:00:00Z" });

const user = (overrides: object = {}) => ({
  id: "u1",
  email: "ann@example.com",
  displayName: "Ann",
  role: "admin",
  isDemo: false,
  ...overrides,
});

// The page as `who`, with two comments, and any extra routes.
async function pageAs(who: "admin" | "user" | "demo" | "visitor", routes: Parameters<typeof fakeApi>[0] = {}) {
  if (who !== "visitor") {
    await saveTokens(tokens("access-1"));
  }
  const me = who === "admin" ? user() : who === "demo" ? user({ role: "user", isDemo: true }) : user({ role: "user" });
  const api = fakeApi({
    "GET /health": () => respond(200),
    "GET /me": () => respond(200, me),
    "GET /requests/7": () => respond(200, request()),
    "GET /requests/7/comments": () => respond(200, { items: [comment(1, "Spam!"), comment(2, "Useful")] }),
    ...routes,
  });
  const result = await renderWithProviders(<RequestScreen />);
  await screen.findByText("Useful");
  return Object.assign(api, { queryClient: result.queryClient, rerender: result.rerender });
}

const calls = (api: { calls: FakeRequest[] }, method: string, path: string) =>
  api.calls.filter((c) => c.method === method && c.path === path);

// ---------- A1: who sees the controls ----------

test("an admin sees the status control, Delete request, and Delete on each comment", async () => {
  await pageAs("admin");

  expect(await screen.findByLabelText("Set status: Shipped")).toBeTruthy();
  expect(screen.getByLabelText("Delete request")).toBeTruthy();
  expect(screen.getAllByText("Delete")).toHaveLength(2); // one per comment
});

test.each(["user", "demo", "visitor"] as const)("a %s sees no admin controls", async (who) => {
  // The API refuses them anyway (A2): this is a convenience, not the rule.
  await pageAs(who);

  expect(screen.queryByLabelText("Set status: Shipped")).toBeNull();
  expect(screen.queryByLabelText("Delete request")).toBeNull();
  expect(screen.queryByText("Delete")).toBeNull();
});

// ---------- A3: changing a status ----------

test("a status change shows at once, freezes the vote button, and marks the board stale", async () => {
  // Decision A with M6's rule: shipped means voting closed. The page shows
  // the API's answer without another fetch.
  const api = await pageAs("admin", {
    "PATCH /requests/7/status": () => respond(200, request({ status: "shipped" })),
  });
  const board = ["requests", "active", "u1"];
  api.queryClient.setQueryData(board, { pages: [], pageParams: [] });

  await fireEvent.press(screen.getByLabelText("Set status: Shipped"));

  expect(await screen.findByText("Voting closed")).toBeTruthy();
  expect(screen.getByLabelText("Set status: Shipped").props.accessibilityState.checked).toBe(true);
  expect(calls(api, "PATCH", "/requests/7/status")[0].body).toEqual({ status: "shipped" });
  expect(calls(api, "GET", "/requests/7")).toHaveLength(1); // no refetch: the answer was enough
  expect(api.queryClient.getQueryState(board)?.isInvalidated).toBe(true);
});

test("a refused status change shows the API's reason", async () => {
  // E.g. demoted since the page loaded (A9): the API says no.
  await pageAs("admin", {
    "PATCH /requests/7/status": () => respond(403, { detail: "Only admins can change a status." }),
  });

  await fireEvent.press(screen.getByLabelText("Set status: Planned"));

  expect(await screen.findByText("Only admins can change a status.")).toBeTruthy();
});

// ---------- A4, A6: deleting the request ----------

test("Delete request asks first, then deletes and goes back to the board", async () => {
  const api = await pageAs("admin", { "DELETE /requests/7": () => respond(204) });

  await fireEvent.press(screen.getByLabelText("Delete request"));

  await waitFor(() => expect(router.dismissTo).toHaveBeenCalledWith("/"));
  expect(dialogs).toEqual(["Delete this request?"]); // A6: asked first
  expect(calls(api, "DELETE", "/requests/7")).toHaveLength(1);
  // Finding 1 (/code-review on PR #11): the page's queries are marked stale,
  // not removed, so nothing fetches the deleted id while the screen leaves.
  expect(api.queryClient.getQueryState(["comments", 7])?.isInvalidated).toBe(true);
  await api.rerender(<RequestScreen />); // as a re-render during the animation would
  expect(calls(api, "GET", "/requests/7")).toHaveLength(1);
  expect(calls(api, "GET", "/requests/7/comments")).toHaveLength(1);
});

test("Cancel deletes nothing", async () => {
  const api = await pageAs("admin");
  tap = "Cancel";

  await fireEvent.press(screen.getByLabelText("Delete request"));
  await fireEvent.press(screen.getAllByText("Delete")[0]); // a comment's Delete, cancelled too

  expect(dialogs).toHaveLength(2);
  expect(api.calls.some((c) => c.method === "DELETE")).toBe(false);
  expect(router.dismissTo).not.toHaveBeenCalled();
  expect(screen.getByText("Spam!")).toBeTruthy();
});

test("a request another admin already deleted counts as deleted", async () => {
  // Decision E: the second DELETE gets 404. It's gone either way.
  await pageAs("admin", { "DELETE /requests/7": () => respond(404) });

  await fireEvent.press(screen.getByLabelText("Delete request"));

  await waitFor(() => expect(router.dismissTo).toHaveBeenCalledWith("/"));
});

// ---------- Finding 2 (/code-review on PR #11): a reload that lands late ----------

// A GET answered before the change, released only after it: what a refetch
// on focus could do. `release` lets the test answer it when it chooses.
function held() {
  let release!: (r: ReturnType<typeof respond>) => void;
  const promise = new Promise<ReturnType<typeof respond>>((resolve) => (release = resolve));
  return { promise, release };
}

test("a thread reload from before a delete can't bring the comment back", async () => {
  const late = held();
  let loads = 0;
  const api = await pageAs("admin", {
    "GET /requests/7/comments": () => {
      loads += 1;
      if (loads === 1) return respond(200, { items: [comment(1, "Spam!"), comment(2, "Useful")] });
      if (loads === 2) return late.promise; // started before the delete
      return respond(200, { items: [comment(2, "Useful")] });
    },
    "DELETE /comments/1": () => respond(204),
  });

  try {
    void api.queryClient.invalidateQueries({ queryKey: ["comments", 7] }); // the reload starts
    await waitFor(() => expect(loads).toBe(2));
    await fireEvent.press(screen.getAllByText("Delete")[0]);
    await waitFor(() => expect(screen.queryByText("Spam!")).toBeNull());
  } finally {
    late.release(respond(200, { items: [comment(1, "Spam!"), comment(2, "Useful")] })); // the old list
  }

  await waitFor(() => expect(loads).toBeGreaterThanOrEqual(3)); // reloaded after the delete
  expect(screen.queryByText("Spam!")).toBeNull();
  expect(screen.getByText("Useful")).toBeTruthy();
});

test("a page reload from before a status change can't bring the old status back", async () => {
  const late = held();
  let loads = 0;
  const api = await pageAs("admin", {
    "GET /requests/7": () => {
      loads += 1;
      return loads === 1 ? respond(200, request()) : late.promise;
    },
    "PATCH /requests/7/status": () => respond(200, request({ status: "shipped" })),
  });

  try {
    void api.queryClient.invalidateQueries({ queryKey: ["request", 7] }); // the reload starts
    await waitFor(() => expect(loads).toBe(2));
    await fireEvent.press(screen.getByLabelText("Set status: Shipped"));
    await screen.findByText("Voting closed");
  } finally {
    late.release(respond(200, request())); // still "open" in this old answer
  }

  await new Promise((resolve) => setTimeout(resolve, 50)); // let a late answer land, if it could
  expect(screen.getByLabelText("Set status: Shipped").props.accessibilityState.checked).toBe(true);
  expect(screen.getByText("Voting closed")).toBeTruthy();
});

// ---------- A5: deleting a comment ----------

test("deleting a comment removes only that comment", async () => {
  const api = await pageAs("admin", { "DELETE /comments/1": () => respond(204) });

  await fireEvent.press(screen.getAllByText("Delete")[0]); // "Spam!", the first comment

  await waitFor(() => expect(screen.queryByText("Spam!")).toBeNull());
  expect(screen.getByText("Useful")).toBeTruthy();
  expect(dialogs).toEqual(["Delete this comment?"]);
  expect(calls(api, "DELETE", "/comments/1")).toHaveLength(1);
});

test("a comment already deleted by another admin just leaves the thread", async () => {
  // Decision E again: 404 is treated as done, with no error shown.
  await pageAs("admin", { "DELETE /comments/1": () => respond(404) });

  await fireEvent.press(screen.getAllByText("Delete")[0]);

  await waitFor(() => expect(screen.queryByText("Spam!")).toBeNull());
  expect(screen.queryByText("Already deleted.")).toBeNull();
});
