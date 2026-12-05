// Any address that matches no screen (M9, P6): Expo Router's "+not-found"
// file convention, like not-found.tsx in Next.js. Without it, Expo Router
// shows its own "Unmatched Route" developer screen.

import { ScreenMessage } from "@/components/ScreenMessage";

// M9, P7: a crash on this screen shows a message, not a red screen.
export { ErrorBoundary } from "@/components/ScreenErrorBoundary";

export default function NotFoundScreen() {
  return <ScreenMessage title="This page doesn't exist." backToBoard />;
}
