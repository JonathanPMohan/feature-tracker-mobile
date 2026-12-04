// A request's comments, oldest first (M7, C1, C2), under its page.
//
// The cache key has NO viewer in it, unlike the board's (M6, V2a): nothing
// in a comment is about who's looking, so everyone shares one copy.

import { useQuery } from "@tanstack/react-query";
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from "react-native";

import { fetchComments } from "@/api/comments";

export function commentsKey(requestId: number) {
  return ["comments", requestId] as const;
}

export function CommentThread({ requestId }: { requestId: number }) {
  const query = useQuery({
    queryKey: commentsKey(requestId),
    queryFn: () => fetchComments(requestId),
  });

  if (query.isPending) {
    return <ActivityIndicator style={styles.loading} />;
  }
  if (query.isError) {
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
  if (comments.length === 0) {
    return <Text style={styles.muted}>No comments yet.</Text>;
  }

  return (
    <View style={styles.list}>
      {comments.map((comment) => (
        <View key={comment.id} style={styles.comment} testID={`comment-${comment.id}`}>
          <Text style={styles.muted}>
            {comment.authorName} · {new Date(comment.createdAt).toLocaleDateString()}
          </Text>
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
});
