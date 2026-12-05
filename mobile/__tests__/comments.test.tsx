// A request's comments and the comment box (M7: C2, C3, C6, C13, decision D),
// on the request's page, with a fake API.

import { act, fireEvent, screen, waitFor } from "@testing-library/react-native";

import RequestScreen from "@/app/requests/[id]";
import { saveTokens } from "@/auth/tokenStore";
import { FORM_SCREEN_TEST_ID } from "@/components/FormScreen";

import { fakeApi, respond, tokens, type FakeRequest } from "../test-utils/fakeApi";
import { reset } from "../test-utils/secureStoreMock";
import { renderWithProviders } from "../test-utils/renderWithProviders";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));
const { setParams, resetRouterMock } = jest.requireMock("expo-router") as typeof import("../test-utils/expoRouterMock");

// expo-crypto's randomUUID, made predictable: "key-1", "key-2", … in the
// order the app asks. So a test can say "the retry sent the SAME key" or
// "the next comment got a NEW one" (C13), which random keys can't show.
jest.mock("expo-crypto", () => ({ randomUUID: jest.fn() }));
const { randomUUID } = jest.requireMock("expo-crypto") as { randomUUID: jest.Mock };

beforeEach(() => {
  reset();
  resetRouterMock();
  let made = 0;
  randomUUID.mockImplementation(() => `key-${++made}`);
  setParams({ id: "7" });
});

const request = {
  id: 7,
  title: "Dark mode",
  description: "Please",
  status: "open",
  voteCount: 1,
  authorName: "Ann",
  createdAt: "2026-11-30T10:00:00Z",
  hasVoted: false,
};

const comment = (id: number, body: string, authorName = "Ann") => ({
  id,
  body,
  authorName,
  createdAt: "2026-12-01T10:00:00Z",
});

const me = (overrides: object = {}) => ({
  id: "u1",
  email: "ann@example.com",
  displayName: "Ann",
  role: "user",
  isDemo: false,
  ...overrides,
});

// The page, signed in as Ann unless `signedIn: false`, with the thread
// `comments` and any extra routes (the POST). Returns the fake API.
async function pageWith(
  routes: Parameters<typeof fakeApi>[0],
  options: { comments?: object[]; signedIn?: boolean; me?: object } = {},
) {
  if (options.signedIn !== false) {
    await saveTokens(tokens("access-1"));
  }
  const api = fakeApi({
    "GET /health": () => respond(200),
    "GET /me": () => respond(200, me(options.me)),
    "GET /requests/7": () => respond(200, request),
    "GET /requests/7/comments": () => respond(200, { items: options.comments ?? [] }),
    ...routes,
  });
  const result = await renderWithProviders(<RequestScreen />);
  await screen.findByText("Dark mode");
  return Object.assign(api, { queryClient: result.queryClient });
}

const posts = (api: { calls: FakeRequest[] }) =>
  api.calls.filter((c) => c.method === "POST" && c.path === "/requests/7/comments");

const sentKeys = (api: { calls: FakeRequest[] }) =>
  posts(api).map((c) => (c.body as { submissionKey: string }).submissionKey);

async function type(text: string) {
  await fireEvent.changeText(screen.getByLabelText("Comment"), text);
}

async function send() {
  await fireEvent.press(screen.getByLabelText("Send comment"));
}

// ---------- C1, C2: the thread ----------

test("the thread shows each comment as text, with its line breaks", async () => {
  // C2: "<b>bold</b>" is shown as those characters, never as bold. React
  // Native's <Text> has no HTML at all, so this guards against someone
  // adding an HTML renderer later.
  await pageWith({}, { comments: [comment(1, "first"), comment(2, "<b>bold</b>\nline two", "Bob")] });

  expect(await screen.findByText("<b>bold</b>\nline two")).toBeTruthy();
  expect(screen.getByText(/^Bob · /)).toBeTruthy();
  // Oldest first, in the order the API gave (C1: the API sorts).
  expect(screen.getAllByTestId(/^comment-/).map((c) => c.props.testID)).toEqual(["comment-1", "comment-2"]);
});

// ---------- C3: who sees the box ----------

test("a visitor sees a sign-in link instead of the box", async () => {
  await pageWith({}, { signedIn: false });

  expect(await screen.findByText("Sign in to comment")).toBeTruthy();
  expect(screen.queryByLabelText("Comment")).toBeNull();
});

