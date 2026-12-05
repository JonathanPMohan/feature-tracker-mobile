// GET and POST /requests/{id}/comments (M7), with types generated from the API.

import * as Crypto from "expo-crypto";

import { apiFetch, describeFetchError, readFieldErrors, readProblemDetail, SignedOutError } from "@/api/client";
import { ApiError } from "@/api/requests";
import type { components } from "@/api/schema";

export type CommentItem = components["schemas"]["CommentItem"];

/**
 * A new submission key: one per comment you write (C13). A random v4 UUID
 * from expo-crypto, which uses the phone's secure random source. The same
 * key on a retry tells the API "this is the same comment as before" (C12).
 */
export function newSubmissionKey(): string {
  return Crypto.randomUUID();
}

/** GET /requests/{id}/comments: the thread, oldest first (C1), or null if there's no such request. */
export async function fetchComments(requestId: number, signal?: AbortSignal): Promise<CommentItem[] | null> {
  const response = await apiFetch(`/requests/${requestId}/comments`, { signal }); // cancellable (PR #12, finding 5)
  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new ApiError(response.status);
  }
  return ((await response.json()) as components["schemas"]["CommentList"]).items;
}

export type AddCommentResult =
  | { ok: true; comment: CommentItem }
  | {
      ok: false;
      message?: string; // shown under the box
      fieldError?: string; // the body's own error (C5)
      signInNeeded?: boolean; // the session has ended
      keyUsed?: boolean; // 409: this key already saved an earlier version (decision D)
    };

/**
 * POST /requests/{id}/comments. Every refusal comes back as a result, never
 * an exception, like M5's submitRequest. 201 (new) and 200 (a retry the
 * server recognized) are both success: the comment is saved either way.
 */
export async function addComment(requestId: number, body: string, submissionKey: string): Promise<AddCommentResult> {
  let response: Response;
  try {
    response = await apiFetch(`/requests/${requestId}/comments`, {
      method: "POST",
      body: JSON.stringify({ body, submissionKey }),
    });
  } catch (error) {
    if (error instanceof SignedOutError) {
      return { ok: false, message: error.message, signInNeeded: true };
    }
    // No answer: maybe it was saved, maybe not. The box keeps the key, so
    // sending again can't post it twice (C13).
    return { ok: false, message: describeFetchError(error) };
  }

  switch (response.status) {
    case 200:
    case 201:
      return { ok: true, comment: (await response.json()) as CommentItem };
    case 400: {
      const errors = await readFieldErrors(response);
      return errors.body !== undefined
        ? { ok: false, fieldError: errors.body }
        : { ok: false, message: "Couldn't send your comment. Try again." };
    }
    case 401:
      return { ok: false, message: "Sign in to comment.", signInNeeded: true };
    case 404:
      return { ok: false, message: "This request no longer exists." };
    case 409:
      return {
        ok: false,
        keyUsed: true,
        message: await readProblemDetail(response, "Your earlier version of this comment was already posted."),
      };
    default: // 403 (the demo: the API's reason) and 429 ("Try again in N minutes.")
      return { ok: false, message: await readProblemDetail(response, "Couldn't send your comment. Try again.") };
  }
}
