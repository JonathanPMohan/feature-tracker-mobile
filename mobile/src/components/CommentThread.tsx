// A request's comments, oldest first (M7, C1, C2), under its page.
//
// The cache key has NO viewer in it, unlike the board's (M6, V2a): nothing
// in a comment is about who's looking, so everyone shares one copy.
//
// M8: an admin also sees "Delete" on each comment (A1, A5, A6).

import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from "react-native";

import { deleteComment } from "@/api/admin";
import { fetchComments, type CommentItem } from "@/api/comments";
import { useAuth } from "@/auth/AuthContext";
import { confirmDelete } from "@/components/confirmDelete";
import { RefreshProblem } from "@/components/RefreshProblem";

export function commentsKey(requestId: number) {
  return ["comments", requestId] as const;
}

export function CommentThread({ requestId }: { requestId: number }) {
  const { state, signOut } = useAuth();
  const queryClient = useQueryClient();
  const [message, setMessage] = useState<string | undefined>();
  const query = useQuery({
    queryKey: commentsKey(requestId),
    queryFn: ({ signal }) => fetchComments(requestId, signal),
  });
  const isAdmin = state.status === "signedIn" && state.user.role === "admin";

  async function remove(comment: CommentItem) {
    if (!(await confirmDelete("Delete this comment?", "This can't be undone."))) {
      return;
    }
    setMessage(undefined);
    const result = await deleteComment(comment.id);
    if (!result.ok) {
      setMessage(result.message);
      if (result.signInNeeded) {
        void signOut();
      }
      return;
    }
    // Gone (or already gone: decision E). Only this one leaves the thread (A5).
    // A reload already running may have been answered before the delete, and
    // would put the comment back: cancel it first, and if one was running,
    // reload afterwards (as CommentBox does; /code-review on PR #11, finding 2).
    const key = commentsKey(requestId);
    const reloading = queryClient.isFetching({ queryKey: key }) > 0;
    await queryClient.cancelQueries({ queryKey: key });
    queryClient.setQueryData<CommentItem[] | null>(key, (comments) => comments?.filter((c) => c.id !== comment.id));
    if (reloading) {
      void queryClient.invalidateQueries({ queryKey: key });
    }
  }

  if (query.isPending) {
    return <ActivityIndicator style={styles.loading} />;
  }
  // Only when nothing has loaded yet. A refresh that fails after the thread
  // loaded keeps it, with a note (/code-review on PR #12, finding 1).
  if (query.isLoadingError) {
    return (
      <View style={styles.row}>
        <Text style={styles.muted}>Couldn&apos;t load the comments.</Text>
        <Pressable accessibilityRole="button" onPress={() => void query.refetch()}>
          <Text style={styles.link}>Retry</Text>
        </Pressable>
      </View>
    );
  }

  const comments = query.data ?? [];
  const refreshProblem = query.isRefetchError && <RefreshProblem onRetry={() => void query.refetch()} />;
  if (comments.length === 0) {
    // M9, P5: invite the first comment, but only someone who can post one
    // (not a visitor, nor the demo: CommentBox below says why for them).
    const canComment = state.status === "signedIn" && !state.user.isDemo;
    return (
      <View>
        {refreshProblem}
        <Text style={styles.muted}>No comments yet.</Text>
        {canComment && <Text style={styles.muted}>Start the conversation below.</Text>}
      </View>
    );
  }

  return (
    <View style={styles.list}>
      {refreshProblem}
      {message !== undefined && (
        <Text style={styles.problem} accessibilityRole="alert">
          {message}
        </Text>
      )}
      {comments.map((comment) => (
        <View key={comment.id} style={styles.comment} testID={`comment-${comment.id}`}>
          <View style={styles.row}>
            <Text style={styles.muted}>
              {comment.authorName} · {new Date(comment.createdAt).toLocaleDateString()}
            </Text>
            {isAdmin && (
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`Delete comment by ${comment.authorName}`}
                onPress={() => void remove(comment)}
              >
                <Text style={styles.delete}>Delete</Text>
              </Pressable>
            )}
          </View>
          {/* Plain <Text>, as S6: what someone typed is shown as text, never
              interpreted as HTML, with their line breaks kept (C2). */}
          <Text selectable style={styles.body}>
            {comment.body}
          </Text>
        </View>
      ))}
    </View>
  );
}

const styles = StyleSheet.create({
  loading: { padding: 16 },
  list: { gap: 14 },
  comment: { gap: 2 },
  row: { flexDirection: "row", gap: 12, alignItems: "center" },
  muted: { fontSize: 13, color: "#666" },
  body: { fontSize: 15, lineHeight: 21 },
  link: { color: "#208AEF", fontSize: 15, fontWeight: "600" },
  delete: { color: "#b42318", fontSize: 13, fontWeight: "600" },
  problem: { color: "#b42318", fontSize: 14 },
});
