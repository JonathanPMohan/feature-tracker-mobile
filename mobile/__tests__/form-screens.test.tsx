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

import { render, screen } from "@testing-library/react-native";
import type { ComponentType, ReactNode } from "react";

import SignInScreen from "@/app/sign-in";
import SignUpScreen from "@/app/sign-up";
import { AuthProvider } from "@/auth/AuthContext";
import { FORM_SCREEN_TEST_ID } from "@/components/FormScreen";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
jest.mock("expo-router", () => {
  const { Text } = require("react-native");
  return {
    Link: ({ children }: { children: ReactNode }) => <Text>{children}</Text>,
    router: { replace: jest.fn(), dismissAll: jest.fn() },
  };
});

// Every screen with a form. A new one (M5's "new request") gets added here.
const formScreens: [string, ComponentType][] = [
  ["sign-in", SignInScreen],
  ["sign-up", SignUpScreen],
];

// test.each: one test per row, like xUnit's [Theory] + [InlineData].
// %s is replaced by the row's first value, so each test is named.
test.each(formScreens)("%s scrolls inside FormScreen, inset below the header and above the keyboard", async (_name, Screen) => {
  await render(
    <AuthProvider>
      <Screen />
    </AuthProvider>,
  );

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
  await render(
    <AuthProvider>
      <SignInScreen />
    </AuthProvider>,
  );

  const scrollView = screen.getByTestId(FORM_SCREEN_TEST_ID);
  const email = screen.getByLabelText("Email");

  // Walk up from the Email input to the top; FormScreen must be on the way.
  let node: typeof email | null = email;
  while (node !== null && node !== scrollView) {
    node = node.parent;
  }
  expect(node).toBe(scrollView);
});
