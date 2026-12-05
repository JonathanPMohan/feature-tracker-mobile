// The sign-in screen: route /sign-in (M3, U17 and U21).

import { Link, router } from "expo-router";
import { useState } from "react";
import { ActivityIndicator, Pressable, StyleSheet, Text } from "react-native";

import { useAuth } from "@/auth/AuthContext";
import { FormField } from "@/components/FormField";
import { FormScreen } from "@/components/FormScreen";

// M9, P7: a crash on this screen shows a message, not a red screen.
export { ErrorBoundary } from "@/components/ScreenErrorBoundary";

export default function SignInScreen() {
  const { signIn, signInAsDemo, state } = useAuth();

  // Controlled inputs: React state holds what's typed. The values stay put
  // when an error comes back, so nothing has to be typed again (U17).
  // (Your old app needed the action to send them back, because React 19
  // resets forms after an action. A plain TextInput has no such reset.)
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [message, setMessage] = useState<string | undefined>(
    // If the app signed you out (U19), say why.
    state.status === "signedOut" ? state.message : undefined,
  );
  const [busy, setBusy] = useState(false);

  async function run(action: () => ReturnType<typeof signIn>) {
    setBusy(true);
    setMessage(undefined);
    setFieldErrors({});
    const result = await action();
    setBusy(false);
    if (result.ok) {
      // dismissTo pops back to the Home screen already on the stack. Not
      // replace("/"), which swapped this screen for a SECOND Home, so a
      // swipe back showed a stale Home (/code-review on PR #5).
      router.dismissTo("/");
    } else {
      setFieldErrors(result.fieldErrors);
      setMessage(result.message);
    }
  }

  return (
    // FormScreen keeps the fields below iOS 26's glass header and above the
    // keyboard (see its comments: a bug found on the iPhone).
    <FormScreen>
      <FormField
        label="Email"
        value={email}
        onChangeText={setEmail}
        error={fieldErrors.email}
        autoCapitalize="none"
        autoCorrect={false}
        keyboardType="email-address"
        textContentType="emailAddress" // lets iOS offer saved emails
        autoComplete="email"
      />
      <FormField
        label="Password"
        value={password}
        onChangeText={setPassword}
        error={fieldErrors.password}
        secureTextEntry
        textContentType="password" // lets iOS offer saved passwords
        autoComplete="current-password"
      />

      {message !== undefined && (
        <Text style={styles.message} accessibilityRole="alert">
          {message}
        </Text>
      )}

      <Pressable
        accessibilityRole="button"
        style={[styles.button, busy && styles.disabled]}
        disabled={busy}
        onPress={() => run(() => signIn(email, password))}
      >
        {busy ? <ActivityIndicator color="#fff" /> : <Text style={styles.buttonText}>Sign in</Text>}
      </Pressable>

      {/* Decision D: no password needed; the API signs you into the demo. */}
      <Pressable
        accessibilityRole="button"
        style={[styles.secondaryButton, busy && styles.disabled]}
        disabled={busy}
        onPress={() => run(signInAsDemo)}
      >
        <Text style={styles.secondaryText}>Use the demo account</Text>
      </Pressable>

      <Link href="/sign-up" style={styles.link}>
        No account yet? Sign up
      </Link>
    </FormScreen>
  );
}

const styles = StyleSheet.create({
  message: { color: "#b42318", fontSize: 14 },
  button: { backgroundColor: "#208AEF", borderRadius: 8, paddingVertical: 14, alignItems: "center" },
  buttonText: { color: "#fff", fontSize: 16, fontWeight: "600" },
  secondaryButton: { borderColor: "#208AEF", borderWidth: 1, borderRadius: 8, paddingVertical: 14, alignItems: "center" },
  secondaryText: { color: "#208AEF", fontSize: 16, fontWeight: "600" },
  disabled: { opacity: 0.5 },
  link: { color: "#208AEF", textAlign: "center", fontSize: 15 },
});
