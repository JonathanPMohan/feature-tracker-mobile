// Who's signed in, for the whole app (M3).
//
// A React context: a value every screen can read with useAuth(), without
// passing it down through props. It holds the signed-in user (from GET /me)
// and the actions: sign in, sign up, demo, sign out.
//
// The Next.js comparison: your server components called getCurrentUser()
// on every request. A phone app keeps the answer in memory instead, and
// asks the API again when it starts or when something changes.

import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";

import {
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
  | { status: "signedIn"; user: Me };

type AuthContextValue = {
  state: AuthState;
  signIn: (email: string, password: string) => Promise<AuthResult>;
  signUp: (email: string, password: string, displayName: string) => Promise<AuthResult>;
  signInAsDemo: () => Promise<AuthResult>;
  signOut: () => Promise<void>;
};

const AuthContext = createContext<AuthContextValue | null>(null);

const NETWORK_ERROR = "Couldn't reach the API. Check that it's running and that your phone is on the same Wi-Fi.";

export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: "loading" });

  // Ask the API who we are. Used at startup and after every sign-in.
  const loadMe = useCallback(async (): Promise<Me | null> => {
    try {
      const response = await apiFetch("/me");
      if (!response.ok) {
        return null;
      }
      return (await response.json()) as Me;
    } catch (error) {
      if (error instanceof SignedOutError) {
        // U19: the refresh failed too. apiFetch already deleted the tokens.
        setState({ status: "signedOut", message: error.message });
      }
      return null;
    }
  }, []);

  // At startup: signed in if there are saved tokens that still work (U18).
  useEffect(() => {
    let cancelled = false;
    (async () => {
      const tokens = await loadTokens();
      const user = tokens === null ? null : await loadMe();
      if (!cancelled) {
        // If loadMe signed us out with a message, keep that state.
        setState((current) =>
          user !== null
            ? { status: "signedIn", user }
            : current.status === "signedOut"
              ? current
              : { status: "signedOut" },
        );
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [loadMe]);

  // Shared by sign-in, sign-up and demo: post, store the tokens, load /me.
  const authenticate = useCallback(
    async (path: string, body: object | undefined, fallback: string): Promise<AuthResult> => {
      let response: Response;
      try {
        response = await apiFetch(path, {
          method: "POST",
          body: body === undefined ? undefined : JSON.stringify(body),
        });
      } catch {
        return { ok: false, fieldErrors: {}, message: NETWORK_ERROR };
      }

      if (response.status === 400) {
        return { ok: false, fieldErrors: await readFieldErrors(response) };
      }
      if (!response.ok) {
        return { ok: false, fieldErrors: {}, message: await readProblemDetail(response, fallback) };
      }

      await saveTokens((await response.json()) as Tokens);
      const user = await loadMe();
      if (user === null) {
        return { ok: false, fieldErrors: {}, message: fallback };
      }
      setState({ status: "signedIn", user });
      return { ok: true };
    },
    [loadMe],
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
    }),
    [state, authenticate],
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
