// An admin's controls on a request's page (M8, A1, A4, A6): the status, and
// "Delete request". Nobody else sees them. The API refuses everyone else
// anyway (A2): hiding them is a convenience, not the rule.

import { useQueryClient } from "@tanstack/react-query";
import { router } from "expo-router";
import { useState } from "react";
import { Pressable, StyleSheet, Text, View } from "react-native";

import { deleteRequest, setStatus } from "@/api/admin";
import { statusLabels, type RequestDetail, type RequestStatus } from "@/api/requests";
import { useAuth } from "@/auth/AuthContext";
import { useViewerKey } from "@/auth/useViewerKey";
import { commentsKey } from "@/components/CommentThread";
import { confirmDelete } from "@/components/confirmDelete";

// The five, in the order PLAN.md draws them. Any to any (decision A).
const statuses: RequestStatus[] = ["open", "planned", "in_progress", "shipped", "declined"];

export function AdminControls({ request }: { request: RequestDetail }) {
  const { state, signOut } = useAuth();
  const viewer = useViewerKey();
  const queryClient = useQueryClient();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | undefined>();

  if (state.status !== "signedIn" || state.user.role !== "admin") {
    return null;
  }

  async function changeStatus(status: RequestStatus) {
    setBusy(true);
    setMessage(undefined);
    const result = await setStatus(request.id, status);
    setBusy(false);
    if (!result.ok) {
      setMessage(result.message);
      if (result.signInNeeded) {
        void signOut();
      }
      return;
    }
    // Show the API's answer at once: the badge, and the vote button frozen
    // or reopened with it (decision A). Cancel a reload of this page first:
    // answered before the change, it would bring the old status back
    // (/code-review on PR #11, finding 2).
    const key = ["request", request.id, viewer];
    await queryClient.cancelQueries({ queryKey: key, exact: true });
    queryClient.setQueryData(key, result.value);
    // Every board list may now show it under another filter, and other
    // accounts' copies of this page are out of date: mark them stale.
    void queryClient.invalidateQueries({ queryKey: ["requests"] });
    void queryClient.invalidateQueries({
      queryKey: ["request", request.id],
      predicate: (query) => query.queryKey[2] !== viewer, // not the copy just set
    });
  }

  async function remove() {
    const sure = await confirmDelete(
      "Delete this request?",
      "Its votes and comments are deleted too. This can't be undone.",
    );
    if (!sure) {
      return;
    }
    setBusy(true);
    setMessage(undefined);
    const result = await deleteRequest(request.id);
    if (!result.ok) {
      setBusy(false);
      setMessage(result.message);
      if (result.signInNeeded) {
        void signOut();
      }
      return;
    }
    // Gone (or already gone: decision E). Mark the board stale and go back
    // to it (A4). `busy` stays true: this screen is leaving.
    //
    // This page's own queries are NOT removed: this screen still watches
    // them while it animates away, and a re-render would rebuild a removed
    // one and fetch the deleted id ("This request doesn't exist." flashes).
    // Stop any fetch in flight and mark them stale without refetching; the
    // cache drops them a few minutes after the screen closes
    // (/code-review on PR #11, finding 1).
    const pageKeys = [["request", request.id], commentsKey(request.id)];
    await Promise.all(pageKeys.map((queryKey) => queryClient.cancelQueries({ queryKey })));
    await Promise.all(
      pageKeys.map((queryKey) => queryClient.invalidateQueries({ queryKey, refetchType: "none" })),
    );
    void queryClient.invalidateQueries({ queryKey: ["requests"] });
    router.dismissTo("/");
  }

  return (
    <View style={styles.panel}>
      <Text style={styles.heading}>Admin</Text>
      <View style={styles.statuses} accessibilityRole="radiogroup" accessibilityLabel="Status">
        {statuses.map((status) => {
          const current = status === request.status;
          return (
            <Pressable
              key={status}
              accessibilityRole="radio"
              accessibilityLabel={`Set status: ${statusLabels[status]}`}
              accessibilityState={{ checked: current, disabled: busy || current }}
              disabled={busy || current}
              style={[styles.chip, current && styles.current]}
              onPress={() => void changeStatus(status)}
            >
              <Text style={[styles.chipText, current && styles.currentText]}>{statusLabels[status]}</Text>
            </Pressable>
          );
        })}
      </View>
      {message !== undefined && (
        <Text style={styles.problem} accessibilityRole="alert">
          {message}
        </Text>
      )}
      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Delete request"
        disabled={busy}
        style={[styles.delete, busy && styles.disabled]}
        onPress={() => void remove()}
      >
        <Text style={styles.deleteText}>Delete request</Text>
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  panel: { gap: 10, padding: 12, borderRadius: 8, backgroundColor: "#f4f6f8", marginTop: 8 },
  heading: { fontSize: 13, fontWeight: "700", color: "#666", textTransform: "uppercase" },
  statuses: { flexDirection: "row", flexWrap: "wrap", gap: 8 },
  chip: { borderWidth: 1, borderColor: "#208AEF", borderRadius: 16, paddingHorizontal: 12, paddingVertical: 6 },
  current: { backgroundColor: "#208AEF" },
  chipText: { color: "#208AEF", fontSize: 14, fontWeight: "600" },
  currentText: { color: "#fff" },
  problem: { color: "#b42318", fontSize: 14 },
  delete: { borderWidth: 1, borderColor: "#b42318", borderRadius: 8, paddingVertical: 10, alignItems: "center" },
  deleteText: { color: "#b42318", fontSize: 15, fontWeight: "600" },
  disabled: { opacity: 0.5 },
});
