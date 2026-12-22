import { describe, expect, it, vi } from "vitest";
import { IdempotencyStore } from "./idempotency.js";

describe("IdempotencyStore", () => {
  it("reuses an explicitly provided key", () => {
    const store = new IdempotencyStore();
    expect(store.resolve("scan", "key-a")).toBe("key-a");
    expect(store.peek("scan")).toBe("key-a");
    expect(store.resolve("scan", "key-a")).toBe("key-a");
  });

  it("generates a new key when none is provided", () => {
    vi.stubGlobal("crypto", { randomUUID: () => "uuid-1" });
    const store = new IdempotencyStore();
    expect(store.resolve("scan")).toBe("uuid-1");
    vi.stubGlobal("crypto", { randomUUID: () => "uuid-2" });
    expect(store.resolve("scan")).toBe("uuid-2");
    vi.unstubAllGlobals();
  });
});
