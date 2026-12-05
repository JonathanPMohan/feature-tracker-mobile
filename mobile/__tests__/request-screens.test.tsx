// A request's page and the submit form (M5, S5, S7–S11).

import { act, fireEvent, screen, waitFor } from "@testing-library/react-native";

import RequestScreen from "@/app/requests/[id]";
import NewRequestScreen from "@/app/requests/new";
import { saveTokens } from "@/auth/tokenStore";
import { FORM_SCREEN_TEST_ID } from "@/components/FormScreen";

import { fakeApi, respond, tokens } from "../test-utils/fakeApi";
import { reset } from "../test-utils/secureStoreMock";
import { renderWithProviders } from "../test-utils/renderWithProviders";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));
const { router, setParams, resetRouterMock } = jest.requireMock("expo-router") as typeof import("../test-utils/expoRouterMock");

beforeEach(() => {
  reset();
  resetRouterMock();
});

const me = { "GET /me": () => respond(200, { id: "1", email: "ann@example.com", displayName: "Ann", role: "user", isDemo: false }) };

describe("a request's page", () => {
  test("shows the request, with its description's line breaks", async () => {
    setParams({ id: "7" }); // as if opened at /requests/7
    fakeApi({
      "GET /requests/7": () =>
        respond(200, {
          id: 7,
          title: "Dark mode",
          description: "Line one\nLine two",
          status: "in_progress",
          voteCount: 1,
          authorName: "Ann",
          createdAt: "2026-11-30T10:00:00Z",
          hasVoted: false,
        }),
      "GET /requests/7/comments": () => respond(200, { items: [] }), // M7: the page shows the thread too
    });

    await renderWithProviders(<RequestScreen />);

    expect(await screen.findByText("Dark mode")).toBeTruthy();
    expect(await screen.findByText("No comments yet.")).toBeTruthy();
    expect(screen.getByText("Line one\nLine two")).toBeTruthy();
    expect(screen.getByText("In progress")).toBeTruthy();
    expect(screen.getByText("1 vote")).toBeTruthy();
    expect(screen.getByText(/by Ann/)).toBeTruthy();
  });

  test("a request that doesn't exist says so, and leads back to the board", async () => {
    // M9, P6: an admin may have deleted it since the board loaded.
    setParams({ id: "999" });
    fakeApi({ "GET /requests/999": () => respond(404) });

    await renderWithProviders(<RequestScreen />);

    expect(await screen.findByText("This request doesn't exist.")).toBeTruthy();
    expect(screen.getByText("It may have been deleted.")).toBeTruthy();
    await fireEvent.press(screen.getByText("Back to the board"));
    expect(router.dismissTo).toHaveBeenCalledWith("/");
  });

  test("pulling down refreshes the request and its comments", async () => {
    // M9, P4: e.g. an admin changed the status, or someone commented.
    setParams({ id: "7" });
    let version = 0;
    const api = fakeApi({
      "GET /requests/7": () =>
        respond(200, {
          id: 7,
          title: "Dark mode",
          description: "Please",
          status: version === 0 ? "open" : "planned",
          voteCount: 1,
          authorName: "Ann",
          createdAt: "2026-11-30T10:00:00Z",
          hasVoted: false,
        }),
      "GET /requests/7/comments": () =>
        respond(200, { items: version === 0 ? [] : [{ id: 1, body: "New one", authorName: "Bob", createdAt: "2026-12-01T10:00:00Z" }] }),
    });
    await renderWithProviders(<RequestScreen />);
    await screen.findByText("No comments yet.");

    version = 1;
    const refreshControl = screen.getByTestId(FORM_SCREEN_TEST_ID).props.refreshControl;
    await act(() => refreshControl.props.onRefresh());

    expect(await screen.findByText("Planned")).toBeTruthy();
    expect(screen.getByText("New one")).toBeTruthy();
    expect(api.calls.filter((c) => c.path === "/requests/7")).toHaveLength(2);
    expect(api.calls.filter((c) => c.path === "/requests/7/comments")).toHaveLength(2);
  });

  test("a failed pull to refresh keeps the page and says it's from earlier", async () => {
    // M9 (P2's check on the iPhone). Before, the whole page was replaced by
    // "Couldn't load this request." even though it had loaded.
    setParams({ id: "7" });
    let apiIsUp = true;
    fakeApi({
      "GET /requests/7": () =>
        apiIsUp
          ? respond(200, {
              id: 7,
              title: "Dark mode",
              description: "Please",
              status: "open",
              voteCount: 1,
              authorName: "Ann",
              createdAt: "2026-11-30T10:00:00Z",
              hasVoted: false,
            })
          : Promise.reject(new TypeError("Network request failed")),
      "GET /requests/7/comments": () => respond(200, { items: [] }),
    });
    await renderWithProviders(<RequestScreen />);
    await screen.findByText("Dark mode");

    apiIsUp = false;
    await act(() => screen.getByTestId(FORM_SCREEN_TEST_ID).props.refreshControl.props.onRefresh());

    expect(await screen.findByText("Couldn't refresh. Showing what was loaded earlier.")).toBeTruthy();
    expect(screen.getByText("Dark mode")).toBeTruthy();
    expect(screen.queryByText("Couldn't load this request.")).toBeNull();
  });

  test("the refresh note's Retry refreshes the comments too, as the pull did", async () => {
    // /code-review on PR #12, finding 2: Retry used to refetch only the request.
    setParams({ id: "7" });
    let apiIsUp = true;
    const down = () => Promise.reject(new TypeError("Network request failed"));
    const api = fakeApi({
      "GET /requests/7": () =>
        apiIsUp
          ? respond(200, {
              id: 7,
              title: "Dark mode",
              description: "Please",
              status: "open",
              voteCount: 1,
              authorName: "Ann",
              createdAt: "2026-11-30T10:00:00Z",
              hasVoted: false,
            })
          : down(),
      "GET /requests/7/comments": () => (apiIsUp ? respond(200, { items: [] }) : down()),
    });
    await renderWithProviders(<RequestScreen />);
    await screen.findByText("Dark mode");
    apiIsUp = false;
    await act(() => screen.getByTestId(FORM_SCREEN_TEST_ID).props.refreshControl.props.onRefresh());
    await screen.findAllByText("Couldn't refresh. Showing what was loaded earlier.");
    const before = (path: string) => api.calls.filter((c) => c.path === path).length;
    const [requestCalls, commentCalls] = [before("/requests/7"), before("/requests/7/comments")];

    apiIsUp = true;
    await fireEvent.press(screen.getAllByText("Retry")[0]); // the page's note, at the top

    await waitFor(() => expect(before("/requests/7/comments")).toBe(commentCalls + 1));
    expect(before("/requests/7")).toBe(requestCalls + 1);
    await waitFor(() => expect(screen.queryByText("Couldn't refresh. Showing what was loaded earlier.")).toBeNull());
  });

  test("an id that can't be one never asks the API", async () => {
    setParams({ id: "abc" });
    const api = fakeApi({});

    await renderWithProviders(<RequestScreen />);

    expect(screen.getByText("This request doesn't exist.")).toBeTruthy();
    expect(api.calls).toHaveLength(0);
  });
});

