// The submit form: route /requests/new (M5, S7–S11).

import { useQueryClient } from "@tanstack/react-query";
import { Link, router } from "expo-router";
import { useState } from "react";
import { ActivityIndicator, Pressable, StyleSheet, Text } from "react-native";

import { submitRequest } from "@/api/requests";
import { useAuth } from "@/auth/AuthContext";
import { FormField } from "@/components/FormField";
import { FormScreen } from "@/components/FormScreen";

// M9, P7: a crash on this screen shows a message, not a red screen.
export { ErrorBoundary } from "@/components/ScreenErrorBoundary";

export default function NewRequestScreen() {
  const { state } = useAuth();
  const queryClient = useQueryClient();
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [message, setMessage] = useState<string | undefined>();
  const [signInNeeded, setSignInNeeded] = useState(false);
  const [busy, setBusy] = useState(false);

  // A visitor sees a way to sign in instead of a form they can't send (S7).
  // The API refuses a visitor anyway: this is a convenience, not the rule.
  if (state.status !== "signedIn" || signInNeeded) {
    return (
      <FormScreen>
        <Text style={styles.text}>Sign in to submit a request.</Text>
        <Link href="/sign-in" style={styles.link}>
          Sign in
        </Link>
      </FormScreen>
    );
  }

  async function submit() {
    setBusy(true);
    setMessage(undefined);
    setFieldErrors({});
    // The API checks everything (S8, S12); the app shows what it says.
    const result = await submitRequest(title, description);

    if (result.ok) {
      // `busy` stays true: the button stays disabled until this screen is
      // gone. Re-enabling it here let a second tap create a duplicate
      // while the board refreshed (/code-review on PR #7).
      //
      // S11: every cached board list is now out of date. Invalidating
      // ["requests"] marks them all stale so the board refetches. `void`:
      // don't wait for that before moving on.
      void queryClient.invalidateQueries({ queryKey: ["requests"] });
      // replace, not push: Back from the new request goes to the board,
      // not back to an emptied form.
      router.replace({ pathname: "/requests/[id]", params: { id: result.id } });
      return;
    }
    setBusy(false);
    setFieldErrors(result.fieldErrors);
    setMessage(result.message);
    if (result.signInNeeded) {
      setSignInNeeded(true); // the session ended: show the sign-in prompt
    }
  }

  return (
    <FormScreen>
      {/* No maxLength: it counts UTF-16 units, so 61 emoji would hit "120"
          and could be cut mid-emoji. The API counts characters properly and
          its error shows under the field (/code-review on PR #7). */}
      <FormField label="Title" value={title} onChangeText={setTitle} error={fieldErrors.title} />
      <FormField
        label="Description"
        value={description}
        onChangeText={setDescription}
        error={fieldErrors.description}
        multiline
        style={styles.description}
        textAlignVertical="top"
      />

      {message !== undefined && (
        <Text style={styles.message} accessibilityRole="alert">
          {message}
        </Text>
      )}

      <Pressable accessibilityRole="button" style={[styles.button, busy && styles.disabled]} disabled={busy} onPress={submit}>
        {busy ? <ActivityIndicator color="#fff" /> : <Text style={styles.buttonText}>Submit</Text>}
      </Pressable>
    </FormScreen>
  );
}

const styles = StyleSheet.create({
  text: { fontSize: 16 },
  link: { color: "#208AEF", fontSize: 16, fontWeight: "600" },
  description: { minHeight: 140 },
  message: { color: "#b42318", fontSize: 14 },
  button: { backgroundColor: "#208AEF", borderRadius: 8, paddingVertical: 14, alignItems: "center" },
  buttonText: { color: "#fff", fontSize: 16, fontWeight: "600" },
  disabled: { opacity: 0.5 },
});
