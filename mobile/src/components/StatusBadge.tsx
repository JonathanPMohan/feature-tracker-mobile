// A request's status as a small colored label.

import { StyleSheet, Text } from "react-native";

import { statusLabels, type RequestStatus } from "@/api/requests";

const colors: Record<RequestStatus, string> = {
  open: "#208AEF",
  planned: "#7A5AF8",
  in_progress: "#DC6803",
  shipped: "#039855",
  declined: "#667085",
};

export function StatusBadge({ status }: { status: RequestStatus }) {
  return <Text style={[styles.badge, { color: colors[status], borderColor: colors[status] }]}>{statusLabels[status]}</Text>;
}

const styles = StyleSheet.create({
  badge: {
    fontSize: 12,
    fontWeight: "600",
    borderWidth: 1,
    borderRadius: 10,
    paddingHorizontal: 8,
    paddingVertical: 2,
    overflow: "hidden",
    alignSelf: "flex-start",
  },
});
