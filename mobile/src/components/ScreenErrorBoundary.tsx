// M9, P7: what a crash shows, instead of a red screen (development) or the
// app closing (a release build). Like error.tsx in Next.js.
//
// Expo Router uses an `ErrorBoundary` exported from a route file for that
// screen, and keeps the navigator (the header, its back button) on screen
// around it. Each route re-exports one of these:
//   export { ErrorBoundary } from "@/components/ScreenErrorBoundary";
// The root layout has a last resort too, for when the layout itself fails:
// that one replaces the navigator, so it can only try again.
//
// The error's text is never shown: it may mean nothing to the reader, or
// say too much. In development it's still in the console.

import type { ErrorBoundaryProps } from "expo-router";

import { ScreenMessage } from "@/components/ScreenMessage";

const title = "Something went wrong.";

/** For a screen: try again, or go back to the board. */
export function ErrorBoundary({ retry }: ErrorBoundaryProps) {
  return (
    <ScreenMessage
      title={title}
      detail="Try again, or go back to the board."
      onRetry={() => void retry()}
      retryLabel="Try again"
      backToBoard
    />
  );
}

/** For the board itself, and the root layout: there's nowhere to go back to. */
export function TryAgainBoundary({ retry }: ErrorBoundaryProps) {
  return <ScreenMessage title={title} onRetry={() => void retry()} retryLabel="Try again" />;
}
