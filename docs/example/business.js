import { createClient, OtpError } from "./index.js";

// Pin this to your Agent. Never derive it from a query parameter or a message.
const baseUrl = "http://127.0.0.1:19876";
const el = id => document.getElementById(id);
el("origin").textContent = location.origin;
let active, stop, previewUrl;

const pickers = { scan: el("scanner"), print: el("printer") };
const selected = {};

function resetDevice(kind) {
  delete selected[kind];
  const settings = el(`${kind}Settings`);
  settings.hidden = settings.disabled = el(kind).disabled = true;
  el(`${kind}Form`).reset();
  el(kind === "scan" ? "pageSize" : "mediaSize").onchange = null;
  if (kind === "print") {
    el("queueSizes").hidden = true;
    el("queueSizes").replaceChildren();
  }
}

function clearSession() {
  stop?.();
  stop = undefined;
  active = undefined;
  if (previewUrl) URL.revokeObjectURL(previewUrl);
  el("preview").hidden = true;
  el("preview").removeAttribute("src");
  el("jobs").replaceChildren();
  for (const kind of Object.keys(pickers)) {
    resetDevice(kind);
    pickers[kind].replaceChildren();
    pickers[kind].onchange = null;
    el(`${kind}Form`).hidden = true;
  }
  el("paperSource").onchange = null;
  for (const id of ["discover", "watch", "refresh"]) el(id).disabled = true;
  for (const id of ["connection", "session", "status"]) el(id).textContent = "";
}

function expired() {
  clearSession();
  el("status").textContent = "授权失效，请在控制台重新授权并配对。";
}

async function run(action) {
  const current = active;
  if (!current) return;
  try {
    await action(current);
  } catch (error) {
    if (active !== current) return;
    if (error instanceof OtpError && error.status === 401) return expired();
    el("status").textContent = error instanceof OtpError && error.status === 403
      ? "权限不足，请检查站点授权。"
      : "请求失败，请检查服务和站点授权。提交结果不明时请先刷新任务，切勿直接重试。";
  }
}

function watch() {
  stop?.();
  el("watch").disabled = true;
  stop = active.client.watch(() => {
    el("status").textContent = "任务有变化，请刷新查看最新快照。";
  }, state => {
    if (state === "unauthorized") return expired();
    el("connection").textContent = {
      connecting: "正在连接事件服务…", connected: "事件已连接", degraded: "事件连接中断，正在重试…",
      disconnected: "已停止重试，请检查服务与授权，手动重连或重新配对。",
    }[state];
    el("watch").disabled = state !== "disconnected";
  });
}

el("pair").onclick = async () => {
  clearSession();
  const code = el("code").value.trim();
  el("code").value = "";
  if (!code) return;
  el("pair").disabled = true;
  try {
    const client = createClient({ baseUrl, console: false });
    const session = await client.pair(code);
    active = { client, ...session };
    el("session").textContent = `已配对 ${session.origin}，有效至 ${new Date(session.expiresAt).toLocaleString()}`;
    el("refresh").disabled = false;
    el("discover").disabled = false;
    el("discover").click();
    watch();
    el("refresh").click();
  } catch {
    el("status").textContent = "配对失败，请检查来源、配对码、本机服务及浏览器网络权限。";
  } finally {
    el("pair").disabled = false;
  }
};
el("watch").onclick = watch;

el("refresh").onclick = () => run(async current => {
  const { client, scan, print } = current;
  const [scans, prints] = await Promise.all([
    scan ? client.jobs("scan") : [], print ? client.jobs("print") : [],
  ]);
  if (current !== active) return;
  el("jobs").replaceChildren();
  for (const job of [...scans, ...prints]) {
    const item = document.createElement("li");
    item.textContent = `${job.kind} ${job.jobId} ${job.status} `;
    if (job.kind === "scan" && job.pageCount) {
      const button = document.createElement("button");
      button.textContent = "查看首页";
      button.onclick = () => run(async () => {
        const [page] = await client.pages(job.jobId);
        const blob = await client.page(job.jobId, page.pageId);
        if (current !== active) return;
        if (previewUrl) URL.revokeObjectURL(previewUrl);
        previewUrl = URL.createObjectURL(blob);
        el("preview").src = previewUrl;
        el("preview").hidden = false;
      });
      item.append(button);
    }
    el("jobs").append(item);
  }
});

