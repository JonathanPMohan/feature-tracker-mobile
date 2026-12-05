// Every call from the app to the API goes through apiFetch (M3, rule U19).
//
// It does what a browser and a cookie did for you in Next.js:
//   1. adds the base URL and `Authorization: Bearer <access token>`
//   2. if the API answers 401 (the access token expired after its hour),
//      swaps the refresh token for new tokens ONCE, and retries the request
//   3. if the refresh fails too, the session is over: the tokens are
//      deleted and SignedOutError is thrown, so the app can sign you out
//      with a message
//   4. (M9, P2) gives up after API_TIMEOUT_MS, as a browser never did for
//      you either: iOS would otherwise wait about a minute

import { getApiUrl } from "@/api/config";
import { clearTokens, loadTokens, saveTokens, type Tokens } from "@/auth/tokenStore";

/** Thrown when the session has ended and the user must sign in again. */
export class SignedOutError extends Error {
  constructor() {
    super("Your session has ended. Please sign in again.");
    this.name = "SignedOutError";
  }
}

/** Thrown when EXPO_PUBLIC_API_URL isn't set (M2, B15). */
export class ApiNotConfiguredError extends Error {
  constructor() {
    super("API address not set: add EXPO_PUBLIC_API_URL to mobile/.env.local");
    this.name = "ApiNotConfiguredError";
  }
}

const NETWORK_ERROR = "Couldn't reach the API. Check that it's running and that your phone is on the same Wi-Fi.";

/** How long any call to the API may take before it gives up (M9, P2, decision C). */
export const API_TIMEOUT_MS = 15_000;

/**
 * Thrown when the API didn't answer within API_TIMEOUT_MS. Shown like any
 * other "couldn't reach the API" (describeFetchError). The server may still
 * have done it: votes and comments are safe to retry (V4, M7's submission
 * key); submitting a request isn't (the README's known limitations).
 */
export class ApiTimeoutError extends Error {
  constructor() {
    super(NETWORK_ERROR);
    this.name = "ApiTimeoutError";
  }
}

/**
 * fetch, but it gives up after API_TIMEOUT_MS. A race between the fetch and
 * a timer, rather than only an abort signal, so it holds whatever fetch
 * does with the signal. The abort still tells a real fetch to stop. A
 * signal the caller passes still cancels it too.
 */
async function fetchWithTimeout(url: string, init: RequestInit): Promise<Response> {
  const controller = new AbortController();
  const callerSignal = init.signal;
  const abort = () => controller.abort();
  if (callerSignal?.aborted) {
    controller.abort();
  } else {
    callerSignal?.addEventListener("abort", abort, { once: true });
  }

  let timer: ReturnType<typeof setTimeout> | undefined;
  const timeout = new Promise<never>((_, reject) => {
    timer = setTimeout(() => {
      controller.abort();
      reject(new ApiTimeoutError());
    }, API_TIMEOUT_MS);
    // In Jest (Node), a pending timer would keep the test run alive after the
    // last test; unref lets it end. React Native's timers have no unref.
    (timer as { unref?: () => void }).unref?.();
  });

  try {
    return await Promise.race([fetch(url, { ...init, signal: controller.signal }), timeout]);
  } finally {
    clearTimeout(timer);
    callerSignal?.removeEventListener("abort", abort); // PR #12, finding 5
  }
}

/**
 * The message for an error thrown before the API answered: no address
 * configured, or no network. Shared by sign-in (M3) and submit (M5).
 */
export function describeFetchError(error: unknown): string {
  return error instanceof ApiNotConfiguredError ? error.message : NETWORK_ERROR;
}

function baseUrl(): string {
  const url = getApiUrl();
  if (url === null) {
    throw new ApiNotConfiguredError();
  }
  return url;
}

function withJsonAndToken(init: RequestInit, accessToken: string | undefined): RequestInit {
  const headers = new Headers(init.headers);
  if (init.body !== undefined && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }
  if (accessToken) {
    headers.set("Authorization", `Bearer ${accessToken}`);
  }
  return { ...init, headers };
}

// If two requests hit a 401 at the same moment, they share one refresh
// instead of each spending the refresh token. `null` when none is running.
let refreshInFlight: Promise<Tokens | null> | null = null;

async function refresh(refreshToken: string): Promise<Tokens | null> {
  refreshInFlight ??= (async () => {
    try {
      const response = await fetchWithTimeout(`${baseUrl()}/auth/refresh`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ refreshToken }),
      });
      if (!response.ok) {
        return null;
      }
      const tokens = (await response.json()) as Tokens;
      await saveTokens(tokens);
      return tokens;
    } finally {
      refreshInFlight = null;
    }
  })();
  return refreshInFlight;
}

export type ApiFetchOptions = {
  /**
   * For the /auth/* endpoints (sign in, sign up, demo): send no token and
   * never refresh. A 401 from /auth/login means "wrong email or password",
   * not "your session expired", so treating it like an expired session
   * would spend a refresh and could show the wrong message
   * (/code-review on PR #5).
   */
  anonymous?: boolean;
};

/**
 * fetch for our API: `path` like "/me". Adds the token if signed in, and
 * handles one refresh on a 401. Returns the Response, as fetch does.
 */
export async function apiFetch(
  path: string,
  init: RequestInit = {},
  { anonymous = false }: ApiFetchOptions = {},
): Promise<Response> {
  const tokens = anonymous ? null : await loadTokens();
  const response = await fetchWithTimeout(`${baseUrl()}${path}`, withJsonAndToken(init, tokens?.accessToken));

  // Not a 401, or a visitor (nothing to refresh): hand the answer back.
  if (response.status !== 401 || tokens === null) {
    return response;
  }

  // The access token was refused. Try ONE refresh, then retry once.
  const fresh = await refresh(tokens.refreshToken);
  if (fresh === null) {
    await clearTokens();
    throw new SignedOutError();
  }
  return fetchWithTimeout(`${baseUrl()}${path}`, withJsonAndToken(init, fresh.accessToken));
}

/**
 * Field errors from a 400 ValidationProblem ({ errors: { email: [...] } }),
 * flattened to the first message per field, for showing under each input.
 */
export async function readFieldErrors(response: Response): Promise<Record<string, string>> {
  try {
    const body = (await response.json()) as { errors?: Record<string, string[]> };
    return Object.fromEntries(
      Object.entries(body.errors ?? {}).map(([field, messages]) => [field, messages[0] ?? ""]),
    );
  } catch {
    return {};
  }
}

/** The `detail` message of a Problem response, or a fallback. */
export async function readProblemDetail(response: Response, fallback: string): Promise<string> {
  try {
    const body = (await response.json()) as { detail?: string };
    return body.detail ?? fallback;
  } catch {
    return fallback;
  }
}
