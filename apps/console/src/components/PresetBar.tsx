import { createSignal, For, onCleanup, onMount, Show } from "solid-js";
import type { ScanColorMode } from "@open-twain-print/sdk";
import { paperTrayLabel, protocolLabel } from "../lib/labels";

export type PresetValues = {
  paperSource?: string; pageSize?: string; widthMm?: number; heightMm?: number;
  dpi?: number; colorMode?: ScanColorMode; jpegQuality?: number; pageLimit?: number;
  brightness?: number; contrast?: number; autoDeskew?: boolean; autoCrop?: boolean; skipBlankPages?: boolean;
  paperTray?: string; copies?: number; color?: boolean; duplex?: boolean;
  duplexEdge?: "longEdge" | "shortEdge"; scaling?: "fit" | "none";
};
type Preset = PresetValues & {id:string; name:string};
type Config = {version:number; kind:string; presets:Preset[]};
type Snapshot = {revision:string; config:Config};

export function PresetBar(props: {
  kind: "scan" | "print";
  disabled: boolean;
  office?: boolean;
  overprint?: boolean;
  capture: () => PresetValues | undefined;
  apply: (preset: PresetValues) => boolean;
}) {
  const [snapshot, setSnapshot] = createSignal<Snapshot>();
  const [busy, setBusy] = createSignal(false);
  const [message, setMessage] = createSignal("");
  const [id, setId] = createSignal("");
  const [name, setName] = createSignal("");
  const [open, setOpen] = createSignal(false);
  const [dialogMode, setDialogMode] = createSignal<"manage" | "save">("manage");
  let dialogTrigger: HTMLElement | undefined;
  let officeDetails: HTMLDetailsElement | undefined;
  let dialogEl: HTMLDialogElement | undefined;
  let manageBtn: HTMLButtonElement | undefined;
  const presets = () => snapshot()?.config.presets ?? [];
  const selected = () => presets().find(p => p.id === id());
  const available = () => presets().filter(p => {
    if (props.kind === "scan") return true;
    if (!props.overprint) return p.id !== "overprint";
    return p.copies === 1 && p.duplex === false && p.scaling === "none";
  });
  const summary = (p: Preset) => {
    const paper = p.pageSize || (p.widthMm && p.heightMm ? `${p.widthMm} × ${p.heightMm} mm` : undefined);
    return (props.kind === "scan"
      ? [paper, p.paperSource && protocolLabel(p.paperSource), p.dpi && `${p.dpi} DPI`, p.colorMode && protocolLabel(p.colorMode)]
      : [paper, p.paperTray && paperTrayLabel(p.paperTray), `${p.copies} 份`, p.duplex ? "双面" : "单面", p.color ? "彩色" : "黑白", p.scaling === "fit" ? "适合纸张" : "原尺寸"]
    ).filter(Boolean).join(" · ");
  };
  const select = (p?: Preset) => { setId(p?.id ?? ""); setName(p?.name ?? ""); };
  const title = props.kind === "scan" ? "扫描预设" : "打印预设";
  const manageLabel = `管理${title}`;
  function pickFile() {
    const picker = document.createElement("input");
    picker.type = "file";
    picker.accept = ".json";
    picker.onchange = () => void importFile(picker.files?.[0]);
    picker.click();
  }

  async function request(action: "read" | "replace" | "reset", config?: unknown) {
    if (busy()) return;
    setBusy(true);
    try {
      const response = await fetch(`/api/v1/presets/${props.kind}/${action}`, {
        method:"POST", credentials:"omit", redirect:"error", mode:"same-origin",
        headers:{"Content-Type":"application/json", "X-OTP-Local":"1"},
        body:JSON.stringify({revision:snapshot()?.revision, config}),
      });
      const result = await response.json();
      if (!response.ok) return setMessage(result?.error?.message ?? "无法更新预设，请刷新后重试。");
      setSnapshot(result);
      select();
      setMessage(action === "read" ? "" : "本机预设已更新。");
      if (action === "replace" && dialogMode() === "save") closeManage();
    } catch { setMessage("无法读取或保存预设，请刷新后重试。"); }
    finally { setBusy(false); }
  }
  onMount(() => void request("read"));

  function save(mode: "new" | "copy" | "update") {
    const source = selected();
    const label = name().trim();
    const key = mode === "update" ? source?.id : crypto.randomUUID();
    if (!key || !label || presets().some(p => p.id !== key && p.name.toLowerCase() === label.toLowerCase()))
      return setMessage("请输入不重复的预设名称。");
    const values = mode === "copy" ? source : props.capture();
    if (!values) return setMessage("请先选择设备并检查参数。");
    const next = {...values, id:key, name:label};
    if (mode === "update" && !confirm(`用当前参数覆盖「${source?.name}」？`)) return;
    const list = mode === "update" ? presets().map(p => p.id === key ? next : p) : [...presets(), next];
    void request("replace", {...snapshot()!.config, presets:list});
  }
  async function importFile(file?: File) {
    if (!file) return;
    if (file.size > 1024 * 1024) return setMessage("预设文件不能超过 1 MB。");
    try {
      const config = JSON.parse(await file.text());
      if (confirm(`用 ${file.name} 替换本机${title}？`)) await request("replace", config);
    } catch { setMessage("无法解析 JSON 文件。"); }
  }
  function download() {
    const link = document.createElement("a");
    link.href = URL.createObjectURL(new Blob([JSON.stringify(snapshot()!.config, null, 2)], {type:"application/json"}));
    link.download = `${props.kind}-presets.json`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
  }
  function applySelected() {
    const p = selected();
    if (!p) return setMessage("请先选择预设。");
    setMessage(props.apply(p) ? `已应用「${p.name}」，请确认参数。` : "当前设备不支持该预设，参数未变。");
  }
  function openManage(mode: "manage" | "save" = "manage", trigger?: HTMLElement) {
    const dialog = dialogEl;
    if (!dialog) return;
    if (props.office) {
      select();
      setMessage("");
    }
    setDialogMode(mode);
    dialogTrigger = trigger;
    if (!dialog.open) dialog.showModal();
    setOpen(true);
    queueMicrotask(() => {
      dialog.querySelector<HTMLElement>(mode === "save" ? "input" : "select, input, button:not([disabled])")?.focus();
    });
  }
  function applyOffice(preset: Preset) {
    const ok = props.apply(preset);
    setMessage(ok ? `已填入「${preset.name}」，可以继续调整。` : "当前设备不支持此组合，请检查设备、纸型和单双面设置。");
    if (ok && officeDetails) {
      officeDetails.open = false;
      officeDetails.querySelector("summary")?.focus();
    }
  }
  function closeManage() {
    dialogEl?.close();
  }
  function onDialogClose() {
    setOpen(false);
    queueMicrotask(() => (dialogTrigger ?? manageBtn)?.focus());
  }
  function onDialogKey(e: KeyboardEvent) {
    if (e.key !== "Tab" || !dialogEl?.open) return;
    const nodes = [...dialogEl.querySelectorAll<HTMLElement>("button, [href], input, select, textarea, [tabindex]:not([tabindex='-1'])")]
      .filter(el => !el.hasAttribute("disabled") && el.tabIndex !== -1);
    if (!nodes.length) return;
    const first = nodes[0]!;
    const last = nodes.at(-1)!;
    if (e.shiftKey && document.activeElement === first) {
      e.preventDefault();
      last.focus();
    } else if (!e.shiftKey && document.activeElement === last) {
      e.preventDefault();
      first.focus();
    }
  }
  onCleanup(() => {
    if (dialogEl?.open) dialogEl.close();
  });

  return <section class="preset-bar" aria-label={title}>
    <Show when={props.office} fallback={<div class="preset-compact">
      <select
        class="preset-select"
        aria-label={title}
        disabled={props.disabled || busy()}
        value={id()}
        onChange={e => select(presets().find(p => p.id === e.currentTarget.value))}
      >
        <option value="">选择预设</option>
        <For each={presets()}>{p => <option value={p.id}>{p.name}</option>}</For>
      </select>
      <button type="button" class="preset-apply" disabled={props.disabled || busy() || !selected()} onClick={applySelected}>应用</button>
      <button type="button" class="preset-manage" ref={manageBtn} aria-haspopup="dialog" aria-expanded={open()} aria-controls={`preset-manage-${props.kind}`} aria-label={manageLabel} onClick={e => openManage("manage", e.currentTarget)}>管理</button>
    </div>}>
      <details class="ofc-preset" ref={officeDetails}>
        <summary>
          <span>{title}<small>一键填入常用设置</small></span>
        </summary>
        <div class="ofc-presetBody">
          <Show when={available().length} fallback={<p>{busy() ? "正在读取…" : props.kind === "print" && !props.overprint ? "还没有普通打印预设。调好纸张、纸盒等设置后，即可保存。红笔套印预设在「原卷套印」中。" : "还没有可用预设。调好设置后，即可保存。"}</p>}>
            <For each={available()}>{preset => (
              <button type="button" class="ofc-presetChoice" disabled={props.disabled || busy()} onClick={() => applyOffice(preset)}>
                <span>{preset.name}<small>{summary(preset)}</small></span><span aria-hidden="true">›</span>
              </button>
            )}</For>
          </Show>
          <Show when={props.disabled && !busy()}><p>选择可用设备后，即可应用或保存预设。</p></Show>
          <div class="ofc-presetActions">
            <button type="button" class="ctl-quiet" disabled={props.disabled || busy() || !snapshot()} onClick={e => openManage("save", e.currentTarget)}>保存当前设置</button>
            <button type="button" class="ofc-link" aria-label={manageLabel} onClick={e => openManage("manage", e.currentTarget)}>管理预设</button>
          </div>
        </div>
      </details>
    </Show>
    <dialog
      ref={dialogEl}
      id={`preset-manage-${props.kind}`}
      class="preset-dialog"
      aria-labelledby={`preset-manage-title-${props.kind}`}
      onClose={onDialogClose}
      onCancel={e => { e.preventDefault(); closeManage(); }}
      onKeyDown={onDialogKey}
      onClick={e => { if (e.target === dialogEl) closeManage(); }}
    >
      <div class="preset-dialog-head">
        <h2 id={`preset-manage-title-${props.kind}`}>{dialogMode() === "save" ? "保存当前设置" : manageLabel}</h2>
        <button type="button" class="preset-dialog-close" aria-label="关闭" onClick={closeManage}>×</button>
      </div>
      <Show when={dialogMode() === "manage"}>
      <label class="preset-field">编辑对象
        <select value={id()} onChange={e => select(presets().find(p => p.id === e.currentTarget.value))}>
          <option value="">新建预设</option>
          <For each={presets()}>{p => <option value={p.id}>{p.name}</option>}</For>
        </select>
      </label>
      </Show>
      <label class="preset-field">预设名称
        <input type="text" maxLength={40} value={name()} placeholder={props.kind === "scan" ? "例如：作业扫描 · A4 单面" : "例如：讲义 · A4 双面"} onInput={e => setName(e.currentTarget.value)} onKeyDown={e => { if (e.key === "Enter" && dialogMode() === "save" && !props.disabled && !busy() && snapshot() && name().trim()) save("new"); }}/>
      </label>
      <p class="preset-note">{props.kind === "scan" ? "下次点击预设即可填入进纸方式、纸张和图像设置。" : "保存纸张、纸盒、份数、色彩、缩放和翻边。文件、页码和套印偏移单独设置。"}</p>
      <Show when={dialogMode() === "manage"} fallback={
        <div class="preset-group ofc-presetSave">
          <button type="button" onClick={closeManage}>取消</button>
          <button type="button" class="preset-primary" disabled={busy() || !name().trim() || !snapshot() || props.disabled} onClick={() => save("new")}>保存预设</button>
        </div>
      }>
      <div class="preset-group" role="group" aria-label="预设编辑">
        <button type="button" class="preset-primary" disabled={busy() || !snapshot() || props.disabled} onClick={() => save("new")}>另存当前</button>
        <button type="button" disabled={busy() || !snapshot() || !selected() || props.disabled} onClick={() => save("update")}>覆盖</button>
        <button type="button" disabled={busy() || !snapshot() || !selected()} onClick={() => save("copy")}>复制为新名称</button>
        <button type="button" class="preset-danger" disabled={busy() || !snapshot() || !selected()} onClick={() => {
          if (confirm(`删除「${selected()?.name}」？`)) void request("replace", {...snapshot()!.config, presets:presets().filter(p => p.id !== id())});
        }}>删除</button>
      </div>
      <div class="preset-group" role="group" aria-label="预设文件">
        <button type="button" disabled={busy() || !snapshot()} onClick={pickFile}>导入</button>
        <button type="button" disabled={busy() || !snapshot()} onClick={download}>导出</button>
        <button type="button" disabled={busy()} onClick={() => void request("read")}>刷新预设</button>
        <button type="button" disabled={busy() || !snapshot()} onClick={() => {if (confirm(`恢复默认${title}并移除自定义项？`)) void request("reset");}}>恢复默认</button>
      </div>
      </Show>
      <small role="status">{open() ? message() : ""}</small>
    </dialog>
    <Show when={!open() && message()}><small role="status">{message()}</small></Show>
  </section>;
}