describe("the submit form", () => {
  test("a visitor is offered sign-in instead of a form", async () => {
    // S7 in the app. The API refuses a visitor anyway; this is a convenience.
    fakeApi({});

    await renderWithProviders(<NewRequestScreen />);

    expect(await screen.findByText("Sign in to submit a request.")).toBeTruthy();
    expect(screen.queryByLabelText("Title")).toBeNull();
  });

  // Signs in (tokens in the fake Keychain, /me answering), then shows the form.
  async function openFormSignedIn(routes: Parameters<typeof fakeApi>[0]) {
    await saveTokens(tokens("access-1"));
    const api = fakeApi({ ...me, ...routes });
    const rendered = await renderWithProviders(<NewRequestScreen />);
    await screen.findByLabelText("Title");
    return { api, ...rendered };
  }

  test("field errors show under their fields, and what was typed stays", async () => {
    // S9.
    await openFormSignedIn({
      "POST /requests": () => respond(400, { errors: { title: ["Enter a title."], description: ["Describe the request."] } }),
    });

    await fireEvent.changeText(screen.getByLabelText("Description"), "   ");
    await fireEvent.press(screen.getByText("Submit"));

    expect(await screen.findByText("Enter a title.")).toBeTruthy();
    expect(screen.getByText("Describe the request.")).toBeTruthy();
    expect(screen.getByLabelText("Description").props.value).toBe("   ");
    expect(router.replace).not.toHaveBeenCalled();
  });

  test("submitting refreshes the board and opens the new request", async () => {
    // S11: the board must not show a stale list.
    const { api, queryClient } = await openFormSignedIn({ "POST /requests": () => respond(201, { id: 42 }) });
    const invalidate = jest.spyOn(queryClient, "invalidateQueries");

    await fireEvent.changeText(screen.getByLabelText("Title"), "Dark mode");
    await fireEvent.changeText(screen.getByLabelText("Description"), "Please.");
    await fireEvent.press(screen.getByText("Submit"));

    await waitFor(() => expect(router.replace).toHaveBeenCalledWith({ pathname: "/requests/[id]", params: { id: 42 } }));
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ["requests"] });
    expect(api.calls.find((c) => c.path === "/requests")?.body).toEqual({ title: "Dark mode", description: "Please." });
  });

  test("after a successful submit, a second tap sends nothing", async () => {
    // /code-review on PR #7: the button came back while the board refreshed,
    // and a second tap created a duplicate request.
    const { api } = await openFormSignedIn({ "POST /requests": () => respond(201, { id: 42 }) });
    await fireEvent.changeText(screen.getByLabelText("Title"), "Dark mode");
    await fireEvent.changeText(screen.getByLabelText("Description"), "Please.");

    await fireEvent.press(screen.getByText("Submit"));
    await waitFor(() => expect(router.replace).toHaveBeenCalled());
    // The screen is still showing (the stand-in router doesn't navigate),
    // so the button can be tapped again, if it's enabled.
    await fireEvent.press(screen.getByRole("button"));

    expect(api.calls.filter((c) => c.method === "POST" && c.path === "/requests")).toHaveLength(1);
  });

  test("with no network, it says so and the button works again", async () => {
    // /code-review on PR #7: the button spun forever with no message.
    await openFormSignedIn({
      "POST /requests": () => {
        throw new TypeError("Network request failed");
      },
    });
    await fireEvent.changeText(screen.getByLabelText("Title"), "Dark mode");

    await fireEvent.press(screen.getByText("Submit"));

    expect(await screen.findByText(/Couldn't reach the API/)).toBeTruthy();
    expect(screen.getByText("Submit")).toBeTruthy(); // the label is back: not spinning
  });

  test("if the session ended, it offers sign-in", async () => {
    // The refresh failed too (M3's U19): the right message, not "no network".
    await openFormSignedIn({
      "POST /requests": () => respond(401),
      "POST /auth/refresh": () => respond(401),
    });
    await fireEvent.changeText(screen.getByLabelText("Title"), "Dark mode");

    await fireEvent.press(screen.getByText("Submit"));

    expect(await screen.findByText("Sign in to submit a request.")).toBeTruthy();
  });

  test("the rate limit's message is shown", async () => {
    // S12: the API's "Try again in N minutes."
    await openFormSignedIn({ "POST /requests": () => respond(429, { detail: "Try again in 42 minutes." }) });

    await fireEvent.changeText(screen.getByLabelText("Title"), "Dark mode");
    await fireEvent.press(screen.getByText("Submit"));

    expect(await screen.findByText("Try again in 42 minutes.")).toBeTruthy();
  });
});

test("cancelling a request page's query really stops its fetch", async () => {
  // /code-review on PR #12, finding 5: the query functions now pass
  // TanStack Query's signal on, so cancelQueries (M8's deletes and status
  // change) aborts the HTTP request instead of letting it run to the timeout.
  setParams({ id: "7" });
  const api = fakeApi({
    "GET /requests/7": () => new Promise(() => {}), // still waiting
  });
  const { queryClient } = await renderWithProviders(<RequestScreen />);
  await waitFor(() => expect(api.calls).toHaveLength(1));

  await act(() => queryClient.cancelQueries({ queryKey: ["request", 7] }));

  const init = api.fetchMock.mock.calls[0][1] as RequestInit;
  expect(init.signal?.aborted).toBe(true);
});
