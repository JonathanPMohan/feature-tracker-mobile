// PUT and DELETE /requests/{id}/vote (M6), and keeping every cached copy of
// a request's count in step.

import type { InfiniteData, QueryClient } from "@tanstack/react-query";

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
type VoteState = { voteCount: number; hasVoted: boolean };

/**
 * Applies a change to one request wherever it's cached: every board list
 * (each filter, each page) and its own page. A board row and a request's
 * page show the same count, so they must change together.
 */
export function updateVoteInCaches(
  queryClient: QueryClient,
  requestId: number,
  change: (current: VoteState) => VoteState,
): void {
  // Every board list: keys ["requests", filter, viewer].
  queryClient.setQueriesData<InfiniteData<RequestPage>>({ queryKey: ["requests"] }, (data) =>
    data
      ? {
          ...data,
          pages: data.pages.map((page) => ({
            ...page,
            items: page.items.map((item) => (item.id === requestId ? { ...item, ...change(item) } : item)),
          })),
        }
      : data,
  );
  // The request's own page: keys ["request", id, viewer].
  queryClient.setQueriesData<RequestDetail | null>({ queryKey: ["request", requestId] }, (data) =>
    data ? { ...data, ...change(data) } : data,
  );
}
