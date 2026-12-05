// The app's query settings (api/queryClient.ts), M9: when a failed load is
// tried again by itself.
//
// Found on the iPhone in M9's P2 check: TanStack Query's default is 3 more
// tries, and with the 15-second timeout an unreachable API meant about a
// minute of spinner. The other screen tests never saw it: their helper
// turns retries off. These use the app's real client.

import { screen, waitFor } from "@testing-library/react-native";

import { ApiTimeoutError } from "@/api/client";
import { makeQueryClient, shouldRetry } from "@/api/queryClient";
import { ApiError } from "@/api/requests";
import BoardScreen from "@/app/index";

import { fakeApi, respond } from "../test-utils/fakeApi";
import { reset } from "../test-utils/secureStoreMock";
import { renderWithProviders } from "../test-utils/renderWithProviders";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));

beforeEach(() => reset());

test.each([
  ["the timeout", new ApiTimeoutError(), false],
  ["no network", new TypeError("Network request failed"), false],
  ["a 404", new ApiError(404), false],
  ["a 500, the first time", new ApiError(500), true],
])("after %s, try again by itself: %p", (_what, error, retries) => {
  expect(shouldRetry(0, error)).toBe(retries);
});

test("a 500 is tried again only once", () => {
  expect(shouldRetry(1, new ApiError(500))).toBe(false);
});

// The app's client, minus its 5-minute cache cleanup timer, which would
// keep Jest running after the last test.
function appClient() {
  const client = makeQueryClient();
  client.setDefaultOptions({ queries: { ...client.getDefaultOptions().queries, gcTime: Infinity } });
  return client;
}

test("with the app's settings, an unreachable API is asked once, and says so at once", async () => {
  const api = fakeApi({
    "GET /health": () => respond(200),
    "GET /requests?page=1": () => Promise.reject(new TypeError("Network request failed")),
  });

  await renderWithProviders(<BoardScreen />, { queryClient: appClient() });

  expect(await screen.findByText("Couldn't load requests.")).toBeTruthy();
  expect(api.calls.filter((c) => c.path === "/requests?page=1")).toHaveLength(1); // no retries
});

test("with the app's settings, a 500 is tried once more", async () => {
  let calls = 0;
  fakeApi({
    "GET /health": () => respond(200),
    "GET /requests?page=1": () => (++calls === 1 ? respond(500) : respond(200, { items: [], page: 1, hasMore: false })),
  });

  await renderWithProviders(<BoardScreen />, { queryClient: appClient() });

  // TanStack waits a second before the retry.
  await waitFor(() => expect(screen.getByText("No active requests.")).toBeTruthy(), { timeout: 4000 });
  expect(calls).toBe(2);
});
