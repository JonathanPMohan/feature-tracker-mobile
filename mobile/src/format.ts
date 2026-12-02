// "5 min ago", "3 days ago": how old a request is, on the board (S1).

/**
 * A short, relative age. `now` is a parameter (defaulting to the real
 * time) so tests can pass a fixed moment instead of depending on the clock.
 */
export function timeAgo(isoDate: string, now: Date = new Date()): string {
  const seconds = Math.max(0, Math.floor((now.getTime() - new Date(isoDate).getTime()) / 1000));
  if (seconds < 60) return "just now";
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes} min ago`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return hours === 1 ? "1 hour ago" : `${hours} hours ago`;
  const days = Math.floor(hours / 24);
  if (days < 30) return days === 1 ? "1 day ago" : `${days} days ago`;
  const months = Math.floor(days / 30);
  if (months < 12) return months === 1 ? "1 month ago" : `${months} months ago`;
  const years = Math.floor(days / 365);
  return years <= 1 ? "1 year ago" : `${years} years ago`;
}

/** "1 vote", "2 votes". */
export function votes(count: number): string {
  return count === 1 ? "1 vote" : `${count} votes`;
}
