import { createEffect, createSignal, on, Show, type JSX, type Component } from "solid-js";
import type { ConsoleStore } from "../hooks/useConsole";
import {
  ScanPanel,
  scanOptionsFromForm,
  type ScanFormState,
} from "./ScanPanel";
import {
  PrintPanel,
  printOptionsFromForm, validMedia,
  type PrintFormState,
} from "./PrintPanel";
import { requiresExplicitScannerSelection, scanSubmitBlockedReason } from "../lib/deviceOptions";
import "./controls.css";
import "./paper-settings.css";
import { paperTrayLabel } from "../lib/labels";

export type ControlMode = "scan" | "print";

const defaultScanForm = (): ScanFormState => ({
  dpi: 300,
  colorMode: "grayscale",
  mockPages: 3,
  jpegQuality: 85,
  mockScenario: "",
  mockFaultPage: 1,
});

function IconScan(props: { class?: string }) {
  return (
    <svg
      class={props.class}
      width="20"
      height="20"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
    >
      <path d="M4 7V5a1 1 0 011-1h14a1 1 0 011 1v2" />
      <path d="M7 21h10" />
      <path d="M7 17h10" />
      <rect x="5" y="7" width="14" height="10" rx="1" />
    </svg>
  );
}

function IconPrint(props: { class?: string }) {
  return (
    <svg
      class={props.class}
      width="20"
      height="20"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
    >
      <path d="M7 9V4h10v5" />
      <rect x="5" y="9" width="14" height="9" rx="1" />
      <path d="M7 14h10v7H7z" />
    </svg>
  );
}

function IconPlay(props: { class?: string }) {
  return (
    <svg
      class={props.class}
      width="20"
      height="20"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
    >
      <polygon points="8,5 19,12 8,19" fill="currentColor" stroke="none" />
    </svg>
  );
}

