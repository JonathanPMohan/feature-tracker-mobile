// Renders a screen inside the same providers the app's root layout has
// (TanStack Query, then auth), with settings suited to tests.

import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render } from "@testing-library/react-native";
import type { ReactElement } from "react";

import { AuthProvider } from "@/auth/AuthContext";

// `options.queryClient`: a test of the app's own query settings
// (api/queryClient.ts) passes the app's client instead.
export async function renderWithProviders(ui: ReactElement, options: { queryClient?: QueryClient } = {}) {
  const queryClient = options.queryClient ?? new QueryClient({
    defaultOptions: {
      queries: {
        retry: false, // a failed request fails at once, instead of retrying 3 times with delays
        gcTime: Infinity, // no cleanup timers left running after a test ends
      },
      // Mutations (M6's vote button) have their own cleanup timer: 5 minutes
      // after each one finishes. Left on, it kept Jest running long after the
      // last test. Infinity means no timer at all.
      mutations: { gcTime: Infinity },
    },
  });

  const wrap = (screen: ReactElement) => (
    <QueryClientProvider client={queryClient}>
      <AuthProvider>{screen}</AuthProvider>
    </QueryClientProvider>
  );
  const result = await render(wrap(ui));

  // The client too, so a test can check what was invalidated. `rerender`
  // keeps the providers (and their state): RNTL's own would drop them.
  return { ...result, rerender: (next: ReactElement) => result.rerender(wrap(next)), queryClient };
}
