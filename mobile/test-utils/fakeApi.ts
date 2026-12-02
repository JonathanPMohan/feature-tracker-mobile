// A fake API for Jest: replaces fetch with routes the test defines.
//
//   const api = fakeApi({
//     "POST /auth/login": () => respond(200, tokens),
//     "GET /me": (request) => request.token === "good" ? respond(200, me) : respond(401),
//   });
//
// Each call is recorded in api.calls (method, path, token, body), so tests
// can check what the app sent. A request with no matching route fails the
// test loudly instead of hanging.

export type FakeRequest = {
  method: string;
  path: string;
  token: string | undefined; // from the Authorization: Bearer header
  body: unknown;
};

type FakeResponse = { status: number; ok: boolean; json: () => Promise<unknown> };
// A route answers at once, or later (a Promise): a Promise that never
// settles holds a request open, to test what a screen shows meanwhile.
type Route = (request: FakeRequest) => FakeResponse | Promise<FakeResponse>;

/** A response with a status and an optional JSON body. */
export function respond(status: number, body: unknown = {}): FakeResponse {
  return { status, ok: status >= 200 && status < 300, json: async () => body };
}

export const API_URL = "http://192.168.1.20:5080";

export function fakeApi(routes: Record<string, Route>) {
  const calls: FakeRequest[] = [];

  const fetchMock = jest.fn(async (url: string, init: RequestInit = {}) => {
    const method = init.method ?? "GET";
    const path = url.replace(API_URL, "");
    const headers = new Headers(init.headers);
    const auth = headers.get("Authorization");
    const request: FakeRequest = {
      method,
      path,
      token: auth?.startsWith("Bearer ") ? auth.slice("Bearer ".length) : undefined,
      body: typeof init.body === "string" ? JSON.parse(init.body) : undefined,
    };
    calls.push(request);

    const route = routes[`${method} ${path}`];
    if (route === undefined) {
      throw new Error(`fakeApi: no route for ${method} ${path}`);
    }
    return (await route(request)) as unknown as Response;
  });

  process.env.EXPO_PUBLIC_API_URL = API_URL;
  globalThis.fetch = fetchMock as unknown as typeof fetch;
  return { calls, fetchMock };
}

/** A token pair like the API's, with recognizable values. */
export function tokens(accessToken: string, refreshToken = `refresh-for-${accessToken}`) {
  return { tokenType: "Bearer", accessToken, expiresIn: 3600, refreshToken };
}
