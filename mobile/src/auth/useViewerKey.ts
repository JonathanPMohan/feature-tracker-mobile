// Who's looking, as part of a cache key (M6, V2a).
//
// The board and a request's page now say whether YOU voted, so the same
// URL gives different answers to different people. Each query's key
// includes the viewer, so signing out or switching accounts reads (or
// fetches) that person's own copy, never someone else's.

import { useAuth } from "@/auth/AuthContext";

/**
 * The signed-in user's id, "visitor", or null while auth is still loading
 * at startup. Queries wait for a non-null key (`enabled`), so the board
 * isn't fetched twice: once as a visitor, then again as the user.
 */
export function useViewerKey(): string | null {
  const { state } = useAuth();
  switch (state.status) {
    case "signedIn":
      return state.user.id;
    case "loading":
      return null;
    default:
      return "visitor";
  }
}