function choices(id, values, label = String) {
  el(id).replaceChildren(...values.map(value => new Option(label(value), String(value))));
  if (!values.length) el(id).add(new Option("无可用选项", ""));
}

function range(id, limits) {
  const input = el(id);
  input.parentElement.hidden = input.disabled = !limits;
  input.value = "";
  if (limits) {
    input.min = limits.min;
    input.max = limits.max;
    input.placeholder = `${limits.min} 至 ${limits.max}`;
  }
}

function sizeLabel(size) {
  if (size.widthMm == null) return size.name;
  return `${size.name ? `${size.name} · ` : ""}${size.widthMm} × ${size.heightMm} mm`;
}

function rangeLabel(bounds) {
  return ["Width", "Height"].map(axis => {
    const min = bounds[`min${axis}Mm`];
    const step = bounds[`step${axis}Mm`];
    return `${axis === "Width" ? "宽" : "高"} ${min ?? "下限未知"} 至 ${bounds[`max${axis}Mm`]} mm，` +
      (step == null ? "步长未知" : `步长 ${step} mm`);
  }).join("；");
}

function sizePicker(kind, paper, legacy) {
  const sizes = paper?.sizes ?? legacy;
  const ranges = paper?.customRanges ?? [];
  el(`${kind}SizeSource`).textContent = paper ? `来源 ${paper.source}` : "";
  const picker = el(kind === "scan" ? "pageSize" : "mediaSize");
  const custom = el(`${kind}Custom`);
  picker.replaceChildren(...sizes.map((s, i) => new Option(sizeLabel(s), String(i))),
    ...ranges.map((r, i) => new Option(`自定义 ${i + 1} · ${rangeLabel(r)}`, `custom-${i}`)));
  if (!picker.length) picker.add(new Option("无可用尺寸", ""));
  picker.onchange = () => {
    const bounds = ranges[picker.selectedIndex - sizes.length];
    custom.hidden = custom.disabled = !bounds;
    el(`${kind}Range`).textContent = bounds ? rangeLabel(bounds) : "";
    for (const axis of ["Width", "Height"]) {
      const input = el(kind + axis);
      input.value = "";
      input.setCustomValidity("");
      if (!bounds) continue;
      input.min = bounds[`min${axis}Mm`] ?? 0;
      input.max = bounds[`max${axis}Mm`];
      input.step = bounds[`step${axis}Mm`] ?? "any";
      input.oninput = () => input.setCustomValidity(input.valueAsNumber <= 0 ? "请输入正数" : "");
    }
  };
  picker.onchange();
  return () => {
    const size = sizes[picker.selectedIndex];
    if (!size) return { widthMm: el(`${kind}Width`).valueAsNumber, heightMm: el(`${kind}Height`).valueAsNumber };
    return kind === "scan" ? { name: size.name } : { widthMm: size.widthMm, heightMm: size.heightMm };
  };
}

function showQueueSizes(paper) {
  const panel = el("queueSizes");
  panel.hidden = false;
  panel.textContent = "只读队列，不能提交打印。";
  if (!paper) {
    panel.append("未读到驱动纸型，请稍后重新选择队列。");
    return;
  }
  for (const source of paper.sources?.length ? paper.sources : [paper]) {
    const title = document.createElement("h3");
    title.textContent = `${source.source} · ${source.sizes.length} 个纸型`;
    const list = document.createElement("ul");
    for (const text of [...source.sizes.map(sizeLabel), ...source.customRanges.map(r => `自定义 · ${rangeLabel(r)}`)]) {
      const item = document.createElement("li");
      item.textContent = text;
      list.append(item);
    }
    panel.append(title, list);
    if (!source.customRanges.length) panel.append("此来源未明确提供自定义尺寸范围。");
  }
}

function scanSettings(caps) {
  let pageSize;
  const source = el("paperSource");
  const sources = caps.scanSources;
  choices("paperSource", sources?.map(s => s.paperSource) ?? caps.paperSources);
  source.onchange = () => {
    const limits = sources?.find(s => s.paperSource === source.value) ?? caps;
    choices("dpi", limits.dpi);
    choices("colorMode", limits.colorModes);
    // Never combine custom ranges from different sources.
    const paper = limits.paperSizes ?? (sources?.length > 1 ? undefined : caps.scanPaperSizes);
    const legacy = (limits.pageSizes ?? caps.pageSizes).map(name =>
      caps.scanPaperSizes?.sizes.find(size => size.name === name) ?? { name });
    pageSize = sizePicker("scan", paper, legacy);
  };
  source.onchange();
  choices("format", caps.formats);
  range("jpegQuality", caps.jpegQualityRange);
  return () => ({
    paperSource: source.value, dpi: Number(el("dpi").value),
    colorMode: el("colorMode").value, pageSize: pageSize(), format: el("format").value,
    ...(caps.jpegQualityRange && { jpegQuality: el("jpegQuality").valueAsNumber }),
  });
}

