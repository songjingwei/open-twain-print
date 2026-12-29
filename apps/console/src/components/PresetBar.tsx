import { createSignal, For, onMount, Show } from "solid-js";
import type { ScanColorMode } from "@open-twain-print/sdk";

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
  capture: () => PresetValues | undefined;
  apply: (preset: PresetValues) => boolean;
}) {
  const [snapshot, setSnapshot] = createSignal<Snapshot>();
  const [busy, setBusy] = createSignal(false);
  const [message, setMessage] = createSignal("");
  const [id, setId] = createSignal("");
  const [name, setName] = createSignal("");
  const presets = () => snapshot()?.config.presets ?? [];
  const selected = () => presets().find(p => p.id === id());
  const select = (p?: Preset) => { setId(p?.id ?? ""); setName(p?.name ?? ""); };
  const title = props.kind === "scan" ? "扫描预设" : "打印预设";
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
  return <section class="preset-bar" aria-label={title}>
    <div class="preset-actions">
      <For each={presets()}>{p => <button type="button" disabled={props.disabled || busy()} onClick={() => {
        select(p);
        setMessage(props.apply(p) ? `已应用「${p.name}」，请确认参数。` : "当前设备不支持该预设，参数未变。");
      }}>{p.name}</button>}</For>
    </div>
    <details><summary>管理{title}</summary>
      <div class="paper-settings">
        <label>编辑对象<select value={id()} onChange={e => select(presets().find(p => p.id === e.currentTarget.value))}>
          <option value="">新建预设</option>
          <For each={presets()}>{p => <option value={p.id}>{p.name}</option>}</For>
        </select></label>
        <label>预设名称<input type="text" maxLength={40} value={name()} placeholder="例如 三年级周测" onInput={e => setName(e.currentTarget.value)}/></label>
        <small>只保存当前{props.kind === "scan" ? "扫描参数" : "纸张、纸盒、份数、色彩、缩放和翻边"}。请勿填写学生信息。</small>
        <fieldset class="preset-actions" disabled={busy() || !snapshot()}>
          <button type="button" disabled={props.disabled} onClick={() => save("new")}>另存当前</button>
          <button type="button" disabled={!selected() || props.disabled} onClick={() => save("update")}>覆盖</button>
          <button type="button" disabled={!selected()} onClick={() => save("copy")}>复制为新名称</button>
          <button type="button" disabled={!selected()} onClick={() => {
            if (confirm(`删除「${selected()?.name}」？`)) void request("replace", {...snapshot()!.config, presets:presets().filter(p => p.id !== id())});
          }}>删除</button>
          <button type="button" onClick={pickFile}>导入</button>
          <button type="button" onClick={download}>导出</button>
          <button type="button" onClick={() => {if (confirm(`恢复默认${title}并移除自定义项？`)) void request("reset");}}>恢复默认</button>
        </fieldset>
        <button type="button" class="ctl-opt" disabled={busy()} onClick={() => void request("read")}>刷新预设</button>
      </div>
    </details>
    <Show when={message()}><small role="status">{message()}</small></Show>
  </section>;
}
