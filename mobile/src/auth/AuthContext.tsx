// Who's signed in, for the whole app (M3).
//
// A React context: a value every screen can read with useAuth(), without
// passing it down through props. It holds the signed-in user (from GET /me)
// and the actions: sign in, sign up, demo, sign out, retry.
//
// The Next.js comparison: your server components called getCurrentUser()
// on every request. A phone app keeps the answer in memory instead, and
// asks the API again when it starts or when something changes.

import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";

import {
  ApiNotConfiguredError,
  apiFetch,
  readFieldErrors,
  readProblemDetail,
  SignedOutError,
} from "@/api/client";
import { clearTokens, loadTokens, saveTokens, type Tokens } from "@/auth/tokenStore";

// GET /me's response (the API's MeResponse).
export type Me = {
  id: string;
  email: string;
  displayName: string;
  role: "user" | "admin";
  isDemo: boolean;
};

// What a sign-in or sign-up attempt returns to its screen: success, or
// errors per field (shown under each input) and/or one general message.
export type AuthResult =
  | { ok: true }
  | { ok: false; fieldErrors: Record<string, string>; message?: string };

type AuthState =
  | { status: "loading" } // reading tokens and asking /me at startup
  | { status: "signedOut"; message?: string } // message: why, if we signed you out
  | { status: "signedIn"; user: Me }
  // Tokens are saved, but the API couldn't be asked whether they still work
  // (no network, API down). Neither signed in nor out: say so, keep the
  // tokens, and offer Retry (/code-review on PR #5).
  | { status: "unreachable"; message: string };

type AuthContextValue = {
  state: AuthState;
  signIn: (email: string, password: string) => Promise<AuthResult>;
  signUp: (email: string, password: string, displayName: string) => Promise<AuthResult>;
  signInAsDemo: () => Promise<AuthResult>;
  signOut: () => Promise<void>;
  /** Ask /me again, after "unreachable". */
  retry: () => Promise<void>;
};

const AuthContext = createContext<AuthContextValue | null>(null);

const NETWORK_ERROR = "Couldn't reach the API. Check that it's running and that your phone is on the same Wi-Fi.";

// The three ways asking /me can end. Keeping "couldn't ask" separate from
// "the answer was no" is the point: before the review fix, both looked
// like "signed out", while the tokens stayed on the phone.
type MeResult =
  | { kind: "user"; user: Me }
  | { kind: "signedOut"; message?: string } // the tokens don't work (any more)
  | { kind: "unreachable"; message: string }; // no answer; the tokens may be fine

/** The message for an error thrown before the API answered. */
function messageFor(error: unknown): string {
  return error instanceof ApiNotConfiguredError ? error.message : NETWORK_ERROR;
}

async function askMe(): Promise<MeResult> {
  try {
    const response = await apiFetch("/me");
    if (response.ok) {
      return { kind: "user", user: (await response.json()) as Me };
    }
    if (response.status === 401) {
      // Refused even after apiFetch's refresh: the session is over.
      await clearTokens();
      return { kind: "signedOut" };
    }
    // A 500 or similar: the API answered, but not about us.
    return { kind: "unreachable", message: "The API had a problem. Try again in a moment." };
  } catch (error) {
    if (error instanceof SignedOutError) {
      // U19: the refresh failed too. apiFetch already deleted the tokens.
      return { kind: "signedOut", message: error.message };
    }
    return { kind: "unreachable", message: messageFor(error) };
  }
}

function toState(result: MeResult): AuthState {
  switch (result.kind) {
    case "user":
      return { status: "signedIn", user: result.user };
    case "signedOut":
      return { status: "signedOut", message: result.message };
    case "unreachable":
      return { status: "unreachable", message: result.message };
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: "loading" });

  // Signed in if there are saved tokens that still work (U18).
  const check = useCallback(async (): Promise<AuthState> => {
    const tokens = await loadTokens();
    return tokens === null ? { status: "signedOut" } : toState(await askMe());
  }, []);

  // At startup.
  useEffect(() => {
    let cancelled = false;
    check().then((next) => {
      if (!cancelled) {
        setState(next);
      }
    });
    return () => {
      cancelled = true;
    };
  }, [check]);

  // Shared by sign-in, sign-up and demo: post, store the tokens, load /me.
  const authenticate = useCallback(
    async (path: string, body: object | undefined, fallback: string): Promise<AuthResult> => {
      let response: Response;
      try {
        // anonymous: no old token sent, and a 401 here means "wrong
        // credentials", never "refresh and retry" (/code-review on PR #5).
        response = await apiFetch(
          path,
          { method: "POST", body: body === undefined ? undefined : JSON.stringify(body) },
          { anonymous: true },
        );
      } catch (error) {
        return { ok: false, fieldErrors: {}, message: messageFor(error) };
      }

      if (response.status === 400) {
        return { ok: false, fieldErrors: await readFieldErrors(response) };
      }
      if (!response.ok) {
        return { ok: false, fieldErrors: {}, message: await readProblemDetail(response, fallback) };
      }

      await saveTokens((await response.json()) as Tokens);
      const me = await askMe();
      if (me.kind !== "user") {
        // Signed in, but /me failed. Don't leave tokens behind that the
        // screen says didn't work: the next app start would silently sign
        // in (/code-review on PR #5).
        await clearTokens();
        return { ok: false, fieldErrors: {}, message: me.kind === "unreachable" ? me.message : fallback };
      }
      setState({ status: "signedIn", user: me.user });
      return { ok: true };
    },
    [],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      state,
      signIn: (email, password) =>
        authenticate("/auth/login", { email, password }, "Couldn't sign in. Try again."),
      signUp: (email, password, displayName) =>
        authenticate("/auth/register", { email, password, displayName }, "Couldn't create the account. Try again."),
      // Decision D: no password; the API signs into the demo account.
      signInAsDemo: () => authenticate("/auth/demo", undefined, "The demo account isn't available right now."),
      // U20: deletes the tokens from the phone. (The access token stays
      // valid on the server until it expires: out of scope in M3.)
      signOut: async () => {
        await clearTokens();
        setState({ status: "signedOut" });
      },
      retry: async () => {
        setState({ status: "loading" });
        setState(await check());
      },
    }),
    [state, authenticate, check],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

/** The auth state and actions. Use inside <AuthProvider>. */
export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (value === null) {
    throw new Error("useAuth must be used inside <AuthProvider>.");
  }
  return value;
}
