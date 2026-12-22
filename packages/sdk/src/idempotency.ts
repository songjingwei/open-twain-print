/**
 * Remembers the last explicit idempotency key per operation so callers can
 * reuse the same key on a deliberate retry (failed POSTs are never auto-retried).
 */
export class IdempotencyStore {
  private readonly keys = new Map<string, string>();

  resolve(operation: string, provided?: string): string {
    if (provided) {
      this.keys.set(operation, provided);
      return provided;
    }
    return crypto.randomUUID();
  }

  peek(operation: string): string | undefined {
    return this.keys.get(operation);
  }

  clear(operation: string): void {
    this.keys.delete(operation);
  }
}
