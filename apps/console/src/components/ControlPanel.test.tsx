import { afterEach, describe, expect, it, vi } from "vitest";
import { createRoot, createSignal } from "solid-js";
import { render } from "solid-js/web";
import type { ConsoleStore } from "../hooks/useConsole";
import { ControlPanel } from "./ControlPanel";
import {
  MSG_UNKNOWN,
  idlePrintRecovery,
  startPrintAttempt,
} from "../lib/printRecovery";

function tick() {
  return new Promise<void>((r) => queueMicrotask(() => r()));
}

describe("ControlPanel print recovery", () => {
  let dispose: (() => void) | undefined;

  afterEach(() => {
    dispose?.();
    dispose = undefined;
    document.body.innerHTML = "";
  });

  it("blocks submit and shows核对/重试/解除 when pending", async () => {
    const blob = new Blob(["pdf"], { type: "application/pdf" });
    const recovery = startPrintAttempt(idlePrintRecovery(), {
      key: "print-x",
      pdf: blob,
      pdfName: "a.pdf",
      options: { deviceId: "mock-01" },
    });
    const submitPrint = vi.fn();
    const [printRecovery] = createSignal(recovery);
    const c = {
      device: () => ({ deviceId: "mock-01", name: "Mock", status: "online", mock: true }),
      capabilities: () => ({
        dpi: [300],
        colorModes: ["grayscale"],
        paperSources: ["feeder"],
        pageSizes: ["A4"],
        formats: ["jpeg"],
        paperTrays: ["byPassTray"],
        maxPages: 50,
      }),
      busy: () => null,
      printGuard: () => null,
      printRecovery,
      submitPrint,
      submitScan: vi.fn(),
      lookupPendingPrint: vi.fn(),
      retrySameKeyPrint: vi.fn(),
      releasePrintReconciliation: vi.fn(),
    } as unknown as ConsoleStore;

    const [mode] = createSignal<"scan" | "print">("print");
    const [pdf] = createSignal<File | null>(
      new File([blob], "a.pdf", { type: "application/pdf" }),
    );
    const onPdf = () => {};

    dispose = createRoot((d) => {
      render(
        () => (
          <ControlPanel
            c={c}
            mode={mode()}
            onMode={() => {}}
            pdf={pdf()}
            onPdf={onPdf}
          />
        ),
        document.body,
      );
      return d;
    });
    await tick();

    const primary = document.querySelector(".ctl-primary") as HTMLButtonElement;
    expect(primary.disabled).toBe(true);
    expect(document.querySelector(".ctl-recovery")).toBeTruthy();
    expect(document.body.textContent).toContain("核对原任务");
    expect(document.body.textContent).toContain("重试原请求");

    primary.click();
    expect(submitPrint).not.toHaveBeenCalled();
  });

  it("shows submitting hint while print-submit guard is on", async () => {
    const blob = new Blob(["pdf"], { type: "application/pdf" });
    const recovery = startPrintAttempt(idlePrintRecovery(), {
      key: "print-x",
      pdf: blob,
      pdfName: "a.pdf",
      options: { deviceId: "mock-01" },
    });
    const [printRecovery] = createSignal(recovery);
    const c = {
      device: () => ({ deviceId: "mock-01", name: "Mock", status: "online", mock: true }),
      capabilities: () => ({
        dpi: [300],
        colorModes: ["grayscale"],
        paperSources: ["feeder"],
        pageSizes: ["A4"],
        formats: ["jpeg"],
        paperTrays: ["byPassTray"],
        maxPages: 50,
      }),
      busy: () => "print" as const,
      printGuard: () => "print-submit",
      printRecovery,
      submitPrint: vi.fn(),
      submitScan: vi.fn(),
      lookupPendingPrint: vi.fn(),
      retrySameKeyPrint: vi.fn(),
      releasePrintReconciliation: vi.fn(),
    } as unknown as ConsoleStore;

    dispose = createRoot((d) => {
      render(
        () => (
          <ControlPanel
            c={c}
            mode="print"
            onMode={() => {}}
            pdf={null}
            onPdf={() => {}}
          />
        ),
        document.body,
      );
      return d;
    });
    await tick();

    expect(document.body.textContent).toContain("正在提交打印");
    expect(document.body.textContent).not.toContain("上次打印结果不确定");
    expect(document.querySelector(".ctl-recovery-actions")).toBeNull();
  });

  it("disables retry when unknown", async () => {
    const recovery = {
      ...startPrintAttempt(idlePrintRecovery(), {
        key: "k",
        pdf: new Blob(),
        pdfName: "a.pdf",
        options: {},
      }),
      unknownJob: true,
      jobId: "j1",
      message: MSG_UNKNOWN,
    };
    const [printRecovery] = createSignal(recovery);
    const c = {
      device: () => ({ deviceId: "mock-01", name: "Mock", status: "online" }),
      capabilities: () => null,
      busy: () => null,
      printGuard: () => null,
      printRecovery,
      submitPrint: vi.fn(),
      submitScan: vi.fn(),
      lookupPendingPrint: vi.fn(),
      retrySameKeyPrint: vi.fn(),
      releasePrintReconciliation: vi.fn(),
    } as unknown as ConsoleStore;

    dispose = createRoot((d) => {
      render(
        () => (
          <ControlPanel
            c={c}
            mode="print"
            onMode={() => {}}
            pdf={null}
            onPdf={() => {}}
          />
        ),
        document.body,
      );
      return d;
    });
    await tick();

    const buttons = [...document.querySelectorAll<HTMLButtonElement>(".ctl-recovery-actions button")];
    const retry = buttons.find((b) => b.textContent?.includes("重试原请求"));
    expect(retry?.disabled).toBe(true);
  });
});
