// M9 (the P2 check on the iPhone): a refresh failed, but older data is on
// screen. Keep it, and say so: before this, a failed pull to refresh just
// stopped the spinner, and the old data looked current.

import { Pressable, StyleSheet, Text, View } from "react-native";

export function RefreshProblem({ onRetry }: { onRetry: () => void }) {
  return (
    <View style={styles.row} accessibilityRole="alert">
      <Text style={styles.text}>Couldn&apos;t refresh. Showing what was loaded earlier.</Text>
      <Pressable accessibilityRole="button" onPress={onRetry}>
        <Text style={styles.link}>Retry</Text>
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  row: { flexDirection: "row", flexWrap: "wrap", alignItems: "center", justifyContent: "center", gap: 8 },
  text: { fontSize: 14, color: "#b42318", textAlign: "center" },
  link: { color: "#208AEF", fontSize: 14, fontWeight: "600" },
});
