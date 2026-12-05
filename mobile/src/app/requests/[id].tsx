// A request's own page: route /requests/[id] (M5, S5).
//
// [id] in the file name is a dynamic segment, like app/requests/[id]/page.tsx
// in Next.js: /requests/42 opens this screen with id "42".

import { useQuery } from "@tanstack/react-query";
import { useLocalSearchParams } from "expo-router";
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from "react-native";

import { fetchRequest } from "@/api/requests";
import { useViewerKey } from "@/auth/useViewerKey";
import { AdminControls } from "@/components/AdminControls";
import { CommentBox } from "@/components/CommentBox";
import { CommentThread } from "@/components/CommentThread";
import { FormScreen } from "@/components/FormScreen";
import { StatusBadge } from "@/components/StatusBadge";
import { VoteButton } from "@/components/VoteButton";
import { votes } from "@/format";

export default function RequestScreen() {
  // Route parameters always arrive as strings.
  const { id } = useLocalSearchParams<{ id: string }>();
  const requestId = Number(id);
  const validId = Number.isInteger(requestId) && requestId > 0;

  const viewer = useViewerKey();

  const query = useQuery({
    // M6: per viewer (V2a), since it says whether YOU voted.
    queryKey: ["request", requestId, viewer],
    queryFn: () => fetchRequest(requestId),
    enabled: validId && viewer !== null, // "/requests/abc" never asks the API
  });

  if (!validId || query.data === null) {
    return <Message text="This request doesn't exist." />;
  }
  if (query.isPending) {
    return <ActivityIndicator style={styles.loading} />;
  }
  if (query.isError) {
    return <Message text="Couldn't load this request." onRetry={() => void query.refetch()} />;
  }

  const request = query.data;
  // M7: FormScreen, not a plain ScrollView. The page now has a text box, so
  // it needs FormScreen's keyboard insets (and keeps the inset below iOS
  // 26's glass header it already had).
  return (
    <FormScreen>
      <Text accessibilityRole="header" style={styles.title}>
        {request.title}
      </Text>
      <View style={styles.meta}>
        <StatusBadge status={request.status} />
        <Text style={styles.metaText}>{votes(request.voteCount)}</Text>
      </View>
      <View style={styles.vote}>
        <VoteButton
          requestId={request.id}
          voteCount={request.voteCount}
          hasVoted={request.hasVoted}
          status={request.status}
        />
      </View>
      <Text style={styles.metaText}>
        by {request.authorName} · {new Date(request.createdAt).toLocaleDateString()}
      </Text>
      {/* Plain <Text>: what someone typed is always shown as text, never
          interpreted (S6). Line breaks are kept as they were typed. */}
      <Text selectable style={styles.description}>
        {request.description}
      </Text>

      {/* M8: an admin's status control and "Delete request" (nothing for anyone else). */}
      <AdminControls request={request} />

      {/* M7: the conversation, then the box to join it. */}
      <Text accessibilityRole="header" style={styles.section}>
        Comments
      </Text>
      <CommentThread requestId={request.id} />
      <CommentBox requestId={request.id} />
    </FormScreen>
  );
}

function Message({ text, onRetry }: { text: string; onRetry?: () => void }) {
  return (
    <View style={styles.message}>
      <Text style={styles.metaText}>{text}</Text>
      {onRetry ? (
        <Pressable accessibilityRole="button" onPress={onRetry}>
          <Text style={styles.link}>Retry</Text>
        </Pressable>
      ) : null}
    </View>
  );
}

const styles = StyleSheet.create({
  loading: { padding: 32 },
  title: { fontSize: 24, fontWeight: "700" },
  meta: { flexDirection: "row", alignItems: "center", gap: 8 },
  metaText: { fontSize: 14, color: "#666" },
  vote: { alignItems: "flex-start" },
  description: { fontSize: 16, lineHeight: 22, marginTop: 8 },
  section: { fontSize: 18, fontWeight: "700", marginTop: 16 },
  message: { padding: 32, alignItems: "center", gap: 8 },
  link: { color: "#208AEF", fontSize: 15, fontWeight: "600" },
});
