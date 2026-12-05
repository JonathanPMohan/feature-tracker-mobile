// M9, P3: tell TanStack Query when the app is "focused".
//
// In a browser, TanStack Query listens for the tab becoming visible and
// refetches stale data (what you had in Next.js without asking). A phone
// app has no window: React Native's AppState says when the app comes back
// to the foreground ("active"), and focusManager passes that on. Queries
// older than their staleTime (30 s, _layout.tsx) then refetch, as on a
// browser tab's focus. TanStack Query's React Native guide shows this.

import { focusManager } from "@tanstack/react-query";
import { useEffect } from "react";
import { AppState, type AppStateStatus } from "react-native";

export function useAppFocus(): void {
  useEffect(() => {
    const subscription = AppState.addEventListener("change", (status: AppStateStatus) => {
      focusManager.setFocused(status === "active");
    });
    return () => subscription.remove();
  }, []);
}
