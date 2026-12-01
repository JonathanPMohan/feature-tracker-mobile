// Where the tokens live on the phone (M3, rule U18).
//
// SecureStore keeps them in the iPhone's Keychain: encrypted by iOS, and
// only readable by this app. Never AsyncStorage (plain, unencrypted storage)
// for anything that signs you in.
//
// The Next.js comparison: the browser kept your session cookie, marked
// httpOnly so page scripts couldn't read it. A phone app has no cookie jar
// doing that for it, so it stores the tokens itself, here.

import * as SecureStore from "expo-secure-store";

// The response of /auth/register, /auth/login, /auth/refresh and /auth/demo.
export type Tokens = {
  tokenType: string; // always "Bearer"
  accessToken: string; // sent with every request; lasts 1 hour (U6)
  expiresIn: number; // seconds
  refreshToken: string; // swapped for new tokens; lasts 14 days
};

const KEY = "auth.tokens";

export async function loadTokens(): Promise<Tokens | null> {
  const json = await SecureStore.getItemAsync(KEY);
  if (json === null) {
    return null;
  }
  try {
    return JSON.parse(json) as Tokens;
  } catch {
    // Unreadable (from an older version of the app, say): treat it as
    // signed out rather than crashing on startup.
    await SecureStore.deleteItemAsync(KEY);
    return null;
  }
}

export async function saveTokens(tokens: Tokens): Promise<void> {
  await SecureStore.setItemAsync(KEY, JSON.stringify(tokens));
}

export async function clearTokens(): Promise<void> {
  await SecureStore.deleteItemAsync(KEY);
}
