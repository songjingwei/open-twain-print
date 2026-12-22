import type { JobEvent } from "./types.js";

export type WireServerMessage =
  | { type: "ready" }
  | { type: "ping" }
  | JobEvent
  | { type: string; [key: string]: unknown };

export function parseServerMessage(raw: string): WireServerMessage | null {
  try {
    const value = JSON.parse(raw) as WireServerMessage;
    if (!value || typeof value !== "object" || typeof value.type !== "string") {
      return null;
    }
    return value;
  } catch {
    return null;
  }
}

export function isJobEvent(message: WireServerMessage): message is JobEvent {
  return (
    message.type === "scan.pageCompleted" ||
    message.type === "scan.jobStatusChanged" ||
    message.type === "print.jobStatusChanged"
  );
}

export function ticketAuthPayload(ticket: string): string {
  return JSON.stringify({ ticket });
}

export function pongPayload(): string {
  return JSON.stringify({ type: "pong" });
}
