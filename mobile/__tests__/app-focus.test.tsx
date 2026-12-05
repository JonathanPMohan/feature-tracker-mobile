// M9, P3: coming back to the app refetches what's stale.
//
// A browser tells TanStack Query when its tab regains focus; a phone app
// has no window, so useAppFocus passes on React Native's AppState instead.
// These tests stand in for iOS: they call the AppState listener with
// "background", then "active", as switching apps would.

import { focusManager, QueryClient, QueryClientProvider, useQuery } from "@tanstack/react-query";
import { act, render, screen } from "@testing-library/react-native";
import { AppState, Text, type AppStateStatus } from "react-native";

import { useAppFocus } from "@/auth/useAppFocus";

let appStateListener: ((status: AppStateStatus) => void) | undefined;

beforeEach(() => {
  jest.spyOn(AppState, "addEventListener").mockImplementation((_type, listener) => {
    appStateListener = listener as (status: AppStateStatus) => void;
    return { remove: () => (appStateListener = undefined) } as ReturnType<typeof AppState.addEventListener>;
  });
});

afterEach(() => {
  jest.restoreAllMocks();
  focusManager.setFocused(undefined); // back to TanStack's own default
});

// One query, with the given staleTime, counting how often it's fetched.
async function screenWithQuery(staleTime: number) {
  let fetches = 0;
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: Infinity } } });
  function Screen() {
    useAppFocus();
    const query = useQuery({ queryKey: ["board"], queryFn: async () => ++fetches, staleTime });
    return <Text>{`fetched ${query.data ?? 0}`}</Text>;
  }
  await render(
    <QueryClientProvider client={client}>
      <Screen />
    </QueryClientProvider>,
  );
  await screen.findByText("fetched 1");
  return () => fetches;
}

async function switchAwayAndBack() {
  await act(async () => appStateListener?.("background"));
  await act(async () => appStateListener?.("active"));
}

test("returning to the app refetches a stale query", async () => {
  const fetches = await screenWithQuery(0); // stale at once

  await switchAwayAndBack();

  expect(await screen.findByText("fetched 2")).toBeTruthy();
  expect(fetches()).toBe(2);
});

test("a fresh query isn't refetched", async () => {
  // Within staleTime (the app's is 30 s), coming back costs no request.
  const fetches = await screenWithQuery(60_000);

  await switchAwayAndBack();

  expect(fetches()).toBe(1);
});

test("the listener is removed when the app's root unmounts", async () => {
  const client = new QueryClient();
  function Screen() {
    useAppFocus();
    return null;
  }
  const { unmount } = await render(
    <QueryClientProvider client={client}>
      <Screen />
    </QueryClientProvider>,
  );
  expect(appStateListener).toBeDefined();

  await unmount();

  expect(appStateListener).toBeUndefined();
});
