import { describe, expect, it } from "vitest";
import {
  isJobEvent,
  parseServerMessage,
  pongPayload,
  ticketAuthPayload,
} from "./messages.js";

describe("messages", () => {
  it("parses job events and control frames", () => {
    const event = parseServerMessage(
      JSON.stringify({
        type: "scan.pageCompleted",
        jobId: "scan-1",
        revision: 2,
        pageId: "page-0001",
        sequence: 1,
      }),
    );
    expect(event).not.toBeNull();
    expect(isJobEvent(event!)).toBe(true);

    expect(parseServerMessage("not-json")).toBeNull();
    expect(parseServerMessage(JSON.stringify({ nope: true }))).toBeNull();
  });

  it("builds auth and pong payloads", () => {
    expect(JSON.parse(ticketAuthPayload("t-123"))).toEqual({ ticket: "t-123" });
    expect(JSON.parse(pongPayload())).toEqual({ type: "pong" });
  });
});
