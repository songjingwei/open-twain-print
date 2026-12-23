import { beforeEach, describe, expect, it } from "vitest";
import {
  PRINT_PENDING_KEY_STORAGE,
  readPendingPrintKey,
  writePendingPrintKey,
} from "./printPendingStorage";

describe("printPendingStorage", () => {
  beforeEach(() => {
    sessionStorage.clear();
  });

  it("stores a single pending key", () => {
    writePendingPrintKey("print-1");
    expect(readPendingPrintKey()).toBe("print-1");
    expect(sessionStorage.getItem(PRINT_PENDING_KEY_STORAGE)).toBe("print-1");
    writePendingPrintKey(null);
    expect(readPendingPrintKey()).toBeNull();
  });
});
