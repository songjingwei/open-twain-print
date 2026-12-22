import { describe, expect, it, vi, afterEach } from "vitest";
import { PreviewStore } from "./preview";

describe("PreviewStore", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("revokes previous url when replacing page", () => {
    const revoke = vi.spyOn(URL, "revokeObjectURL");
    const create = vi
      .spyOn(URL, "createObjectURL")
      .mockReturnValueOnce("blob:a")
      .mockReturnValueOnce("blob:b");

    const store = new PreviewStore();
    store.set("p1", new Blob(["a"]));
    store.set("p1", new Blob(["b"]));

    expect(create).toHaveBeenCalledTimes(2);
    expect(revoke).toHaveBeenCalledWith("blob:a");
    expect(store.get("p1")).toBe("blob:b");
  });

  it("clears all urls", () => {
    vi.spyOn(URL, "createObjectURL").mockReturnValue("blob:x");
    const revoke = vi.spyOn(URL, "revokeObjectURL");
    const store = new PreviewStore();
    store.set("p1", new Blob());
    store.clear();
    expect(revoke).toHaveBeenCalledWith("blob:x");
    expect(store.get("p1")).toBeUndefined();
  });
});
