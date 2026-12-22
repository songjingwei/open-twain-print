/** Track blob URLs for scan page previews; revoke safely on replace or unmount. */
export class PreviewStore {
  private urls = new Map<string, string>();

  set(pageId: string, blob: Blob): string {
    this.revoke(pageId);
    const url = URL.createObjectURL(blob);
    this.urls.set(pageId, url);
    return url;
  }

  get(pageId: string): string | undefined {
    return this.urls.get(pageId);
  }

  revoke(pageId: string): void {
    const prev = this.urls.get(pageId);
    if (prev) {
      URL.revokeObjectURL(prev);
      this.urls.delete(pageId);
    }
  }

  clear(): void {
    for (const url of this.urls.values()) {
      URL.revokeObjectURL(url);
    }
    this.urls.clear();
  }
}
