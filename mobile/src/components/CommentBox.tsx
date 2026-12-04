// The comment box under a request (M7, C3, C6, C13).
//
// The key: one per comment you write. It's kept across every failed send,
// so a retry after a dropped connection is recognized by the server as the
// same comment (C12), and replaced only when that comment is saved (or the
// server says the key already saved an earlier version, decision D). The
// Next.js comparison: your old form's hidden submission-key field.

import { useQueryClient } from "@tanstack/react-query";
import { Link } from "expo-router";
import { useRef, useState } from "react";
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from "react-native";

import { addComment, newSubmissionKey, type CommentItem } from "@/api/comments";
import { useAuth } from "@/auth/AuthContext";
import { commentsKey } from "@/components/CommentThread";
import { FormField } from "@/components/FormField";

export function CommentBox({ requestId }: { requestId: number }) {
  const { state, signOut } = useAuth();
  const queryClient = useQueryClient();
  const [text, setText] = useState("");
  const [fieldError, setFieldError] = useState<string | undefined>();
  const [message, setMessage] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  // useState's lazy form: made once, on the first render, not on every one.
  const [submissionKey, setSubmissionKey] = useState(newSubmissionKey);
  // A second tap before React re-renders would still see busy === false, so
  // a ref (updated at once) guards the send. The key makes a double send
  // harmless anyway (C12); this just avoids the extra request.
  const sending = useRef(false);

  // Only a visitor gets the sign-in link (C3). While auth is still loading,
  // or the API couldn't be reached to check your saved tokens, you may well
  // be signed in: offering "Sign in" then would be wrong (/code-review on
  // PR #10, finding 3).
  if (state.status === "loading") {
    return null;
  }
  if (state.status === "unreachable") {
    return <Text style={styles.muted}>Can&apos;t reach the API right now, so comments can&apos;t be sent.</Text>;
  }
  if (state.status !== "signedIn") {
    return (
      <Link href="/sign-in" style={styles.link}>
        Sign in to comment
      </Link>
    );
  }
  // The demo: say why (decision B). The API refuses it anyway (C10).
  if (state.user.isDemo) {
    return <Text style={styles.muted}>The demo account can&apos;t comment. Sign up to join the conversation.</Text>;
  }

  async function send() {
    if (sending.current) {
      return;
    }
    sending.current = true;
    setBusy(true);
    setFieldError(undefined);
    setMessage(undefined);

    const result = await addComment(requestId, text, submissionKey);
    // Released only once the result is fully handled (below): a tap during
    // the thread update would otherwise resend with the old key.
    const done = () => {
      sending.current = false;
      setBusy(false);
    };

    if (result.ok) {
      // Appears at once (C6). The comment is saved on the server now, so:
      //   - a thread reload still running (a 409's, or a refetch on focus)
      //     started BEFORE the save, and would land with the older list and
      //     remove it again: cancel it first;
      //   - if the thread is loaded, add the server's comment, by id, so a
      //     retry the server recognized (200) isn't shown twice;
      //   - if it isn't (still loading, or "Couldn't load"), or a reload was
      //     cancelled, reload it: the server's list now includes the comment.
      // (/code-review on PR #10, finding 1.)
      const key = commentsKey(requestId);
      const reloading = queryClient.isFetching({ queryKey: key }) > 0;
      await queryClient.cancelQueries({ queryKey: key });
      const shown = queryClient.getQueryData<CommentItem[] | null>(key);
      if (Array.isArray(shown) && !shown.some((c) => c.id === result.comment.id)) {
        queryClient.setQueryData(key, [...shown, result.comment]);
      }
      if (!Array.isArray(shown) || reloading) {
        void queryClient.invalidateQueries({ queryKey: key });
      }
      setText("");
      setSubmissionKey(newSubmissionKey()); // the next comment is a new one (C13)
      done();
      return;
    }

    done();
    setFieldError(result.fieldError);
    setMessage(result.message);
    if (result.keyUsed) {
      // 409: an earlier version was saved (its answer was lost). Show the
      // thread as it really is, keep the edited text, and give it a new
      // key, so Send posts the edit as a new comment (C13, decision D).
      void queryClient.invalidateQueries({ queryKey: commentsKey(requestId) });
      setSubmissionKey(newSubmissionKey());
    }
    if (result.signInNeeded) {
      void signOut(); // the session has ended: show the sign-in link (as M6's vote button)
    }
    // Anything else (no network, 429…): the text AND the key are kept, so
    // sending again is a retry of the same comment (C13).
  }

  return (
    <View style={styles.box}>
      {/* No maxLength: it counts UTF-16 units; the API counts characters
          the way Postgres does, and its error shows under the field (M5). */}
      <FormField
        label="Comment"
        value={text}
        onChangeText={setText}
        error={fieldError}
        multiline
        style={styles.input}
        textAlignVertical="top"
      />
      {message !== undefined && (
        <Text style={styles.problem} accessibilityRole="alert">
          {message}
        </Text>
      )}
      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Send comment"
        style={[styles.button, busy && styles.disabled]}
        disabled={busy}
        // void: start sending, don't hand the promise to the press handler.
        onPress={() => void send()}
      >
        {busy ? <ActivityIndicator color="#fff" /> : <Text style={styles.buttonText}>Send</Text>}
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  box: { gap: 10 },
  input: { minHeight: 90 },
  muted: { fontSize: 14, color: "#666" },
  link: { color: "#208AEF", fontSize: 15, fontWeight: "600" },
  problem: { color: "#b42318", fontSize: 14 },
  button: { backgroundColor: "#208AEF", borderRadius: 8, paddingVertical: 12, alignItems: "center" },
  buttonText: { color: "#fff", fontSize: 16, fontWeight: "600" },
  disabled: { opacity: 0.5 },
});
