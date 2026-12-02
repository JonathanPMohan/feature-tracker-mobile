// A stand-in for expo-router, for Jest:
//   jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));
//
// expo-router needs a real navigator to run. The tests check screens, not
// navigation, so:
//   - Link renders its text (and can be found with getByText)
//   - router's methods are Jest mocks, so tests check where a screen went
//   - useLocalSearchParams returns what the test set with setParams
// Call resetRouterMock() in beforeEach.

import type { ReactNode } from "react";
import { Text } from "react-native";

export const router = {
  push: jest.fn(),
  replace: jest.fn(),
  dismissTo: jest.fn(),
};

let params: Record<string, string> = {};

/** The route parameters the next screen will see, e.g. { id: "7" }. */
export function setParams(next: Record<string, string>): void {
  params = next;
}

export function useLocalSearchParams(): Record<string, string> {
  return params;
}

export function Link({ children }: { children: ReactNode }) {
  return <Text>{children}</Text>;
}

export function resetRouterMock(): void {
  router.push.mockClear();
  router.replace.mockClear();
  router.dismissTo.mockClear();
  params = {};
}
