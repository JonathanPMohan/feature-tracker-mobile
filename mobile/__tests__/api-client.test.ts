// apiFetch: the token header, and the refresh-once-then-retry flow (U19).

import { API_TIMEOUT_MS, ApiTimeoutError, apiFetch, describeFetchError, SignedOutError } from "@/api/client";
import { saveTokens } from "@/auth/tokenStore";

import { fakeApi, respond, tokens } from "../test-utils/fakeApi";
import { reset, storedItems } from "../test-utils/secureStoreMock";

// Replace the Keychain module with the in-memory one for this file.
jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));

beforeEach(() => reset());

const savedTokens = () => JSON.parse(storedItems()["auth.tokens"] ?? "null");

test("sends the access token as a Bearer header", async () => {
  await saveTokens(tokens("access-1"));
  const api = fakeApi({ "GET /me": () => respond(200, { id: "1" }) });

  const response = await apiFetch("/me");

  expect(response.status).toBe(200);
  expect(api.calls[0].token).toBe("access-1");
});

test("a visitor's request has no token, and a 401 is just returned", async () => {
  // No saved tokens: nothing to refresh, so no refresh is attempted.
  const api = fakeApi({ "GET /me": () => respond(401) });

  const response = await apiFetch("/me");

  expect(response.status).toBe(401);
  expect(api.calls).toHaveLength(1);
  expect(api.calls[0].token).toBeUndefined();
});

test("on a 401, it refreshes once, saves the new tokens and retries", async () => {
  await saveTokens(tokens("expired"));
  const api = fakeApi({
    // The old access token is refused; the new one works.
    "GET /me": (request) => (request.token === "fresh" ? respond(200, { id: "1" }) : respond(401)),
    "POST /auth/refresh": () => respond(200, tokens("fresh")),
  });

  const response = await apiFetch("/me");

  expect(response.status).toBe(200);
  // The order of calls tells the story: refused, refresh, retry.
  expect(api.calls.map((c) => `${c.method} ${c.path} ${c.token ?? "-"}`)).toEqual([
    "GET /me expired",
    "POST /auth/refresh -",
    "GET /me fresh",
  ]);
  // The refresh sent the saved refresh token...
  expect(api.calls[1].body).toEqual({ refreshToken: "refresh-for-expired" });
  // ...and the new pair replaced the old one on the phone.
  expect(savedTokens().accessToken).toBe("fresh");
});

test("if the refresh fails too, the tokens are deleted and it signs out", async () => {
  await saveTokens(tokens("expired"));
  fakeApi({
    "GET /me": () => respond(401),
    "POST /auth/refresh": () => respond(401), // refresh token expired too (after 14 days)
  });

  await expect(apiFetch("/me")).rejects.toBeInstanceOf(SignedOutError);
  expect(storedItems()).toEqual({}); // nothing left on the phone
});

test("it refreshes only once, even if the retry is refused again", async () => {
  // No loop: one refresh per request, at most.
  await saveTokens(tokens("expired"));
  const api = fakeApi({
    "GET /me": () => respond(401),
    "POST /auth/refresh": () => respond(200, tokens("also-refused")),
  });

  const response = await apiFetch("/me");

  expect(response.status).toBe(401);
  expect(api.calls.filter((c) => c.path === "/auth/refresh")).toHaveLength(1);
});

test("two requests that both hit a 401 share one refresh", async () => {
  await saveTokens(tokens("expired"));
  const api = fakeApi({
    "GET /me": (request) => (request.token === "fresh" ? respond(200) : respond(401)),
    "POST /auth/refresh": () => respond(200, tokens("fresh")),
  });

  await Promise.all([apiFetch("/me"), apiFetch("/me")]);

  expect(api.calls.filter((c) => c.path === "/auth/refresh")).toHaveLength(1);
});

// ---------- M9, P2: no call waits forever ----------

test("a call the API never answers gives up after the timeout, as unreachable", async () => {
  // iOS would wait about a minute when the phone can't route to the API
  // (on cellular, or the Mac asleep). Fake timers skip the 15 seconds.
  jest.useFakeTimers();
  try {
    fakeApi({ "GET /requests": () => new Promise(() => {}) }); // never answers

    const call = apiFetch("/requests");
    const settled = expect(call).rejects.toBeInstanceOf(ApiTimeoutError);
    await jest.advanceTimersByTimeAsync(API_TIMEOUT_MS);
    await settled;

    const error = await call.catch((e: unknown) => e);
    expect(describeFetchError(error)).toMatch(/Couldn't reach the API/); // the same message as no network
  } finally {
    jest.useRealTimers();
  }
});

test("a call answered in time isn't cut off, and tells fetch it may stop", async () => {
  jest.useFakeTimers();
  try {
    const api = fakeApi({ "GET /requests": () => respond(200, { items: [] }) });

    const response = await apiFetch("/requests");
    await jest.advanceTimersByTimeAsync(API_TIMEOUT_MS * 2); // the timer was cleared: nothing happens

    expect(response.status).toBe(200);
    const init = api.fetchMock.mock.calls[0][1] as RequestInit;
    expect(init.signal).toBeInstanceOf(AbortSignal); // a real fetch is told to stop on timeout
    expect(init.signal?.aborted).toBe(false);
  } finally {
    jest.useRealTimers();
  }
});

test("a caller's abort still reaches fetch", async () => {
  // TanStack Query cancels a query (cancelQueries) through a signal.
  const api = fakeApi({ "GET /requests": () => new Promise(() => {}) });
  const caller = new AbortController();

  void apiFetch("/requests", { signal: caller.signal }).catch(() => {});
  await Promise.resolve(); // let apiFetch reach fetch
  await new Promise((resolve) => setTimeout(resolve, 0));
  caller.abort();

  const init = api.fetchMock.mock.calls[0][1] as RequestInit;
  expect(init.signal?.aborted).toBe(true);
});

// ---------- /code-review on PR #12, finding 5 ----------

test("once a call settles, it stops listening to the caller's signal", async () => {
  // A long-lived signal would otherwise collect one listener per call.
  fakeApi({ "GET /requests": () => respond(200, {}) });
  const caller = new AbortController();
  const remove = jest.spyOn(caller.signal, "removeEventListener");

  await apiFetch("/requests", { signal: caller.signal });

  expect(remove).toHaveBeenCalledWith("abort", expect.any(Function));
});
