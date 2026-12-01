// An in-memory stand-in for expo-secure-store, for Jest.
//
// The real module talks to the iPhone's Keychain, which doesn't exist when
// tests run in Node. Tests replace it with:
//   jest.mock("expo-secure-store", () => require("../test-utils/secureStoreMock"));
// and can then look inside with `storedItems()` or start clean with `reset()`.
//
// (This folder isn't __tests__, so Jest doesn't try to run it as a test.)

const items = new Map<string, string>();

export async function getItemAsync(key: string): Promise<string | null> {
  return items.get(key) ?? null;
}

export async function setItemAsync(key: string, value: string): Promise<void> {
  items.set(key, value);
}

export async function deleteItemAsync(key: string): Promise<void> {
  items.delete(key);
}

/** Everything stored, for assertions. */
export function storedItems(): Record<string, string> {
  return Object.fromEntries(items);
}

/** Empty the store: call in beforeEach. */
export function reset(): void {
  items.clear();
}
