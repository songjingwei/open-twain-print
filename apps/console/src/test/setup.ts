import { vi } from "vitest";

/** jsdom may not implement blob URL helpers used by scan previews. */
if (typeof URL.createObjectURL !== "function") {
  URL.createObjectURL = vi.fn(
    () => `blob:vitest-${Math.random().toString(36).slice(2)}`,
  ) as typeof URL.createObjectURL;
}
if (typeof URL.revokeObjectURL !== "function") {
  URL.revokeObjectURL = vi.fn() as typeof URL.revokeObjectURL;
}
