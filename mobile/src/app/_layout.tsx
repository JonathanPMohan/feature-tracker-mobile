// The root layout: it wraps every screen, like app/layout.tsx in Next.js.
// <Stack> is a navigator. Opening a screen pushes it on top with the iOS
// slide-in animation, and the back button or swipe pops it.
import { Stack } from "expo-router";

import { AuthProvider } from "@/auth/AuthContext";

export default function RootLayout() {
  return (
    // M3: every screen can ask useAuth() who's signed in.
    <AuthProvider>
      <Stack>
        {/* The home screen draws its own title, so its header is hidden.
            Other screens show a header with their title and a back button. */}
        <Stack.Screen name="index" options={{ headerShown: false }} />
        <Stack.Screen name="sign-in" options={{ title: "Sign in" }} />
        <Stack.Screen name="sign-up" options={{ title: "Sign up" }} />
      </Stack>
    </AuthProvider>
  );
}
