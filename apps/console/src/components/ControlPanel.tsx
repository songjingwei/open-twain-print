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
  const [confirmation, setConfirmation] = createSignal<{
    file: File;
    deviceId: string;
    options: ReturnType<typeof printOptionsFromForm>;
  }>();
  let printDialog!: HTMLDialogElement;

  createEffect(on(() => props.c.device()?.deviceId, () => {
    setScanForm(defaultScanForm());
    props.onPrintChange({paperKey: undefined, widthMm: undefined, heightMm: undefined, duplexEdge: undefined,
      offsetX: 0, offsetY: 0});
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
  const overprintUnsupported = () => {
    if (!props.office || !props.printForm.overprint) return false;
    const options = props.c.capabilities()?.printOptions;
    return !!options && (!options.scalingModes.includes("none") || !options.duplex.includes(false) ||
      options.copies.min > 1 || options.copies.max < 1);
  };
  const canSubmitPrint = () => !props.c.refreshingDevices() && !overprintUnsupported() && hasMedia() && validMedia(props.printForm, props.c.capabilities()) &&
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
    if (props.office) {
      if (isMockDevice()) return props.printForm.overprint ? "模拟套印" : "模拟打印";
      if (props.c.capabilities() && !hasMedia()) return "缺少可用纸张";
      return props.printForm.overprint ? "开始套印" : "开始打印";
    }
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
    // The office PDF already has the selected paper dimensions and layout.
    if (props.office) options.scaling = "none";
    const device = props.c.device();
    if (props.office && device && !ctx.mockDevice) {
      setConfirmation({ file, deviceId: device.deviceId, options });
      printDialog.showModal();
      return;
    }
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
      <Show when={props.office}>
        <dialog class="ofc-printDialog" ref={printDialog} aria-labelledby="ofc-print-confirm-heading" onClose={() => setConfirmation(undefined)}>
          <Show when={confirmation()}>{request => (
            <>
              <h2 id="ofc-print-confirm-heading">{props.printForm.overprint ? "确认原卷套印" : "确认打印"}</h2>
              <p class="ofc-confirmFile" title={request().file.name}>{request().file.name}</p>
              <dl>
                <dt>打印机</dt><dd>{props.c.device()?.name}</dd>
                <dt>纸张</dt><dd>{request().options.mediaSize?.widthMm} × {request().options.mediaSize?.heightMm} mm · {paperTrayLabel(request().options.paperTray!)}</dd>
                <dt>输出</dt><dd>{request().options.copies} 份 · {request().options.duplex ? (request().options.duplexEdge === "shortEdge" ? "双面短边" : "双面长边") : "单面"} · {request().options.color ? "彩色" : "黑白"}</dd>
                <Show when={props.printForm.overprint}>
                  <dt>套印偏移</dt><dd>X {request().options.offsetMm?.x} / Y {request().options.offsetMm?.y} mm</dd>
                </Show>
              </dl>
              <Show when={request().options.paperTray?.startsWith("ipp:")}><p class="ctl-hint">IPP 直印会绕过 Windows 打印队列，请在设备上核对任务。</p></Show>
              <Show when={props.printForm.overprint}><p class="ctl-hint">请确认原卷面朝正确方向，页序与批阅文件一致。</p></Show>
              <div class="ofc-confirmActions">
                <button type="button" class="ctl-quiet" autofocus onClick={() => printDialog.close()}>取消</button>
                <button type="button" class="ctl-primary" disabled={primaryDisabled() || props.pdf !== request().file || props.c.device()?.deviceId !== request().deviceId}
                  onClick={() => { const { file, options } = request(); printDialog.close(); void props.c.submitPrint(file, options); }}>
                  {props.printForm.overprint ? "确认套印" : "确认打印"}
                </button>
              </div>
            </>
          )}</Show>
        </dialog>
      </Show>
      <Show when={props.office}><h2 class="ofc-settingsTitle">{props.mode === "scan" ? "扫描设置" : "打印设置"}</h2></Show>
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
          aria-label={props.office ? "扫描设置" : undefined}
          aria-labelledby={props.office ? undefined : "ctl-tab-scan"}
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
          aria-label={props.office ? "打印设置" : undefined}
          aria-labelledby={props.office ? undefined : "ctl-tab-print"}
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
        <Show when={props.mode === "print" && overprintUnsupported()}>
          <p class="ctl-err" role="status">这台打印机不支持单份、单面、原尺寸套印。</p>
        </Show>
        <Show when={props.office && props.mode === "print" && !props.c.refreshingDevices() && !overprintUnsupported()}>
          <Show when={!props.c.device() || !props.pdf}>
            <p class="ofc-actionHint">{!props.c.device() ? "请选择打印机。" : "文件就绪后即可打印。"}</p>
          </Show>
        </Show>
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
