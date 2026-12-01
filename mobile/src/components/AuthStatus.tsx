// "Signed in as Ann · admin" and Sign out, or a Sign in link (M3, U20).
// Signing in is never required just to look (U17): this only offers it.

import { Link } from "expo-router";
import { Pressable, StyleSheet, Text, View } from "react-native";

import { useAuth } from "@/auth/AuthContext";

export function AuthStatus() {
  const { state, signOut, retry } = useAuth();

  if (state.status === "loading") {
    return null; // a moment at startup while saved tokens are checked
  }

  if (state.status === "unreachable") {
    // Saved tokens, but the API couldn't be asked about them. Not "signed
    // out": the tokens are kept, and Retry asks again (/code-review on PR #5).
    return (
      <View style={styles.row}>
        <Text style={styles.message}>{state.message}</Text>
        <Pressable accessibilityRole="button" onPress={retry}>
          <Text style={styles.link}>Retry</Text>
        </Pressable>
      </View>
    );
  }

  if (state.status === "signedOut") {
    return (
      <View style={styles.row}>
        {state.message !== undefined && <Text style={styles.message}>{state.message}</Text>}
        <Link href="/sign-in" style={styles.link}>
          Sign in
        </Link>
      </View>
    );
  }

  const { user } = state;
  // The tag after the name: admins and the demo account are labeled.
  const tag = user.isDemo ? " · demo" : user.role === "admin" ? " · admin" : "";

  return (
    <View style={styles.row}>
      <Text style={styles.text}>
        Signed in as {user.displayName}
        {tag}
      </Text>
      <Pressable accessibilityRole="button" onPress={signOut}>
        <Text style={styles.link}>Sign out</Text>
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  row: { marginTop: 24, alignItems: "center", gap: 8 },
  text: { fontSize: 15 },
  message: { fontSize: 14, color: "#b42318", textAlign: "center" },
  link: { fontSize: 15, color: "#208AEF", fontWeight: "600" },
});
