// A request's own page: route /requests/[id] (M5, S5).
//
// [id] in the file name is a dynamic segment, like app/requests/[id]/page.tsx
// in Next.js: /requests/42 opens this screen with id "42".

import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useLocalSearchParams } from "expo-router";
import { ActivityIndicator, StyleSheet, Text, View } from "react-native";

import { fetchRequest } from "@/api/requests";
import { useViewerKey } from "@/auth/useViewerKey";
import { AdminControls } from "@/components/AdminControls";
import { CommentBox } from "@/components/CommentBox";
import { CommentThread, commentsKey } from "@/components/CommentThread";
import { FormScreen } from "@/components/FormScreen";
import { RefreshProblem } from "@/components/RefreshProblem";
import { ScreenMessage } from "@/components/ScreenMessage";
import { StatusBadge } from "@/components/StatusBadge";
import { VoteButton } from "@/components/VoteButton";
import { votes } from "@/format";

// M9, P7: a crash on this screen shows a message, not a red screen.
export { ErrorBoundary } from "@/components/ScreenErrorBoundary";

export default function RequestScreen() {
  // Route parameters always arrive as strings.
  const { id } = useLocalSearchParams<{ id: string }>();
  const requestId = Number(id);
  const validId = Number.isInteger(requestId) && requestId > 0;

  const viewer = useViewerKey();
  const queryClient = useQueryClient();

  const query = useQuery({
    // M6: per viewer (V2a), since it says whether YOU voted.
    queryKey: ["request", requestId, viewer],
    queryFn: ({ signal }) => fetchRequest(requestId, signal),
    enabled: validId && viewer !== null, // "/requests/abc" never asks the API
  });

  // M9, P6: say what happened, and lead back (an admin may have deleted it).
  if (!validId || query.data === null) {
    return <ScreenMessage title="This request doesn't exist." detail="It may have been deleted." backToBoard />;
  }
  if (query.isPending) {
    return <ActivityIndicator style={styles.loading} />;
  }
  // isLoadingError: it failed with nothing loaded yet. A refresh that fails
  // after the page loaded (isRefetchError) keeps the page, with a note below.
  if (query.isLoadingError) {
    return <ScreenMessage title="Couldn't load this request." onRetry={() => void query.refetch()} />;
  }

  const request = query.data;
  // M7: FormScreen, not a plain ScrollView. The page now has a text box, so
  // it needs FormScreen's keyboard insets (and keeps the inset below iOS
  // 26's glass header it already had).
  // M9, P4: pull to refresh, for the request and its comments.
  const refresh = () =>
    Promise.all([query.refetch(), queryClient.refetchQueries({ queryKey: commentsKey(request.id) })]);

  return (
    <FormScreen onRefresh={refresh}>
      {/* Retry does what the pull did: the request and the comments (PR #12, finding 2).
          The thread shows its own note if its refresh failed. */}
      {query.isRefetchError && <RefreshProblem onRetry={() => void refresh()} />}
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

const styles = StyleSheet.create({
  // M9: centered on the screen. At the top, it sat under iOS 26's glass
  // header, out of sight: the page looked empty while it loaded.
  loading: { flex: 1 },
  title: { fontSize: 24, fontWeight: "700" },
  meta: { flexDirection: "row", alignItems: "center", gap: 8 },
  metaText: { fontSize: 14, color: "#666" },
  vote: { alignItems: "flex-start" },
  description: { fontSize: 16, lineHeight: 22, marginTop: 8 },
  section: { fontSize: 18, fontWeight: "700", marginTop: 16 },
});