export const ControlPanel: Component<{
  c: ConsoleStore;
  mode: ControlMode;
  office?: boolean;
  children?: JSX.Element;
  onMode: (m: ControlMode) => void;
  pdf: File | null;
  onPdf: (file: File | null) => void;
  printForm: PrintFormState;
  onPrintChange: (patch: Partial<PrintFormState>) => void;
}> = (props) => {
  const [scanForm, setScanForm] = createSignal<ScanFormState>(defaultScanForm());
  const [fileError, setFileError] = createSignal<string | null>(null);
  const [pdfValidating, setPdfValidating] = createSignal(false);

  createEffect(on(() => props.c.device()?.deviceId, () => {
    setScanForm(defaultScanForm());
    props.onPrintChange({paperKey: undefined, widthMm: undefined, heightMm: undefined, duplexEdge: undefined,
      scaling: "none", offsetX: 0, offsetY: 0});
  }, {defer:true}));

  const patchScan = (patch: Partial<ScanFormState>) =>
    setScanForm((prev) => ({ ...prev, ...patch }));

  const scanBusy = () => props.c.busy() === "scan";
  const printBusy = () => props.c.busy() === "print";
  const jobUnavailable = () => (props.office && (props.c.serviceOk() !== true || props.c.device()?.status === "offline")) || !props.c.device() || props.c.device()?.discoveryOnly === true;

  const isMockDevice = () => props.c.device()?.mock === true;
  const canSubmitScan = () => !props.c.refreshingDevices() &&
    !scanSubmitBlockedReason(props.c.capabilities(), isMockDevice(), scanForm().paperSource) &&
    !!scanOptionsFromForm(scanForm(), props.c.capabilities()?.maxPages, mockCtx());
  const hasMedia = () => props.c.device()?.mock !== false || !!props.c.capabilities()?.printOptions?.mediaSizes?.length ||
    !!props.c.capabilities()?.printPaperSizes?.customRanges?.length;
  const canSubmitPrint = () => !props.c.refreshingDevices() && hasMedia() && validMedia(props.printForm, props.c.capabilities()) &&
    !!props.pdf && !!props.c.capabilities() && !fileError() && !pdfValidating();

  const primaryDisabled = () => {
    if (jobUnavailable()) return true;
    if (props.mode === "scan") return scanBusy() || !canSubmitScan();
    return printBusy() || !canSubmitPrint();
  };

  const primaryLabel = () => {
    if (props.mode === "scan") {
      const dev = props.c.device();
      if (scanBusy()) return "扫描中…";
      if (props.office) return isMockDevice() ? "模拟扫描" : "开始扫描";
      return dev && requiresExplicitScannerSelection(dev) ? "开始真实扫描" : "开始扫描";
    }
    if (printBusy()) return "提交中…";
    if (props.office) return isMockDevice() ? "模拟打印" : props.c.capabilities() && !hasMedia() ? "缺少可用纸张" : "开始打印";
    if (jobUnavailable()) return "提交打印";
    return isMockDevice() ? "提交模拟打印" : !hasMedia() ? "缺少可用纸张" : "提交真实打印";
  };

  const mockCtx = () => {
    const dev = props.c.device();
    const caps = props.c.capabilities();
    return {
      mockDevice: dev?.mock === true,
      mockScanScenarios: caps?.mockScanScenarios,
      mockPrintScenarios: caps?.mockPrintScenarios,
      caps: caps ?? null,
    };
  };

  const runPrimary = () => {
    if (primaryDisabled()) return;
    const ctx = mockCtx();
    if (props.mode === "scan") {
      const options = scanOptionsFromForm(
        scanForm(),
        props.c.capabilities()?.maxPages ?? 50,
        ctx,
      );
      if (!options) return;
      void props.c.submitScan(options);
      return;
    }
    const file = props.pdf;
    if (!file) return;
    const options = printOptionsFromForm(props.printForm, ctx);
    if (!ctx.mockDevice) {
      const copies = options.copies ?? 1;
      const ok = window.confirm(
        `将在 ${props.c.device()?.name ?? "所选打印机"} 打印 ${file.name}，共 ${copies} 份。\n${paperTrayLabel(options.paperTray!)}${options.paperTray?.startsWith("ipp:") ? " · IPP 直印，绕过 Windows 队列，局域网传输可能未加密" : ""}\n${options.mediaSize?.widthMm} × ${options.mediaSize?.heightMm} mm · ${options.duplex ? (options.duplexEdge === "shortEdge" ? "双面短边" : "双面长边") : "单面"} · 偏移 ${options.offsetMm?.x} / ${options.offsetMm?.y} mm。确认后会实际出纸。`,
      );
      if (!ok) return;
    }
    void props.c.submitPrint(file, options);
  };

  return (
    <section class="ctl-root" classList={{ "ctl-root--print": props.mode === "print" }} aria-label="扫描与打印操作">
      {props.children}
      <Show when={!props.office}>
      <div class="ctl-seg" role="tablist" aria-label="操作模式">
        <button
          type="button"
          role="tab"
          id="ctl-tab-scan"
          class={`ctl-seg-btn ${props.mode === "scan" ? "ctl-seg-btn--active" : ""}`}
          aria-selected={props.mode === "scan"}
          aria-controls="ctl-panel-scan"
          onClick={() => props.onMode("scan")}
        >
          <IconScan class="ctl-icon" />
          扫描
        </button>
        <button
          type="button"
          role="tab"
          id="ctl-tab-print"
          class={`ctl-seg-btn ${props.mode === "print" ? "ctl-seg-btn--active" : ""}`}
          aria-selected={props.mode === "print"}
          aria-controls="ctl-panel-print"
          onClick={() => props.onMode("print")}
        >
          <IconPrint class="ctl-icon" />
          打印
        </button>
      </div>

      </Show>
      <div class="ctl-body">
        <div
          id="ctl-panel-scan"
          class="ctl-pane"
          role="tabpanel"
          aria-labelledby="ctl-tab-scan"
          hidden={props.mode !== "scan"}
        >
          <ScanPanel
            office={props.office}
            c={props.c}
            disabled={scanBusy() || jobUnavailable() || props.c.refreshingDevices()}
            form={scanForm()}
            onChange={patchScan}
          />
        </div>
        <div
          id="ctl-panel-print"
          class="ctl-pane"
          role="tabpanel"
          aria-labelledby="ctl-tab-print"
          hidden={props.mode !== "print"}
        >
          <PrintPanel
            office={props.office}
            c={props.c}
            pdf={props.pdf}
            onPdf={props.onPdf}
            disabled={printBusy() || (!props.office && jobUnavailable())}
            form={props.printForm}
            onChange={props.onPrintChange}
            fileError={fileError()}
            onFileError={setFileError}
            validating={pdfValidating()}
            onValidating={setPdfValidating}
          />
        </div>
      </div>

      <div class="ctl-foot">
        <button
          type="button"
          class={`ctl-primary ${props.mode === "print" ? "ctl-primary--print" : ""}`}
          disabled={primaryDisabled()}
          onClick={runPrimary}
        >
          <IconPlay class="ctl-icon" />
          {primaryLabel()}
        </button>
      </div>
    </section>
  );
};
