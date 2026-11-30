// The sign-in and sign-up screens and Sign out, through the real
// AuthProvider, with a fake API and an in-memory Keychain (U17, U18,
// U20, U21).

import { fireEvent, render, screen, waitFor } from "@testing-library/react-native";
import type { ReactNode } from "react";

import SignInScreen from "@/app/sign-in";
import SignUpScreen from "@/app/sign-up";
import { AuthProvider } from "@/auth/AuthContext";
import { saveTokens } from "@/auth/tokenStore";
import { AuthStatus } from "@/components/AuthStatus";

import { fakeApi, respond, tokens } from "../test-utils/fakeApi";
import { reset, storedItems } from "../test-utils/secureStoreMock";

jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));

// Note: in React Native Testing Library 14, fireEvent is async like render,
// so every press and changeText is awaited. Without the await, a press's
// state updates spill past the end of its test and break the next test's
// render (found the hard way while writing these).

// expo-router needs a real navigator to run. These tests check the screens,
// not navigation, so Link becomes plain text and router's methods become
// mocks the tests can inspect.
jest.mock("expo-router", () => {
  const { Text } = require("react-native");
  return {
    Link: ({ children }: { children: ReactNode }) => <Text>{children}</Text>,
    router: { replace: jest.fn(), dismissAll: jest.fn() },
  };
});
const { router } = jest.requireMock("expo-router") as { router: { replace: jest.Mock } };

beforeEach(() => {
  reset();
  router.replace.mockClear();
});

const me = (overrides: object = {}) => ({
  id: "1",
  email: "ann@example.com",
  displayName: "Ann",
  role: "user",
  isDemo: false,
  ...overrides,
});

const withAuth = (ui: ReactNode) => <AuthProvider>{ui}</AuthProvider>;

describe("sign-in screen", () => {
  test("a wrong password shows the API's message and keeps what was typed", async () => {
    fakeApi({ "POST /auth/login": () => respond(401, { detail: "Invalid email or password." }) });
    await render(withAuth(<SignInScreen />));

    await fireEvent.changeText(screen.getByLabelText("Email"), "ann@example.com");
    await fireEvent.changeText(screen.getByLabelText("Password"), "wrong password");
    await fireEvent.press(screen.getByText("Sign in"));

    expect(await screen.findByText("Invalid email or password.")).toBeTruthy();
    // U17: the email is still there.
    expect(screen.getByLabelText("Email").props.value).toBe("ann@example.com");
    expect(router.replace).not.toHaveBeenCalled();
  });

  test("signing in stores the tokens in SecureStore and goes home", async () => {
    fakeApi({
      "POST /auth/login": () => respond(200, tokens("access-1")),
      "GET /me": () => respond(200, me()),
    });
    await render(withAuth(<SignInScreen />));

    await fireEvent.changeText(screen.getByLabelText("Email"), "ann@example.com");
    await fireEvent.changeText(screen.getByLabelText("Password"), "correct horse");
    await fireEvent.press(screen.getByText("Sign in"));

    await waitForReplace();
    expect(router.replace).toHaveBeenCalledWith("/");
    // U18: the tokens are in the (fake) Keychain.
    expect(JSON.parse(storedItems()["auth.tokens"]).accessToken).toBe("access-1");
  });

  test("the demo button signs in without a password", async () => {
    // Decision D: POST /auth/demo with no body at all.
    const api = fakeApi({
      "POST /auth/demo": () => respond(200, tokens("demo-access")),
      "GET /me": () => respond(200, me({ email: "demo@example.com", displayName: "Demo User", isDemo: true })),
    });
    await render(withAuth(<SignInScreen />));

    await fireEvent.press(screen.getByText("Use the demo account"));

    await waitForReplace();
    const demoCall = api.calls.find((c) => c.path === "/auth/demo");
    expect(demoCall?.body).toBeUndefined();
    expect(router.replace).toHaveBeenCalledWith("/");
  });
});

describe("sign-up screen", () => {
  test("shows each field's error from the API under that field", async () => {
    fakeApi({
      "POST /auth/register": () =>
        respond(400, {
          errors: {
            email: ["An account with this email already exists."],
            password: ["Use at least 8 characters."],
          },
        }),
    });
    await render(withAuth(<SignUpScreen />));

    await fireEvent.changeText(screen.getByLabelText("Display name"), "Ann");
    await fireEvent.press(screen.getByText("Create account"));

    expect(await screen.findByText("An account with this email already exists.")).toBeTruthy();
    expect(screen.getByText("Use at least 8 characters.")).toBeTruthy();
    expect(screen.getByLabelText("Display name").props.value).toBe("Ann");
  });
});

describe("signed-in status", () => {
  test("shows who's signed in, with the demo tag", async () => {
    await saveTokens(tokens("demo-access"));
    fakeApi({ "GET /me": () => respond(200, me({ displayName: "Demo User", isDemo: true })) });

    await render(withAuth(<AuthStatus />));

    expect(await screen.findByText("Signed in as Demo User · demo")).toBeTruthy();
  });

  test("Sign out deletes the tokens from the phone", async () => {
    await saveTokens(tokens("access-1"));
    fakeApi({ "GET /me": () => respond(200, me({ role: "admin" })) });
    await render(withAuth(<AuthStatus />));
    await screen.findByText("Signed in as Ann · admin");

    await fireEvent.press(screen.getByText("Sign out"));

    // U20: the Keychain is empty, and the screen offers Sign in again.
    expect(await screen.findByText("Sign in")).toBeTruthy();
    expect(storedItems()).toEqual({});
  });

  test("an expired session signs out with a message", async () => {
    // U19 end to end: /me refused, the refresh refused too.
    await saveTokens(tokens("expired"));
    fakeApi({
      "GET /me": () => respond(401),
      "POST /auth/refresh": () => respond(401),
    });

    await render(withAuth(<AuthStatus />));

    expect(await screen.findByText(/session has ended/)).toBeTruthy();
    expect(screen.getByText("Sign in")).toBeTruthy();
    expect(storedItems()).toEqual({});
  });
});

// The navigation happens after several awaits (sign in, save tokens, load
// /me); waitFor retries the check until it passes or times out.
async function waitForReplace() {
  await waitFor(() => expect(router.replace).toHaveBeenCalled());
}
