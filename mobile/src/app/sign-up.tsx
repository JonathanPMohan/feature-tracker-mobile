// The sign-up screen: route /sign-up (M3, U1 and U17).

import { router } from "expo-router";
import { useState } from "react";
import { ActivityIndicator, Pressable, StyleSheet, Text } from "react-native";

import { useAuth } from "@/auth/AuthContext";
import { FormField } from "@/components/FormField";
import { FormScreen } from "@/components/FormScreen";

// M9, P7: a crash on this screen shows a message, not a red screen.
export { ErrorBoundary } from "@/components/ScreenErrorBoundary";

export default function SignUpScreen() {
  const { signUp } = useAuth();
  const [displayName, setDisplayName] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [message, setMessage] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);

  async function submit() {
    setBusy(true);
    setMessage(undefined);
    setFieldErrors({});
    // The API checks everything (U1); the app just shows what it says.
    // Checking in the app too would be a convenience, never the rule.
    const result = await signUp(email, password, displayName);
    setBusy(false);
    if (result.ok) {
      // Registering signs you in (the API returns tokens), so go home:
      // dismissTo pops sign-up AND sign-in off the stack, back to the Home
      // screen that's already there.
      router.dismissTo("/");
    } else {
      setFieldErrors(result.fieldErrors);
      setMessage(result.message);
    }
  }

  return (
    // FormScreen: below the glass header, above the keyboard (see its comments).
    <FormScreen>
      <FormField
        label="Display name"
        value={displayName}
        onChangeText={setDisplayName}
        error={fieldErrors.displayName}
        textContentType="name"
        autoComplete="name"
        // No maxLength: it counts UTF-16 units, not characters (see the
        // submit form). The API's 50-character error shows under the field.
      />
      <FormField
        label="Email"
        value={email}
        onChangeText={setEmail}
        error={fieldErrors.email}
        autoCapitalize="none"
        autoCorrect={false}
        keyboardType="email-address"
        textContentType="emailAddress"
        autoComplete="email"
      />
      <FormField
        label="Password (at least 8 characters)"
        value={password}
        onChangeText={setPassword}
        error={fieldErrors.password}
        secureTextEntry
        textContentType="newPassword" // iOS offers to generate a strong one
        autoComplete="new-password"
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
        onPress={submit}
      >
        {busy ? <ActivityIndicator color="#fff" /> : <Text style={styles.buttonText}>Create account</Text>}
      </Pressable>
    </FormScreen>
  );
}

const styles = StyleSheet.create({
  message: { color: "#b42318", fontSize: 14 },
  button: { backgroundColor: "#208AEF", borderRadius: 8, paddingVertical: 14, alignItems: "center" },
  buttonText: { color: "#fff", fontSize: 16, fontWeight: "600" },
  disabled: { opacity: 0.5 },
});
