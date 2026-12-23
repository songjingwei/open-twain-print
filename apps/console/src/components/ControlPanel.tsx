import { createSignal, Show, type Component } from "solid-js";
import type { ConsoleStore } from "../hooks/useConsole";
import {
  ScanPanel,
  scanOptionsFromForm,
  type ScanFormState,
} from "./ScanPanel";
import {
  PrintPanel,
  printOptionsFromForm,
  type PrintFormState,
} from "./PrintPanel";
import { scanSubmitBlockedReason } from "../lib/deviceOptions";
import { printBlockedHint } from "../lib/printRecovery";
import "./controls.css";

export type ControlMode = "scan" | "print";

const defaultScanForm = (): ScanFormState => ({
  dpi: 300,
  colorMode: "grayscale",
  mockPages: 3,
  jpegQuality: 85,
  mockScenario: "",
  mockFaultPage: 1,
});

const defaultPrintForm = (): PrintFormState => ({
  offsetX: 0,
  offsetY: 0,
  mockScenario: "",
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
  onMode: (m: ControlMode) => void;
  pdf: File | null;
  onPdf: (file: File | null) => void;
}> = (props) => {
  const [scanForm, setScanForm] = createSignal<ScanFormState>(defaultScanForm());
  const [printForm, setPrintForm] = createSignal<PrintFormState>(
    defaultPrintForm(),
  );
  const [fileError, setFileError] = createSignal<string | null>(null);
  const [pdfValidating, setPdfValidating] = createSignal(false);

  const patchScan = (patch: Partial<ScanFormState>) =>
    setScanForm((prev) => ({ ...prev, ...patch }));
  const patchPrint = (patch: Partial<PrintFormState>) =>
    setPrintForm((prev) => ({ ...prev, ...patch }));

  const scanBusy = () => props.c.busy() === "scan";
  const printBusy = () => props.c.busy() === "print";
  const noDevice = () => !props.c.device();

  const canSubmitScan = () =>
    !noDevice() && !scanSubmitBlockedReason(props.c.capabilities());
  const printSubmitting = () => props.c.printGuard() === "print-submit";
  const showPrintRecovery = () =>
    props.c.printRecovery().mode === "pending" && !printSubmitting();
  const printRecovery = () => props.c.printRecovery();

  const canSubmitPrint = () =>
    !!props.pdf &&
    !noDevice() &&
    !fileError() &&
    !pdfValidating() &&
    !showPrintRecovery() && !printSubmitting();

  const primaryDisabled = () => {
    if (noDevice()) return true;
    if (props.mode === "scan") return scanBusy() || !canSubmitScan();
    return printBusy() || !canSubmitPrint();
  };

  const canRetryOriginal = () => {
    const r = printRecovery();
    return (
      showPrintRecovery() &&
      !r.unknownJob &&
      !!r.pdf &&
      !!r.options &&
      !printBusy() &&
      !props.c.printGuard()
    );
  };

  const canLookup = () =>
    showPrintRecovery() &&
    !!printRecovery().key &&
    !props.c.printGuard();

  const canRelease = () => showPrintRecovery() && !props.c.printGuard();

  const isMockDevice = () => props.c.device()?.mock === true;

  const primaryLabel = () => {
    if (props.mode === "scan") {
      return scanBusy() ? "扫描中…" : "开始扫描";
    }
    if (printBusy()) return "提交中…";
    return isMockDevice() ? "提交模拟打印" : "提交打印";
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
    void props.c.submitPrint(
      file,
      printOptionsFromForm(printForm(), ctx),
      file.name,
    );
  };

  return (
    <section class="ctl-root" aria-label="扫描与打印操作">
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

      <div class="ctl-body">
        <div
          id="ctl-panel-scan"
          class="ctl-pane"
          role="tabpanel"
          aria-labelledby="ctl-tab-scan"
          hidden={props.mode !== "scan"}
        >
          <ScanPanel
            c={props.c}
            disabled={scanBusy() || noDevice()}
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
          <Show
            when={printSubmitting()}
            fallback={
              <Show when={showPrintRecovery()}>
                <div class="ctl-recovery" role="status">
                  <p class="ctl-recovery-msg">
                    {printBlockedHint(printRecovery())}
                  </p>
                  <div class="ctl-recovery-actions">
                    <button
                      type="button"
                      class="ctl-opt ctl-opt--compact"
                      disabled={!canLookup()}
                      onClick={() => void props.c.lookupPendingPrint()}
                    >
                      核对原任务
                    </button>
                    <button
                      type="button"
                      class="ctl-opt ctl-opt--compact"
                      disabled={!canRetryOriginal()}
                      onClick={() => void props.c.retrySameKeyPrint()}
                    >
                      重试原请求
                    </button>
                    <button
                      type="button"
                      class="ctl-opt ctl-opt--compact"
                      disabled={!canRelease()}
                      onClick={() => props.c.releasePrintReconciliation()}
                    >
                      已核对，解除待办
                    </button>
                  </div>
                </div>
              </Show>
            }
          >
            <div class="ctl-recovery ctl-recovery--submitting" role="status">
              <p class="ctl-recovery-msg">正在提交打印，请稍候…</p>
            </div>
          </Show>
          <PrintPanel
            c={props.c}
            pdf={props.pdf}
            onPdf={props.onPdf}
            disabled={printBusy() || noDevice()}
            form={printForm()}
            onChange={patchPrint}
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
          class="ctl-primary"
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
