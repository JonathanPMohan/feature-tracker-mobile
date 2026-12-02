// The root layout: it wraps every screen, like app/layout.tsx in Next.js.
// <Stack> is a navigator. Opening a screen pushes it on top with the iOS
// slide-in animation, and the back button or swipe pops it.
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { Stack } from "expo-router";
import { useState } from "react";

import { AuthProvider } from "@/auth/AuthContext";

export default function RootLayout() {
  // M5: TanStack Query's cache, shared by every screen. useState keeps the
  // same QueryClient for the app's whole life (a new one on every render
  // would throw the cache away).
  const [queryClient] = useState(
    () =>
      new QueryClient({
        defaultOptions: {
          // Data counts as fresh for 30 seconds: going back to the board
          // doesn't refetch it every time. Pull to refresh always does.
          queries: { staleTime: 30_000 },
        },
      }),
  );

  return (
    <QueryClientProvider client={queryClient}>
      {/* M3: every screen can ask useAuth() who's signed in. */}
      <AuthProvider>
        <Stack>
          {/* The board draws its own title, so its header is hidden.
              Other screens show a header with their title and a back button. */}
          <Stack.Screen name="index" options={{ headerShown: false }} />
          <Stack.Screen name="sign-in" options={{ title: "Sign in" }} />
          <Stack.Screen name="sign-up" options={{ title: "Sign up" }} />
          <Stack.Screen name="requests/[id]" options={{ title: "Request" }} />
          <Stack.Screen name="requests/new" options={{ title: "New request" }} />
        </Stack>
      </AuthProvider>
    </QueryClientProvider>
  );
}
