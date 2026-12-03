// PUT and DELETE /requests/{id}/vote (M6), and keeping every cached copy of
// a request's count in step.

import type { InfiniteData, QueryClient, QueryFilters, QueryKey } from "@tanstack/react-query";

import { apiFetch, describeFetchError, readProblemDetail, SignedOutError } from "@/api/client";
import type { RequestDetail, RequestPage } from "@/api/requests";
import type { components } from "@/api/schema";

export type VoteResponse = components["schemas"]["VoteResponse"];

/** A refused or failed vote, with the message to show (V5). */
export class VoteError extends Error {
  constructor(
    message: string,
    readonly signInNeeded = false,
  ) {
    super(message);
    this.name = "VoteError";
  }
}

/**
 * "Set my vote to yes" (PUT) or "to no" (DELETE): never "flip it" (V4).
 * Resolves with the server's answer, or throws a VoteError with the message
 * to show, so TanStack Query's onError can put the count back.
 */
export async function setVote(requestId: number, voted: boolean): Promise<VoteResponse> {
  let response: Response;
  try {
    response = await apiFetch(`/requests/${requestId}/vote`, { method: voted ? "PUT" : "DELETE" });
  } catch (error) {
    if (error instanceof SignedOutError) {
      throw new VoteError(error.message, true);
    }
    throw new VoteError(describeFetchError(error));
  }

  if (response.ok) {
    return (await response.json()) as VoteResponse;
  }
  switch (response.status) {
    case 401:
      throw new VoteError("Sign in to vote.", true);
    case 404:
      throw new VoteError("This request no longer exists.");
    default: // 403 (the API's reason: demo, or voting closed) and 429 ("Try again in 1 minute.")
      throw new VoteError(await readProblemDetail(response, "Couldn't save your vote. Try again."));
  }
}

/** The part of a request a vote changes. */
export type VoteState = { voteCount: number; hasVoted: boolean };

/**
 * "Set my vote to `voted`" applied to one cached copy (V4, on the phone).
 * The count moves only if this copy's hasVoted actually changes: a copy
 * that already says "voted" (loaded after an earlier vote elsewhere) is
 * left alone, instead of counting the vote twice (/code-review on PR #8,
 * finding 4). Returns `current` itself when nothing changes.
 */
export function withVote(current: VoteState, voted: boolean): VoteState {
  return current.hasVoted === voted
    ? current
    : { voteCount: current.voteCount + (voted ? 1 : -1), hasVoted: voted };
}

/**
 * The cache entries ONE viewer's screens read a request from: their board
 * lists (keys ["requests", filter, viewer], any filter) and the request's
 * own page (["request", id, viewer]). Never another account's or the
 * visitor's copies: hasVoted is about the viewer (V2a; /code-review on
 * PR #8, finding 1).
 */
export function viewerEntries(requestId: number, viewer: string): QueryFilters[] {
  return [
    { predicate: (query) => query.queryKey[0] === "requests" && query.queryKey[2] === viewer },
    { queryKey: ["request", requestId, viewer], exact: true },
  ];
}

/** Only the entries with these hashes (Query.queryHash): to undo exactly what was changed. */
export function entriesByHash(hashes: string[]): QueryFilters[] {
  const wanted = new Set(hashes);
  return [{ predicate: (query) => wanted.has(query.queryHash) }];
}

// One request inside one entry's data: a board list (pages of rows) or a
// request's page. Returns `data` itself when the change changed nothing.
function changeEntry(
  key: QueryKey,
  data: unknown,
  requestId: number,
  change: (current: VoteState) => VoteState,
): unknown {
  if (data === undefined || data === null) {
    return data;
  }
  const apply = <T extends VoteState>(item: T): T => {
    const next = change(item);
    return next === item ? item : { ...item, ...next };
  };

  if (key[0] === "requests") {
    const board = data as InfiniteData<RequestPage>;
    let touched = false;
    const pages = board.pages.map((page) => {
      const items = page.items.map((item) => {
        if (item.id !== requestId) {
          return item;
        }
        const next = apply(item);
        touched ||= next !== item;
        return next;
      });
      return { ...page, items };
    });
    return touched ? { ...board, pages } : data;
  }
  return apply(data as RequestDetail);
}

/**
 * Applies a change to one request in every entry the filters match. A
 * board row and a request's page show the same count, so they change
 * together. Returns the hashes of the entries that actually changed.
 */
export function updateVoteInCaches(
  queryClient: QueryClient,
  requestId: number,
  filters: QueryFilters[],
  change: (current: VoteState) => VoteState,
): string[] {
  const changed: string[] = [];
  for (const query of filters.flatMap((filter) => queryClient.getQueryCache().findAll(filter))) {
    const before = query.state.data;
    const after = changeEntry(query.queryKey, before, requestId, change);
    if (after !== before) {
      queryClient.setQueryData(query.queryKey, after);
      changed.push(query.queryHash);
    }
  }
  return changed;
}
