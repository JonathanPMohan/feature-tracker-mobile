// The board: route "/", like app/page.tsx in your old project (M5, S1–S4).
//
// A FlatList of requests that loads the next page as you near the end
// (decision A: infinite scroll on top of the API's ?page=N), with a status
// filter and pull to refresh. Anyone can browse; signing in is only needed
// to submit (U17).

import { useInfiniteQuery, type UseInfiniteQueryResult } from "@tanstack/react-query";
import { router } from "expo-router";
import { useMemo, useState } from "react";
import { ActivityIndicator, FlatList, Pressable, ScrollView, StyleSheet, Text, View } from "react-native";

import { fetchRequestPage, statusLabels, type RequestSummary, type StatusFilter } from "@/api/requests";
import { useAuth } from "@/auth/AuthContext";
import { useViewerKey } from "@/auth/useViewerKey";
import { ApiStatus } from "@/components/ApiStatus";
import { AuthStatus } from "@/components/AuthStatus";
import { RefreshProblem } from "@/components/RefreshProblem";
import { StatusBadge } from "@/components/StatusBadge";
import { VoteButton } from "@/components/VoteButton";
import { timeAgo } from "@/format";

// M9, P7: a crash on this screen shows a message, not a red screen.
export { TryAgainBoundary as ErrorBoundary } from "@/components/ScreenErrorBoundary";

// The filter chips, in order. "Active" is the API's default (old decision A).
const filters: { value: StatusFilter; label: string }[] = [
  { value: "active", label: "Active" },
  ...(Object.keys(statusLabels) as (keyof typeof statusLabels)[]).map((status) => ({
    value: status,
    label: statusLabels[status],
  })),
  { value: "all", label: "All" },
];

export default function BoardScreen() {
  const [filter, setFilter] = useState<StatusFilter>("active");
  // True only while a pull to refresh that YOU started is running. The
  // query's own isRefetching is also true for background refreshes (after a
  // submit, say), which showed the spinner unasked (/code-review on PR #7).
  const [pulling, setPulling] = useState(false);
  const { state } = useAuth();
  const viewer = useViewerKey();

  // useInfiniteQuery: TanStack Query's tool for "load page 1, then 2, …".
  // The queryKey identifies this list in the cache: each filter is its own
  // list, and invalidating ["requests"] (after a submit) refreshes them all.
  // M6: each viewer too (V2a), since the rows say whether YOU voted.
  const query = useInfiniteQuery({
    queryKey: ["requests", filter, viewer],
    enabled: viewer !== null, // wait for auth at startup: one fetch, as the right person
    queryFn: ({ pageParam, signal }) => fetchRequestPage(filter, pageParam, signal),
    initialPageParam: 1,
    // undefined means "no more pages": the list stops asking.
    getNextPageParam: (lastPage) => (lastPage.hasMore ? lastPage.page + 1 : undefined),
  });

  // Decision A's catch: votes can change between loading page 1 and page 2,
  // so a request can move and come back on the next page. Drop any id
  // already shown. (One skipped by a move shows after pull to refresh.)
  const requests = useMemo(() => {
    const seen = new Set<number>();
    const all: RequestSummary[] = [];
    for (const page of query.data?.pages ?? []) {
      for (const item of page.items) {
        if (!seen.has(item.id)) {
          seen.add(item.id);
          all.push(item);
        }
      }
    }
    return all;
  }, [query.data]);

  return (
    <FlatList
      testID="board"
      data={requests}
      keyExtractor={(item) => String(item.id)}
      renderItem={({ item }) => <RequestRow request={item} />}
      // There's no header bar on this screen, so iOS insets the list below
      // the status bar and the notch (as FormScreen does, M3).
      contentInsetAdjustmentBehavior="automatic"
      contentContainerStyle={styles.list}
      // Infinite scroll: when the end is within half a screen, load the next page.
      onEndReachedThreshold={0.5}
      onEndReached={() => {
        if (query.hasNextPage && !query.isFetchingNextPage) {
          void query.fetchNextPage();
        }
      }}
      // Pull to refresh: refetches the loaded pages.
      refreshing={pulling}
      onRefresh={async () => {
        setPulling(true);
        await query.refetch();
        setPulling(false);
      }}
      ListHeaderComponent={
        <View style={styles.header}>
          <Text accessibilityRole="header" style={styles.title}>
            Feature Tracker
          </Text>
          <Text style={styles.subtitle}>Feature requests, on your phone.</Text>
          <ApiStatus />
          <AuthStatus />
          {state.status === "signedIn" ? (
            <Pressable accessibilityRole="button" style={styles.newButton} onPress={() => router.push("/requests/new")}>
              <Text style={styles.newButtonText}>New request</Text>
            </Pressable>
          ) : null}
          <FilterChips value={filter} onChange={setFilter} />
          {query.isRefetchError && <RefreshProblem onRetry={() => void query.refetch()} />}
        </View>
      }
      ListEmptyComponent={<EmptyState query={query} filter={filter} />}
      ListFooterComponent={<Footer query={query} />}
    />
  );
}

