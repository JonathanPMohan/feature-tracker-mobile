// Calls to the requests endpoints (M5), with types generated from the API.
//
// `components["schemas"]["RequestSummary"]` comes from schema.d.ts, which
// `npm run generate:api` writes from the API's OpenAPI document. If a C#
// record changes (a field renamed, a status added), regenerating changes
// these types, and `npm run typecheck` points at every screen that needs
// updating. Before, a mismatch would only show up at runtime, on the phone.

import { apiFetch, describeFetchError, readFieldErrors, readProblemDetail, SignedOutError } from "@/api/client";
import type { components } from "@/api/schema";

type Schemas = components["schemas"];
export type RequestStatus = Schemas["RequestStatus"];
export type RequestSummary = Schemas["RequestSummary"];
export type RequestDetail = Schemas["RequestDetail"];
export type RequestPage = Schemas["RequestPage"];

/** What the board shows: "active" is the API's default (old decision A). */
export type StatusFilter = "active" | "all" | RequestStatus;

/** How each status is written on screen. */
export const statusLabels: Record<RequestStatus, string> = {
  open: "Open",
  planned: "Planned",
  in_progress: "In progress",
  shipped: "Shipped",
  declined: "Declined",
};

/** Thrown when the API answers with something the screen can't use. */
export class ApiError extends Error {
  constructor(readonly status: number) {
    super(`The API answered ${status}.`);
    this.name = "ApiError";
  }
}

/** GET /requests: one page of the board. */
// M9 (/code-review on PR #12, finding 5): each fetch takes TanStack Query's
// AbortSignal, so cancelling a query (cancelQueries, leaving a screen)
// really stops the request instead of letting it run to the timeout.
export async function fetchRequestPage(filter: StatusFilter, page: number, signal?: AbortSignal): Promise<RequestPage> {
  const params = new URLSearchParams({ page: String(page) });
  if (filter !== "active") {
    params.set("status", filter); // no status means "active" (S4)
  }
  const response = await apiFetch(`/requests?${params}`, { signal });
  if (!response.ok) {
    throw new ApiError(response.status);
  }
  return (await response.json()) as RequestPage;
}

/** GET /requests/{id}: one request, or null if there's no such request (S5). */
export async function fetchRequest(id: number, signal?: AbortSignal): Promise<RequestDetail | null> {
  const response = await apiFetch(`/requests/${id}`, { signal });
  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new ApiError(response.status);
  }
  return (await response.json()) as RequestDetail;
}

export type SubmitResult =
  | { ok: true; id: number }
  | { ok: false; fieldErrors: Record<string, string>; message?: string; signInNeeded?: boolean };

/** POST /requests. Every refusal comes back as a result, never an exception. */
export async function submitRequest(title: string, description: string): Promise<SubmitResult> {
  let response: Response;
  try {
    response = await apiFetch("/requests", {
      method: "POST",
      body: JSON.stringify({ title, description }),
    });
  } catch (error) {
    // The session ended (the refresh failed too, M3's U19): sign in again.
    if (error instanceof SignedOutError) {
      return { ok: false, fieldErrors: {}, message: error.message, signInNeeded: true };
    }
    // No network, or no API address: fetch throws instead of answering.
    // Without this, the form's button spun forever (/code-review on PR #7).
    return { ok: false, fieldErrors: {}, message: describeFetchError(error) };
  }

  switch (response.status) {
    case 201:
      return { ok: true, id: ((await response.json()) as Schemas["CreatedRequest"]).id };
    case 400:
      return { ok: false, fieldErrors: await readFieldErrors(response) };
    case 401:
      return { ok: false, fieldErrors: {}, message: "Sign in to submit a request.", signInNeeded: true };
    case 429: // "Try again in N minutes." (S12)
      return { ok: false, fieldErrors: {}, message: await readProblemDetail(response, "Too many requests. Try again later.") };
    default:
      return { ok: false, fieldErrors: {}, message: await readProblemDetail(response, "Couldn't submit. Try again.") };
  }
}
