// The board's "5 min ago" and "2 votes" (M5, S1).

import { timeAgo, votes } from "@/format";

// A fixed "now", so the test never depends on the real clock.
const now = new Date("2026-12-01T12:00:00Z");
const ago = (seconds: number) => new Date(now.getTime() - seconds * 1000).toISOString();

test.each([
  [0, "just now"],
  [59, "just now"],
  [60, "1 min ago"],
  [59 * 60, "59 min ago"],
  [60 * 60, "1 hour ago"],
  [5 * 60 * 60, "5 hours ago"],
  [24 * 60 * 60, "1 day ago"],
  [3 * 24 * 60 * 60, "3 days ago"],
  [45 * 24 * 60 * 60, "1 month ago"],
  [400 * 24 * 60 * 60, "1 year ago"],
  [-120, "just now"], // a time slightly in the future (clocks differ): never "-2 min ago"
])("%i seconds ago is %s", (seconds, expected) => {
  expect(timeAgo(ago(seconds), now)).toBe(expected);
});

test.each([
  [0, "0 votes"],
  [1, "1 vote"],
  [2, "2 votes"],
])("%i → %s", (count, expected) => {
  expect(votes(count)).toBe(expected);
});
