// "Are you sure?" before anything is deleted (M8, A6). Deleting can't be undone.
//
// React Native's Alert.alert shows the phone's own dialog: on iOS, a
// centered alert with a red "Delete" button (style "destructive"). It takes
// callbacks, not a promise, so this wraps it: `await confirmDelete(...)` is
// true only if Delete was tapped. The Next.js comparison: `confirm()` in the
// browser, which returned true or false directly.

import { Alert } from "react-native";

export function confirmDelete(title: string, message: string): Promise<boolean> {
  return new Promise((resolve) => {
    Alert.alert(
      title,
      message,
      [
        { text: "Cancel", style: "cancel", onPress: () => resolve(false) },
        { text: "Delete", style: "destructive", onPress: () => resolve(true) },
      ],
      // Android can dismiss an alert by tapping outside it: that's a Cancel.
      { cancelable: true, onDismiss: () => resolve(false) },
    );
  });
}
