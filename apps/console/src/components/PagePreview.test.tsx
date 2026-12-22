import { afterEach, describe, expect, it, vi } from "vitest";
import { createRoot, createSignal } from "solid-js";
import { render } from "solid-js/web";
import type { Page } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { PagePreview } from "./PagePreview";

function tick() {
  return new Promise<void>((r) => queueMicrotask(() => r()));
}

function createMockConsole(opts?: {
  jobId?: string | null;
  pages?: Page[];
  previewUrls?: Record<string, string>;
}) {
  const [selectedScanJobId, setSelectedScanJobId] = createSignal<string | null>(
    opts?.jobId ?? "job-1",
  );
  const [pages, setPages] = createSignal<Page[]>(
    opts?.pages ?? [
      { pageId: "page-1", sequence: 1 },
      { pageId: "page-2", sequence: 2 },
    ],
  );
  const [previewUrls, setPreviewUrls] = createSignal<Record<string, string>>(
    opts?.previewUrls ?? {
      "page-1": "blob:preview-1",
      "page-2": "blob:preview-2",
    },
  );
  const [busy, setBusy] = createSignal<string | null>(null);

  const c = {
    selectedScanJobId,
    pages,
    previewUrls,
    busy,
  } as unknown as ConsoleStore;

  return {
    c,
    setSelectedScanJobId,
    setPages,
    setPreviewUrls,
    setBusy,
  };
}

function pageLabel(): string {
  return document.querySelector(".pp-page-label")?.textContent?.trim() ?? "";
}

describe("PagePreview", () => {
  let dispose: (() => void) | undefined;

  afterEach(() => {
    dispose?.();
    dispose = undefined;
    document.body.innerHTML = "";
    vi.restoreAllMocks();
  });

  it("stays on page 2 when more pages arrive, resets when scan job changes", async () => {
    const { c, setSelectedScanJobId, setPages, setPreviewUrls } =
      createMockConsole();
    const [mode] = createSignal<"scan" | "print">("scan");
    const [pdf] = createSignal<File | null>(null);

    dispose = createRoot((d) => {
      render(
        () => <PagePreview c={c} mode={mode()} pdf={pdf()} />,
        document.body,
      );
      return d;
    });

    const next = document.querySelector(
      '[aria-label="下一页"]',
    ) as HTMLButtonElement;
    next.click();
    await tick();
    expect(pageLabel()).toBe("2 / 2");

    setPages([
      { pageId: "page-1", sequence: 1 },
      { pageId: "page-2", sequence: 2 },
      { pageId: "page-3", sequence: 3 },
    ]);
    setPreviewUrls({
      "page-1": "blob:preview-1",
      "page-2": "blob:preview-2",
      "page-3": "blob:preview-3",
    });
    await tick();
    expect(pageLabel()).toBe("2 / 3");

    setSelectedScanJobId("job-2");
    setPages([{ pageId: "page-9", sequence: 1 }]);
    setPreviewUrls({ "page-9": "blob:preview-9" });
    await tick();
    expect(pageLabel()).toBe("1 / 1");
  });

  it("creates PDF object URL in print mode and revokes when leaving print or clearing file", async () => {
    const create = vi
      .spyOn(URL, "createObjectURL")
      .mockReturnValue("blob:pdf-test");
    const revoke = vi.spyOn(URL, "revokeObjectURL");

    const { c } = createMockConsole({ jobId: null, pages: [] });
    const [mode, setMode] = createSignal<"scan" | "print">("print");
    const [pdf, setPdf] = createSignal<File | null>(null);

    dispose = createRoot((d) => {
      render(
        () => <PagePreview c={c} mode={mode()} pdf={pdf()} />,
        document.body,
      );
      return d;
    });

    const file = new File(["%PDF-1"], "doc.pdf", {
      type: "application/pdf",
    });
    setPdf(file);
    await tick();
    expect(create).toHaveBeenCalled();
    expect(
      document.querySelector('object[type="application/pdf"]'),
    ).toBeTruthy();

    setMode("scan");
    await tick();
    expect(revoke).toHaveBeenCalledWith("blob:pdf-test");

    revoke.mockClear();
    create.mockClear();

    setMode("print");
    setPdf(file);
    await tick();
    expect(create).toHaveBeenCalled();

    setPdf(null);
    await tick();
    expect(revoke).toHaveBeenCalledWith("blob:pdf-test");
  });
});
