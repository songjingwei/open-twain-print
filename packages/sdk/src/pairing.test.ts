import { afterEach, expect, it, vi } from "vitest";
import { createClient } from "./index.js";

const baseUrl = "http://127.0.0.1:19876";
const grant = { origin: "https://school.example:8443", scan: true, print: false };
const session = { ...grant, expiresAt: "2035-01-01T00:00:00Z" };
const paired = () => Response.json({ ...session, accessToken: "private-token" });
afterEach(() => vi.unstubAllGlobals());

it("pairs once without forwarding credentials and uses only Bearer even for health and page downloads", async () => {
  vi.stubGlobal("location", new URL(grant.origin));
  const fetch = vi.fn<typeof globalThis.fetch>()
    .mockResolvedValueOnce(paired())
    .mockResolvedValueOnce(Response.json({ status: "ok" }))
    .mockResolvedValueOnce(Response.json([]))
    .mockResolvedValueOnce(new Response("page"))
    .mockResolvedValueOnce(Response.json({ jobId: "job" }))
    .mockResolvedValueOnce(new Response(null, { status: 403 }))
    .mockResolvedValueOnce(new Response(null, { status: 401 }));
  const client = createClient({ baseUrl, fetch });
  expect(await client.pair("123456")).toEqual(session);
  await client.health();
  await client.devices();
  await client.page("job", "p");
  await client.scan({}, "key");
  await expect(client.jobs("print")).rejects.toMatchObject({ status: 403 });
  await expect(client.devices()).rejects.toMatchObject({ status: 401 });
  await expect(client.devices()).rejects.toMatchObject({ code: "auth.missing" });
  await expect(client.origins()).rejects.toMatchObject({ status: 403 });
  expect(fetch).toHaveBeenCalledTimes(7);
  expect(fetch.mock.calls[0][0]).toBe(`${baseUrl}/api/v1/auth/pair`);
  expect(fetch.mock.calls[0][1]).toMatchObject({ method: "POST", body: '{"code":"123456"}' });
  for (const [index, [url, init]] of fetch.mock.calls.entries()) {
    expect(init).toMatchObject({ redirect: "error", credentials: "omit", cache: "no-store" });
    expect(String(url)).not.toMatch(/private-token|123456/);
    const headers = new Headers(init?.headers);
    expect(headers.has("X-OTP-Console")).toBe(false);
    expect(headers.get("Authorization")).toBe(index ? "Bearer private-token" : null);
  }
});

it("keeps management local and sends explicit confirmation", async () => {
  const fetch = vi.fn<typeof globalThis.fetch>()
    .mockResolvedValueOnce(Response.json([grant]))
    .mockResolvedValueOnce(Response.json({ code: "a", expiresAt: session.expiresAt }))
    .mockResolvedValueOnce(Response.json({ ok: true }));
  const client = createClient({ fetch });
  await expect(client.pair("secret")).rejects.toMatchObject({ status: 403 });
  expect(await client.origins()).toEqual([grant]);
  await client.authorize(grant, true);
  await client.revoke(grant.origin, true);
  expect(fetch.mock.calls.map(([url, init]) => [url, init?.method ?? "GET", init?.body])).toEqual([
    ["/api/v1/auth/origins", "GET", undefined],
    ["/api/v1/auth/origins", "POST", JSON.stringify({ ...grant, confirm: true })],
    ["/api/v1/auth/revoke", "POST", JSON.stringify({ origin: grant.origin, confirm: true })],
  ]);
  for (const [, init] of fetch.mock.calls) {
    const headers = new Headers(init?.headers);
    expect(headers.get("X-OTP-Console")).toBe("1");
    expect(headers.has("Authorization")).toBe(false);
  }
});

it("rejects non-loopback and ambiguous targets and mismatched pairing results", async () => {
  for (const url of ["https://evil.test", `${baseUrl}/?token=x`, "http://x@localhost", "ftp://localhost"]) {
    expect(() => createClient({ baseUrl: url })).toThrow();
  }
  vi.stubGlobal("location", new URL("https://other.example"));
  expect(() => createClient({ baseUrl, console: true })).toThrow();
  const client = createClient({ baseUrl, fetch: async () => paired() });
  await expect(client.pair("code")).rejects.toMatchObject({ code: "auth.invalidResponse" });
  await expect(client.devices()).rejects.toMatchObject({ status: 401 });
});
