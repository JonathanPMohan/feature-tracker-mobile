// A whole screen's message: "doesn't exist", "couldn't load", "something
// went wrong" (M9, P6, P7), with the way out: Retry, and/or back to the board.
//
// It uses nothing but expo-router's `router`, no app context (auth, the
// query cache), because the error boundary (P7) shows it when the root
// layout itself has failed, outside those providers.

import { router } from "expo-router";
import { Pressable, StyleSheet, Text, View } from "react-native";

type Props = {
  title: string;
  detail?: string;
  /** Shown as a button: "Retry" by default. */
  onRetry?: () => void;
  retryLabel?: string;
  /** A "Back to the board" button. */
  backToBoard?: boolean;
};

export function ScreenMessage({ title, detail, onRetry, retryLabel = "Retry", backToBoard = false }: Props) {
  return (
    <View style={styles.container}>
      <Text style={styles.title} accessibilityRole="header">
        {title}
      </Text>
      {detail !== undefined && <Text style={styles.detail}>{detail}</Text>}
      {onRetry !== undefined && (
        <Pressable accessibilityRole="button" style={styles.button} onPress={onRetry}>
          <Text style={styles.buttonText}>{retryLabel}</Text>
        </Pressable>
      )}
      {backToBoard && (
        <Pressable accessibilityRole="button" style={styles.button} onPress={() => router.dismissTo("/")}>
          <Text style={styles.buttonText}>Back to the board</Text>
        </Pressable>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  container: { flex: 1, padding: 32, alignItems: "center", justifyContent: "center", gap: 12 },
  title: { fontSize: 18, fontWeight: "600", textAlign: "center" },
  detail: { fontSize: 15, color: "#666", textAlign: "center" },
  button: { borderWidth: 1, borderColor: "#208AEF", borderRadius: 8, paddingVertical: 10, paddingHorizontal: 20 },
  buttonText: { color: "#208AEF", fontSize: 16, fontWeight: "600" },
});
