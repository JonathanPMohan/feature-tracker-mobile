// M9, P6 and P7: the not-found screen and the error boundary.

import { fireEvent, render, screen } from "@testing-library/react-native";

import NotFoundScreen from "@/app/+not-found";
import * as rootLayout from "@/app/_layout";
import * as board from "@/app/index";
import * as requestPage from "@/app/requests/[id]";
import * as newRequest from "@/app/requests/new";
import * as signIn from "@/app/sign-in";
import * as signUp from "@/app/sign-up";
import { ErrorBoundary, TryAgainBoundary } from "@/components/ScreenErrorBoundary";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));
const { router, resetRouterMock } = jest.requireMock("expo-router") as typeof import("../test-utils/expoRouterMock");

beforeEach(() => resetRouterMock());

test("an unknown address gets the app's own not-found screen, with a way back", async () => {
  // P6: instead of Expo Router's "Unmatched Route" developer screen.
  await render(<NotFoundScreen />);

  expect(screen.getByText("This page doesn't exist.")).toBeTruthy();
  await fireEvent.press(screen.getByText("Back to the board"));
  expect(router.dismissTo).toHaveBeenCalledWith("/");
});

test("a crash shows a calm screen, never the error's text", async () => {
  // P7: the error may say too much, or nothing useful to the reader.
  const retry = jest.fn(async () => {});
  await render(<ErrorBoundary error={new Error("secret: column users.password_hash")} retry={retry} />);

  expect(screen.getByText("Something went wrong.")).toBeTruthy();
  expect(screen.queryByText(/password_hash/)).toBeNull();
});

test("Try again retries, and Back to the board leaves", async () => {
  const retry = jest.fn(async () => {});
  await render(<ErrorBoundary error={new Error("boom")} retry={retry} />);

  await fireEvent.press(screen.getByText("Try again"));
  expect(retry).toHaveBeenCalledTimes(1);

  await fireEvent.press(screen.getByText("Back to the board"));
  expect(router.dismissTo).toHaveBeenCalledWith("/");
});

test("the board's and the root's boundaries only try again: there's nowhere to go back to", async () => {
  // The root's replaces the whole navigator, so "back" couldn't work there.
  const retry = jest.fn(async () => {});
  await render(<TryAgainBoundary error={new Error("boom")} retry={retry} />);

  expect(screen.queryByText("Back to the board")).toBeNull();
  await fireEvent.press(screen.getByText("Try again"));
  expect(retry).toHaveBeenCalledTimes(1);
});

test("every screen has a boundary, so none falls through to the root's", () => {
  // Expo Router uses a route file's `ErrorBoundary` export for that screen.
  // A new screen without one would lose its header on a crash.
  for (const route of [requestPage, newRequest, signIn, signUp]) {
    expect(route.ErrorBoundary).toBe(ErrorBoundary);
  }
  expect(board.ErrorBoundary).toBe(TryAgainBoundary);
  expect(rootLayout.ErrorBoundary).toBe(TryAgainBoundary);
});
