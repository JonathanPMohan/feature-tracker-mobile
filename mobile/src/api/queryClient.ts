// The app's TanStack Query cache and its settings (M5; retries, M9).
// _layout.tsx makes the one the app uses; tests can make one too, to test
// with the app's real settings rather than the test helper's.

import { QueryClient } from "@tanstack/react-query";

import { ApiError } from "@/api/requests";

/**
 * Should a failed load be tried again by itself? (M9, the P2 check on the
 * iPhone.) TanStack Query's default is 3 more tries. With P2's 15-second
 * timeout, an unreachable API meant about a minute of spinner before any
 * message. So:
 *   - the API answered 5xx: one more try (a hiccup may pass);
 *   - anything else: no. A 4xx won't change by asking again, and "couldn't
 *     reach the API" (no network, the timeout) already shows Retry, and
 *     pull to refresh: the person decides when to try again.
 */
export function shouldRetry(failureCount: number, error: unknown): boolean {
  return error instanceof ApiError && error.status >= 500 && failureCount < 1;
}

export function makeQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        // Data counts as fresh for 30 seconds: going back to the board
        // doesn't refetch it every time. Pull to refresh always does.
        staleTime: 30_000,
        retry: shouldRetry,
      },
    },
  });
}
