// The admin endpoints (M8): PATCH /requests/{id}/status, DELETE /requests/{id},
// DELETE /comments/{id}. Every answer becomes a result, never an exception,
// like M5's submitRequest and M7's addComment.

import { apiFetch, describeFetchError, readFieldErrors, readProblemDetail, SignedOutError } from "@/api/client";
import type { RequestDetail, RequestStatus } from "@/api/requests";

export type AdminResult<T = undefined> =
  | { ok: true; value: T }
  | { ok: false; message: string; signInNeeded?: boolean };

// The refusals the three endpoints share. `gone` is what a 404 means here.
async function refusal(response: Response, gone: string): Promise<{ ok: false; message: string; signInNeeded?: boolean }> {
  switch (response.status) {
    case 401:
      return { ok: false, message: "Sign in again to do this.", signInNeeded: true };
    case 404:
      return { ok: false, message: gone };
    default: // 403: the API's reason (only admins may)
      return { ok: false, message: await readProblemDetail(response, "Couldn't do that. Try again.") };
  }
}

// The API's answer, or why there wasn't one (no network, the session ended).
type Sent = { response: Response } | { failed: { ok: false; message: string; signInNeeded?: boolean } };

async function send(path: string, init: RequestInit): Promise<Sent> {
  try {
    return { response: await apiFetch(path, init) };
  } catch (error) {
    if (error instanceof SignedOutError) {
      return { failed: { ok: false, message: error.message, signInNeeded: true } };
    }
    return { failed: { ok: false, message: describeFetchError(error) } };
  }
}

/** PATCH /requests/{id}/status: resolves with the request as it now is (A3). */
export async function setStatus(requestId: number, status: RequestStatus): Promise<AdminResult<RequestDetail>> {
  const sent = await send(`/requests/${requestId}/status`, { method: "PATCH", body: JSON.stringify({ status }) });
  if ("failed" in sent) {
    return sent.failed;
  }
  const { response } = sent;
  if (response.ok) {
    return { ok: true, value: (await response.json()) as RequestDetail };
  }
  if (response.status === 400) {
    const errors = await readFieldErrors(response);
    return { ok: false, message: errors.status ?? "That isn't a status." };
  }
  return refusal(response, "This request no longer exists.");
}

/**
 * DELETE /requests/{id} or /comments/{id}. A 404 counts as success:
 * another admin (or a double-tap) deleted it first, so it's gone either way
 * (decision E: the API can't tell "already deleted" from "never existed",
 * but the app only ever deletes what it was just showing).
 */
export async function deleteRequest(requestId: number): Promise<AdminResult> {
  return deleteAt(`/requests/${requestId}`);
}

export async function deleteComment(commentId: number): Promise<AdminResult> {
  return deleteAt(`/comments/${commentId}`);
}

async function deleteAt(path: string): Promise<AdminResult> {
  const sent = await send(path, { method: "DELETE" });
  if ("failed" in sent) {
    return sent.failed;
  }
  const { response } = sent;
  if (response.ok || response.status === 404) {
    return { ok: true, value: undefined };
  }
  return refusal(response, "Already deleted.");
}
