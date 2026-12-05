// The vote button (M6, V1–V6, V10), on the board and a request's page.
//
// Tap: the count and the button change at once (optimistic, V5); the
// request goes to the API; the button settles on the server's answer, or
// goes back and shows the reason if it was refused. The Next.js comparison:
// your old useOptimistic, here as TanStack Query's useMutation.

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { router } from "expo-router";
import { useState } from "react";
import { Pressable, StyleSheet, Text, View } from "react-native";

import type { RequestStatus } from "@/api/requests";
import { entriesByHash, setVote, updateVoteInCaches, viewerEntries, VoteError, withVote } from "@/api/votes";
import { useAuth } from "@/auth/AuthContext";
import { useViewerKey } from "@/auth/useViewerKey";

type Props = {
  requestId: number;
  voteCount: number;
  hasVoted: boolean;
  status: RequestStatus;
};

// Decision A, as the app shows it. The API decides (V10); this only
// disables a button that would be refused anyway.
const activeStatuses: RequestStatus[] = ["open", "planned", "in_progress"];

export function VoteButton({ requestId, voteCount, hasVoted, status }: Props) {
  const { state, signOut } = useAuth();
  const viewer = useViewerKey();
  const queryClient = useQueryClient();
  const [message, setMessage] = useState<string | undefined>();

  const mutation = useMutation({
    // "Set", not "flip" (V4): the button sends the opposite of what it
    // shows, so a repeat says the same thing again.
    mutationFn: (voted: boolean) => setVote(requestId, voted),

    // Before the request is sent: change YOUR cached copies now (V5), and
    // remember which ones changed, to undo exactly those if it fails.
    onMutate: async (voted) => {
      setMessage(undefined);
      const mine = viewerEntries(requestId, viewer ?? "");

      // A fetch of your board landing mid-vote would overwrite the new
      // count, so it's cancelled. But it was going to happen anyway (a pull
      // to refresh, say), so note it, to run again once the vote settles
      // (/code-review on PR #8, finding 7).
      const interrupted = mine
        .flatMap((filter) => queryClient.getQueryCache().findAll(filter))
        .filter((query) => query.state.fetchStatus === "fetching")
        .map((query) => query.queryKey);
      await Promise.all(mine.map((filter) => queryClient.cancelQueries(filter)));

      const changed = updateVoteInCaches(queryClient, requestId, mine, (current) => withVote(current, voted));
      return { changed, interrupted };
    },

    // Refused or failed: undo THIS vote, in the copies it changed, and say
    // why. Not "restore a saved copy of every list": that would also wipe
    // out a vote on another row that succeeded meanwhile (/code-review on
    // PR #8, finding 2).
    onError: (error, voted, context) => {
      updateVoteInCaches(queryClient, requestId, entriesByHash(context?.changed ?? []), (current) =>
        withVote(current, !voted),
      );
      setMessage(error instanceof VoteError ? error.message : "Couldn't save your vote. Try again.");
      // The session has ended (apiFetch already deleted the tokens): show
      // the app signed out, so this button becomes "Sign in to vote"
      // instead of failing on every tap (finding 5).
      if (error instanceof VoteError && error.signInNeeded) {
        void signOut();
      }
    },

    // Settle on the server's answer: other people may have voted meanwhile.
    onSuccess: (answer) => {
      updateVoteInCaches(queryClient, requestId, viewerEntries(requestId, viewer ?? ""), () => answer);
    },

    // V6: mark every copy of the count stale (other accounts' too: their
    // counts are out of date now), but don't refetch them: the rows would
    // re-sort under your finger. The new order shows on the next visit or
    // pull to refresh. A fetch this vote interrupted runs again now.
    onSettled: async (_answer, _error, _voted, context) => {
      await queryClient.invalidateQueries({ queryKey: ["requests"], refetchType: "none" });
      await queryClient.invalidateQueries({ queryKey: ["request", requestId], refetchType: "none" });
      await Promise.all(
        (context?.interrupted ?? []).map((queryKey) => queryClient.refetchQueries({ queryKey, exact: true })),
      );
    },
  });

  const isDemo = state.status === "signedIn" && state.user.isDemo;
  const isOpen = activeStatuses.includes(status);
  const label = `▲ ${voteCount}`;

  // M9, P1: only a visitor is offered "Sign in" (as M7's CommentBox). While
  // saved tokens are still being checked, or the API couldn't be reached to
  // check them, you may well be signed in: show the count, disabled.
  if (state.status === "loading" || state.status === "unreachable") {
    return (
      <View style={styles.column}>
        <View style={[styles.button, styles.disabled]} accessibilityLabel={`${voteCount} votes`}>
          <Text style={styles.text}>{label}</Text>
        </View>
        {state.status === "unreachable" && <Text style={styles.note}>Can&apos;t reach the API</Text>}
      </View>
    );
  }

  // A visitor: the button leads to sign in (old V2).
  if (state.status !== "signedIn") {
    return (
      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Sign in to vote"
        style={styles.button}
        onPress={() => router.push("/sign-in")}
      >
        <Text style={styles.text}>{label}</Text>
      </Pressable>
    );
  }

  // The demo, or a decided request: the count, a disabled button, and why.
  if (isDemo || !isOpen) {
    return (
      <View style={styles.column}>
        <View style={[styles.button, styles.disabled]} accessibilityLabel={`${voteCount} votes`}>
          <Text style={styles.text}>{label}</Text>
        </View>
        <Text style={styles.note}>{isDemo ? "Sign up to vote" : "Voting closed"}</Text>
      </View>
    );
  }

  return (
    <View style={styles.column}>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={hasVoted ? "Remove your vote" : "Vote"}
        accessibilityState={{ selected: hasVoted, disabled: mutation.isPending }}
        // Disabled while sending: a convenience. The server's "set" rule
        // holds without it (V4).
        disabled={mutation.isPending}
        style={[styles.button, hasVoted && styles.voted]}
        onPress={() => mutation.mutate(!hasVoted)}
      >
        <Text style={[styles.text, hasVoted && styles.votedText]}>{label}</Text>
      </Pressable>
      {message !== undefined && (
        <Text style={styles.problem} accessibilityRole="alert">
          {message}
        </Text>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  column: { alignItems: "center", gap: 4, maxWidth: 140 },
  button: {
    borderWidth: 1,
    borderColor: "#208AEF",
    borderRadius: 8,
    paddingHorizontal: 10,
    paddingVertical: 6,
    minWidth: 56,
    alignItems: "center",
  },
  voted: { backgroundColor: "#208AEF" },
  disabled: { borderColor: "#ccc" },
  text: { fontSize: 15, fontWeight: "600", color: "#208AEF" },
  votedText: { color: "#fff" },
  note: { fontSize: 11, color: "#666", textAlign: "center" },
  problem: { fontSize: 12, color: "#b42318", textAlign: "center" },
});
