// Every form screen scrolls inside FormScreen, set up for iOS 26's glass
// header and the keyboard.
//
// The bug this guards against (found on the iPhone in M3): the sign-in
// screen used a plain ScrollView, and the Email field sat under the
// translucent header, where it couldn't be tapped.
//
// What this test can and can't see. Jest renders components without a real
// screen: no pixels, no header, no keyboard. So it can't check where the
// Email field ends up. What it CAN check is the cause: that each form
// screen's scroll container asks iOS to inset its content. A new form that
// uses a plain ScrollView again fails here, before it reaches a phone.
// The layout itself is checked by hand on the iPhone (the milestone's
// manual checklist), or by a simulator UI test if we add one later.

import { screen } from "@testing-library/react-native";
import type { ComponentType } from "react";

import RequestScreen from "@/app/requests/[id]";
import SignInScreen from "@/app/sign-in";
import NewRequestScreen from "@/app/requests/new";
import SignUpScreen from "@/app/sign-up";
import { FORM_SCREEN_TEST_ID } from "@/components/FormScreen";

import { fakeApi, respond } from "../test-utils/fakeApi";
import { renderWithProviders } from "../test-utils/renderWithProviders";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => require("../test-utils/expoRouterMock"));
const { setParams } = jest.requireMock("expo-router") as typeof import("../test-utils/expoRouterMock");

// Every screen with a form. Each new one gets added here.
const formScreens: [string, ComponentType][] = [
  ["sign-in", SignInScreen],
  ["sign-up", SignUpScreen],
  ["new request", NewRequestScreen], // M5 (shown as a visitor here: the sign-in prompt is inside FormScreen too)
];

// test.each: one test per row, like xUnit's [Theory] + [InlineData].
// %s is replaced by the row's first value, so each test is named.
test.each(formScreens)("%s scrolls inside FormScreen, inset below the header and above the keyboard", async (_name, Screen) => {
  await renderWithProviders(<Screen />);

  // getByTestId throws if the screen has no FormScreen at all.
  const scrollView = screen.getByTestId(FORM_SCREEN_TEST_ID);

  // The two iOS settings that fix the bug. (props are what the screen
  // passed to the native ScrollView.)
  expect(scrollView.props.contentInsetAdjustmentBehavior).toBe("automatic");
  expect(scrollView.props.automaticallyAdjustKeyboardInsets).toBe(true);
});

test("the first field is inside the form's scroll container", async () => {
  // A second guard: the Email field must live inside FormScreen, not be
  // placed above it, where the header could cover it again.
  await renderWithProviders(<SignInScreen />);

  const scrollView = screen.getByTestId(FORM_SCREEN_TEST_ID);
  const email = screen.getByLabelText("Email");

  // Walk up from the Email input to the top; FormScreen must be on the way.
  let node: typeof email | null = email;
  while (node !== null && node !== scrollView) {
    node = node.parent;
  }
  expect(node).toBe(scrollView);
});

test("a request's page scrolls inside FormScreen: it has the comment box (M7)", async () => {
  // Not in the list above: this screen needs a route parameter and an API
  // answer before it shows anything. Seen as a visitor (the box is a sign-in
  // link then), which is enough: the container is the same for everyone.
  setParams({ id: "7" });
  fakeApi({
    "GET /requests/7": () =>
      respond(200, {
        id: 7,
        title: "Dark mode",
        description: "d",
        status: "open",
        voteCount: 0,
        authorName: "Ann",
        createdAt: "2026-11-30T10:00:00Z",
        hasVoted: false,
      }),
    "GET /requests/7/comments": () => respond(200, { items: [] }),
  });
  await renderWithProviders(<RequestScreen />);

  const scrollView = await screen.findByTestId(FORM_SCREEN_TEST_ID);

  expect(scrollView.props.contentInsetAdjustmentBehavior).toBe("automatic");
  expect(scrollView.props.automaticallyAdjustKeyboardInsets).toBe(true);
});
