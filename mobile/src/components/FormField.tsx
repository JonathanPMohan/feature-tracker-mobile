// A labeled text input with its error underneath (U17), shared by the
// sign-in and sign-up screens.

import { StyleSheet, Text, TextInput, View, type TextInputProps } from "react-native";

type Props = TextInputProps & {
  label: string;
  error?: string;
};

export function FormField({ label, error, style, ...inputProps }: Props) {
  return (
    <View style={styles.field}>
      <Text style={styles.label}>{label}</Text>
      <TextInput
        // VoiceOver reads the label, and the error after it if there is one.
        accessibilityLabel={label}
        accessibilityHint={error}
        {...inputProps}
        // A caller's `style` (M5: the description's height) is ADDED after
        // ours, not swapped in for it: later entries in a style array win.
        // Spreading inputProps after our own style would have replaced the
        // border and padding entirely.
        style={[styles.input, error !== undefined && styles.inputError, style]}
      />
      {error !== undefined && <Text style={styles.error}>{error}</Text>}
    </View>
  );
}

const styles = StyleSheet.create({
  field: { gap: 4 },
  label: { fontSize: 14, fontWeight: "600" },
  input: {
    borderWidth: 1,
    borderColor: "#ccc",
    borderRadius: 8,
    paddingHorizontal: 12,
    paddingVertical: 10,
    fontSize: 16,
  },
  inputError: { borderColor: "#b42318" },
  error: { color: "#b42318", fontSize: 13 },
});