function FilterChips({ value, onChange }: { value: StatusFilter; onChange: (filter: StatusFilter) => void }) {
  return (
    <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.chips}>
      {filters.map((option) => {
        const selected = option.value === value;
        return (
          <Pressable
            key={option.value}
            accessibilityRole="button"
            accessibilityState={{ selected }} // VoiceOver says "selected"
            style={[styles.chip, selected && styles.chipSelected]}
            onPress={() => onChange(option.value)}
          >
            <Text style={[styles.chipText, selected && styles.chipTextSelected]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </ScrollView>
  );
}

function RequestRow({ request }: { request: RequestSummary }) {
  return (
    <View style={styles.row}>
      <Pressable
        accessibilityRole="button"
        style={styles.rowMain}
        onPress={() => router.push({ pathname: "/requests/[id]", params: { id: request.id } })}
      >
        <Text style={styles.rowTitle}>{request.title}</Text>
        <View style={styles.rowMeta}>
          <StatusBadge status={request.status} />
          <Text style={styles.metaText}>
            {request.authorName} · {timeAgo(request.createdAt)}
          </Text>
        </View>
      </Pressable>
      {/* Beside the row, not inside its Pressable: tapping the vote button
          votes, and doesn't also open the request. */}
      <VoteButton
        requestId={request.id}
        voteCount={request.voteCount}
        hasVoted={request.hasVoted}
        status={request.status}
      />
    </View>
  );
}

// Below the last row: a spinner while the next page loads, or, if loading it
// failed, a message and Retry. Without this, a failed page 2 looked like
// the end of the list (/code-review on PR #7).
function Footer({ query }: { query: UseInfiniteQueryResult<unknown> }) {
  if (query.isFetchingNextPage) {
    return <ActivityIndicator style={styles.footer} />;
  }
  if (query.isFetchNextPageError) {
    return (
      <View style={styles.empty}>
        <Text style={styles.problem}>Couldn&apos;t load more requests.</Text>
        <Pressable accessibilityRole="button" onPress={() => void query.fetchNextPage()}>
          <Text style={styles.link}>Retry</Text>
        </Pressable>
      </View>
    );
  }
  return null;
}

// M9, P5: what an empty list says, per filter. A filter names itself, so an
// empty "Shipped" doesn't read like an empty board.
const emptyText: Record<StatusFilter, string> = {
  active: "No active requests.",
  all: "No requests yet.",
  open: "No open requests.",
  planned: "Nothing planned yet.",
  in_progress: "Nothing in progress.",
  shipped: "Nothing shipped yet.",
  declined: "Nothing declined.",
};

function EmptyState({ query, filter }: { query: UseInfiniteQueryResult<unknown>; filter: StatusFilter }) {
  const { state } = useAuth();
  if (query.isPending) {
    return <ActivityIndicator style={styles.footer} />;
  }
  // Only when nothing has loaded yet: a failed refresh of an empty list says
  // so in the header instead (/code-review on PR #12, finding 4).
  if (query.isLoadingError) {
    return (
      <View style={styles.empty}>
        <Text style={styles.problem}>Couldn&apos;t load requests.</Text>
        <Pressable accessibilityRole="button" onPress={() => void query.refetch()}>
          <Text style={styles.link}>Retry</Text>
        </Pressable>
      </View>
    );
  }
  // Active and All are where a new request would show: offer to add one.
  // (Not while auth is unsettled: you may well be signed in, P1.)
  const invite = filter === "active" || filter === "all";
  return (
    <View style={styles.empty}>
      <Text style={styles.metaText}>{emptyText[filter]}</Text>
      {invite && state.status === "signedIn" && (
        <Pressable accessibilityRole="button" onPress={() => router.push("/requests/new")}>
          <Text style={styles.link}>Submit a request</Text>
        </Pressable>
      )}
      {invite && state.status === "signedOut" && (
        <Pressable accessibilityRole="button" onPress={() => router.push("/sign-in")}>
          <Text style={styles.link}>Sign in to submit one</Text>
        </Pressable>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  list: { paddingBottom: 32 },
  header: { padding: 24, paddingBottom: 8, gap: 8, alignItems: "center" },
  title: { fontSize: 32, fontWeight: "700" },
  subtitle: { fontSize: 16, color: "#666" },
  newButton: { backgroundColor: "#208AEF", borderRadius: 8, paddingVertical: 10, paddingHorizontal: 20, marginTop: 8 },
  newButtonText: { color: "#fff", fontSize: 16, fontWeight: "600" },
  chips: { gap: 8, paddingVertical: 12 },
  chip: { borderWidth: 1, borderColor: "#ccc", borderRadius: 16, paddingHorizontal: 12, paddingVertical: 6 },
  chipSelected: { backgroundColor: "#208AEF", borderColor: "#208AEF" },
  chipText: { fontSize: 14 },
  chipTextSelected: { color: "#fff", fontWeight: "600" },
  row: {
    flexDirection: "row",
    alignItems: "flex-start",
    gap: 12,
    paddingHorizontal: 24,
    paddingVertical: 14,
    borderBottomWidth: StyleSheet.hairlineWidth,
    borderColor: "#ddd",
  },
  rowMain: { flex: 1, gap: 6 },
  rowTitle: { fontSize: 17, fontWeight: "600" },
  rowMeta: { flexDirection: "row", alignItems: "center", gap: 8, flexWrap: "wrap" },
  metaText: { fontSize: 13, color: "#666" },
  empty: { alignItems: "center", padding: 24, gap: 8, textAlign: "center" },
  problem: { color: "#b42318", fontSize: 15 },
  link: { color: "#208AEF", fontSize: 15, fontWeight: "600" },
  footer: { padding: 24 },
});
