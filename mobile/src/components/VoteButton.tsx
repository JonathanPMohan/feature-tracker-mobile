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
import { setVote, updateVoteInCaches, VoteError } from "@/api/votes";
import { useAuth } from "@/auth/AuthContext";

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
  const { state } = useAuth();
  const queryClient = useQueryClient();
  const [message, setMessage] = useState<string | undefined>();

  const mutation = useMutation({
    // "Set", not "flip" (V4): the button sends the opposite of what it
    // shows, so a repeat says the same thing again.
    mutationFn: (voted: boolean) => setVote(requestId, voted),

    // Before the request is sent: change every cached copy now (V5), and
    // remember them all, to put back if the server refuses.
    onMutate: async (voted) => {
      setMessage(undefined);
      // A board fetch landing mid-vote would overwrite the optimistic count.
      await queryClient.cancelQueries({ queryKey: ["requests"] });
      await queryClient.cancelQueries({ queryKey: ["request", requestId] });
      const saved = [
        ...queryClient.getQueriesData({ queryKey: ["requests"] }),
        ...queryClient.getQueriesData({ queryKey: ["request", requestId] }),
      ];
      updateVoteInCaches(queryClient, requestId, (current) => ({
        voteCount: current.voteCount + (voted ? 1 : -1),
        hasVoted: voted,
      }));
      return { saved };
    },

    // Refused or failed: put every copy back, and say why.
    onError: (error, _voted, context) => {
      for (const [key, data] of context?.saved ?? []) {
        queryClient.setQueryData(key, data);
      }
      setMessage(error instanceof VoteError ? error.message : "Couldn't save your vote. Try again.");
    },

    // Settle on the server's answer: other people may have voted meanwhile.
    onSuccess: (answer) => {
      updateVoteInCaches(queryClient, requestId, () => answer);
    },

    // V6: mark the board lists stale (the order may have changed), but don't
    // refetch them now: the rows would re-sort under your finger. The new
    // order shows on the next visit or pull to refresh.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["requests"], refetchType: "none" }),
  });

  const isDemo = state.status === "signedIn" && state.user.isDemo;
  const isOpen = activeStatuses.includes(status);
  const label = `▲ ${voteCount}`;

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