function printSettings(caps) {
  const limits = caps.printOptions;
  if (!limits) return;
  choices("paperTray", caps.paperTrays ?? []);
  const paper = caps.printPaperSizes;
  const mediaSize = sizePicker("print", paper, limits.mediaSizes);
  choices("scaling", limits.scalingModes);
  choices("duplex", limits.duplex, value => value ? "双面" : "单面");
  choices("color", limits.color, value => value ? "彩色" : "黑白");
  range("copies", limits.copies);
  range("x", limits.offsetMm);
  range("y", limits.offsetMm);
  return () => ({
    paperTray: el("paperTray").value, mediaSize: mediaSize(),
    scaling: el("scaling").value, copies: el("copies").valueAsNumber,
    offsetMm: { x: el("x").valueAsNumber, y: el("y").valueAsNumber },
    duplex: el("duplex").value === "true", color: el("color").value === "true",
  });
}

function listDevices(kind, devices) {
  const picker = pickers[kind];
  const flag = kind === "scan" ? "canScan" : "canPrint";
  const available = devices.filter(d => d.deviceId && (d.discoveryOnly ? kind === "print" : d[flag]));
  picker.replaceChildren(new Option(available.length ? "请选择设备" : "无可用设备", ""));
  for (const d of available) {
    const label = d.discoveryOnly ? "只读队列" : d.mock ? "模拟" : "真机";
    picker.add(new Option(`${label} · ${d.name} · ${d.protocol ?? d.deviceId}`, d.deviceId));
  }
  picker.onchange = () => run(async current => {
    const device = available.find(d => d.deviceId === picker.value);
    resetDevice(kind);
    if (!device) return;
    picker.value = device.deviceId;
    const selection = selected[kind] = { device };
    const caps = await current.client.capabilities(device.deviceId);
    if (selected[kind] !== selection) return;
    if (device.discoveryOnly) return showQueueSizes(caps.printPaperSizes);
    selection.options = kind === "scan" ? scanSettings(caps) : printSettings(caps);
    if (!selection.options) {
      el("status").textContent = "Agent 未提供打印参数范围，请升级后再试。";
      return;
    }
    const settings = el(`${kind}Settings`);
    settings.hidden = settings.disabled = el(kind).disabled = false;
  });
}

el("discover").onclick = () => run(async current => {
  el("discover").disabled = true;
  for (const kind of Object.keys(pickers)) {
    resetDevice(kind);
    pickers[kind].replaceChildren();
    el(`${kind}Form`).hidden = !current[kind];
  }
  try {
    const devices = await current.client.discover();
    if (current !== active) return;
    for (const kind of Object.keys(pickers)) {
      if (current[kind]) listDevices(kind, devices);
    }
  } finally {
    if (current === active) el("discover").disabled = false;
  }
});

for (const [kind, picker] of Object.entries(pickers)) {
  el(`${kind}Form`).onsubmit = event => {
    event.preventDefault();
    run(async current => {
      const selection = selected[kind];
      if (!current[kind] || !selection?.options || el(kind).disabled) return;
      const { device } = selection;
      if (picker.value !== device.deviceId || device.discoveryOnly) return;
      if (!device.mock && !confirm(`确认在真机 ${device.name} (${device.deviceId}) 上${kind === "scan" ? "扫描" : "打印"}？`)) return;
      const options = { deviceId: device.deviceId, ...selection.options() };
      el(kind).disabled = true;
      try {
        const job = kind === "scan"
          ? await current.client.scan(options)
          : await current.client.print(el("file").files[0], options);
        if (current === active) el("status").textContent = `已受理 ${job.jobId}，请刷新查看进度。`;
      } finally {
        if (selected[kind] === selection) el(kind).disabled = false;
      }
    });
  };
}
window.addEventListener("pagehide", clearSession);