test("the demo account sees why it can't comment", async () => {
  // Decision B in the app (the API refuses anyway, C10).
  await pageWith({}, { me: { isDemo: true } });

  expect(await screen.findByText(/The demo account can't comment/)).toBeTruthy();
  expect(screen.queryByLabelText("Comment")).toBeNull();
});

// ---------- C6: sending ----------

test("a sent comment appears at once and the box empties", async () => {
  const api = await pageWith({
    "POST /requests/7/comments": () => respond(201, comment(5, "Nice idea")),
  });

  await type("Nice idea");
  await send();

  expect(await screen.findByText("Nice idea")).toBeTruthy(); // from the server's answer, no refetch
  expect(screen.getByLabelText("Comment").props.value).toBe("");
  expect(posts(api)[0].body).toEqual({ body: "Nice idea", submissionKey: "key-1" });
});

test("an error shows under the box and keeps what was typed", async () => {
  await pageWith({
    "POST /requests/7/comments": () => respond(400, { errors: { body: ["Use at most 2,000 characters."] } }),
  });

  await type("Far too long…");
  await send();

  expect(await screen.findByText("Use at most 2,000 characters.")).toBeTruthy();
  expect(screen.getByLabelText("Comment").props.value).toBe("Far too long…");
});

// ---------- C13: one key per comment ----------

test("a retry after a network failure sends the same key", async () => {
  // The lift case: the first send got no answer (maybe it was saved). The
  // retry must carry the same key, so the server can recognize it (C12).
  let attempts = 0;
  const api = await pageWith({
    "POST /requests/7/comments": () =>
      ++attempts === 1 ? Promise.reject(new TypeError("Network request failed")) : respond(200, comment(5, "Hello")),
  });

  await type("Hello");
  await send();
  expect(await screen.findByText(/Couldn't reach the API/)).toBeTruthy();
  expect(screen.getByLabelText("Comment").props.value).toBe("Hello"); // kept for the retry
  await send();

  expect(await screen.findByText("Hello", { exact: true })).toBeTruthy();
  expect(sentKeys(api)).toEqual(["key-1", "key-1"]);
});

test("the next comment gets a new key", async () => {
  let id = 4;
  const api = await pageWith({
    "POST /requests/7/comments": (r) => respond(201, comment(++id, (r.body as { body: string }).body)),
  });

  await type("+1");
  await send();
  await screen.findByText("+1");
  await type("+1"); // the same words again, on purpose: a second comment
  await send();

  await waitFor(() => expect(screen.getAllByText("+1")).toHaveLength(2));
  expect(sentKeys(api)).toEqual(["key-1", "key-2"]);
});

test("a double tap on Send sends once", async () => {
  let answer!: (r: ReturnType<typeof respond>) => void;
  const held = new Promise<ReturnType<typeof respond>>((resolve) => (answer = resolve));
  const api = await pageWith({ "POST /requests/7/comments": () => held });

  await type("Once");
  try {
    await send();
    await send();
  } finally {
    answer(respond(201, comment(5, "Once"))); // always released, so Jest can finish
  }

  await screen.findByText("Once", { exact: true });
  expect(posts(api)).toHaveLength(1);
});

test("a retry the server recognized isn't shown twice", async () => {
  // The first send WAS saved, and the thread was reloaded meanwhile, so it
  // already shows comment 5. The retry's 200 returns the same comment 5.
  const api = await pageWith(
    { "POST /requests/7/comments": () => respond(200, comment(5, "Hello")) },
    { comments: [comment(5, "Hello")] },
  );

  await type("Hello");
  await send();

  await waitFor(() => expect(posts(api)).toHaveLength(1));
  await waitFor(() => expect(screen.getByLabelText("Comment").props.value).toBe(""));
  expect(screen.getAllByText("Hello", { exact: true })).toHaveLength(1);
});

// ---------- Decision D: 409 ----------

test("a 409 says the earlier version was posted, reloads the thread, keeps the edit and gets a new key", async () => {
  // You sent "Hello", the answer was lost, you edited it, and sent again
  // with the same key. The server kept "Hello" (409). The thread now shows
  // it; your edit stays in the box, and the next Send is a new comment.
  let loads = 0;
  let attempts = 0;
  const api = await pageWith({
    "GET /requests/7/comments": () => respond(200, { items: ++loads === 1 ? [] : [comment(5, "Hello")] }),
    "POST /requests/7/comments": () =>
      ++attempts === 1
        ? respond(409, { detail: "Your earlier version of this comment was already posted." })
        : respond(201, comment(6, "Hello, edited")),
  });

  await type("Hello, edited");
  await send();

  expect(await screen.findByText("Your earlier version of this comment was already posted.")).toBeTruthy();
  expect(await screen.findByText("Hello", { exact: true })).toBeTruthy(); // the thread was reloaded
  expect(screen.getByLabelText("Comment").props.value).toBe("Hello, edited");

  await send();
  expect(await screen.findByText("Hello, edited", { exact: true })).toBeTruthy();
  expect(sentKeys(api)).toEqual(["key-1", "key-2"]);
});

// ---------- An ended session ----------

test("when the session has ended, the box becomes a sign-in link", async () => {
  // As M6's vote button (PR #8, finding 5): 401, and the refresh fails too.
  await pageWith({
    "POST /requests/7/comments": () => respond(401),
    "POST /auth/refresh": () => respond(401),
  });

  await type("Hello");
  await send();

  expect(await screen.findByText("Sign in to comment")).toBeTruthy();
});

// ---------- /code-review on PR #10 ----------
// Each of these failed before its fix.

test("a comment sent while the thread couldn't load still appears", async () => {
  // Finding 1: the thread showed "Couldn't load the comments.", so there was
  // no list to add to. Before the fix, the comment was saved and the box
  // emptied, but nothing appeared until Retry. Now the thread reloads.
  let loads = 0;
  await pageWith({
    "GET /requests/7/comments": () => (++loads === 1 ? respond(500) : respond(200, { items: [comment(5, "Hello")] })),
    "POST /requests/7/comments": () => respond(201, comment(5, "Hello")),
  });
  await screen.findByText("Couldn't load the comments.");

  await type("Hello");
  await send();

  expect(await screen.findByText("Hello", { exact: true })).toBeTruthy();
});

test("a thread reload that started before the save can't remove the new comment", async () => {
  // Finding 1: a reload (here, as a refetch on focus would) was still
  // running when the comment was saved. Before the fix, the comment was
  // added, then the reload landed with the older, empty list and removed it.
  let loads = 0;
  let releaseReload!: (r: ReturnType<typeof respond>) => void;
  const reload = new Promise<ReturnType<typeof respond>>((resolve) => (releaseReload = resolve));
  const { queryClient } = await pageWith({
    "GET /requests/7/comments": () => {
      loads += 1;
      if (loads === 1) return respond(200, { items: [] });
      if (loads === 2) return reload; // started before the save, answers with the old list
      return respond(200, { items: [comment(5, "Hello")] });
    },
    "POST /requests/7/comments": () => respond(201, comment(5, "Hello")),
  });
  await screen.findByText("No comments yet.");

  try {
    void queryClient.invalidateQueries({ queryKey: ["comments", 7] }); // the reload starts
    await waitFor(() => expect(loads).toBe(2));
    await type("Hello");
    await send();
    await screen.findByText("Hello", { exact: true });
  } finally {
    releaseReload(respond(200, { items: [] })); // the old list arrives late
  }

  // Give the late answer every chance to land, then check the comment stayed.
  await waitFor(() => expect(loads).toBeGreaterThanOrEqual(3));
  expect(await screen.findByText("Hello", { exact: true })).toBeTruthy();
  expect(screen.queryByText("No comments yet.")).toBeNull();
});

test("with the API unreachable at startup, the box doesn't offer to sign in", async () => {
  // Finding 3: tokens are saved, but /me couldn't be asked, so you may well
  // be signed in. Before the fix, the box said "Sign in to comment".
  await saveTokens(tokens("access-1"));
  fakeApi({
    "GET /health": () => respond(200),
    "GET /me": () => Promise.reject(new TypeError("Network request failed")),
    "GET /requests/7": () => respond(200, request),
    "GET /requests/7/comments": () => respond(200, { items: [] }),
  });
  await renderWithProviders(<RequestScreen />);
  await screen.findByText("Dark mode");

  expect(await screen.findByText(/Can't reach the API right now/)).toBeTruthy();
  expect(screen.queryByText("Sign in to comment")).toBeNull();
});

// ---------- M9, P5: an empty thread invites the first comment ----------

test.each([
  ["a signed-in user", { signedIn: true }, true],
  ["the demo", { me: { isDemo: true } }, false],
  ["a visitor", { signedIn: false }, false],
] as const)("an empty thread invites %s to start it: %p", async (_who, options, invited) => {
  // Only someone who can post one is invited: the box below tells the demo
  // and a visitor why they can't.
  await pageWith({}, options);
  await screen.findByText("No comments yet.");

  expect(screen.queryByText("Start the conversation below.") !== null).toBe(invited);
});

// ---------- /code-review on PR #12, finding 1 ----------

test("a failed refresh keeps the comments, with a note", async () => {
  // Before the fix, a failed pull to refresh replaced a loaded thread with
  // "Couldn't load the comments.", as the request page did before P2's fix.
  let apiIsUp = true;
  await pageWith({
    "GET /requests/7/comments": () =>
      apiIsUp ? respond(200, { items: [comment(1, "Useful")] }) : Promise.reject(new TypeError("Network request failed")),
  });
  await screen.findByText("Useful");

  apiIsUp = false;
  await act(() => screen.getByTestId(FORM_SCREEN_TEST_ID).props.refreshControl.props.onRefresh());

  expect(await screen.findByText("Couldn't refresh. Showing what was loaded earlier.")).toBeTruthy();
  expect(screen.getByText("Useful")).toBeTruthy();
  expect(screen.queryByText("Couldn't load the comments.")).toBeNull();
});
