// The scrolling container for every form screen (sign in, sign up, and
// later "new request").
//
// Why it exists (a bug found on Jonathan's iPhone in M3): on iOS 26, the
// navigation header is translucent "Liquid Glass" that floats OVER the
// screen (Expo Router's headerTransparent defaults to true there). A plain
// ScrollView starts its content at the very top of the screen, so the first
// field sat underneath the header: visible when dragged, then bounced back.
// Jest can't see this, because it does no real layout.
//
// The fix iOS expects, kept in one place so no form can forget it:
//   contentInsetAdjustmentBehavior="automatic"
//     iOS insets the content below the header (and other bars), while still
//     letting it scroll under the glass. Expo Router's own screens use this.
//   automaticallyAdjustKeyboardInsets
//     when the keyboard opens, iOS insets the content by the keyboard's
//     height, so the lower fields and buttons can scroll into view.
//   keyboardShouldPersistTaps="handled"
//     a tap on a button while the keyboard is up presses the button,
//     instead of only closing the keyboard.

//
// M9, P4: `onRefresh` adds pull to refresh (the request page). The forms
// leave it out, and get none.

import { useState, type ReactNode } from "react";
import { RefreshControl, ScrollView, StyleSheet } from "react-native";

export const FORM_SCREEN_TEST_ID = "form-screen";

type Props = {
  children: ReactNode;
  /** Pull to refresh: the spinner shows until the promise settles. */
  onRefresh?: () => Promise<unknown>;
};

export function FormScreen({ children, onRefresh }: Props) {
  const [refreshing, setRefreshing] = useState(false);
  const refreshControl =
    onRefresh === undefined ? undefined : (
      <RefreshControl
        refreshing={refreshing}
        onRefresh={async () => {
          setRefreshing(true);
          try {
            await onRefresh();
          } finally {
            setRefreshing(false);
          }
        }}
      />
    );

  return (
    <ScrollView
      testID={FORM_SCREEN_TEST_ID}
      refreshControl={refreshControl}
      contentInsetAdjustmentBehavior="automatic"
      automaticallyAdjustKeyboardInsets
      keyboardShouldPersistTaps="handled"
      contentContainerStyle={styles.container}
    >
      {children}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: { padding: 24, gap: 16 },
});
