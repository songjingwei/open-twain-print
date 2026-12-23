import { createClient, OtpError } from "./index.js";

// Pin this to your Agent. Never derive it from a query parameter or a message.
const baseUrl = "http://127.0.0.1:19876";
const el = id => document.getElementById(id);
el("origin").textContent = location.origin;
let active, stop, previewUrl;

function clearSession() {
  stop?.();
  stop = undefined;
  active = undefined;
  if (previewUrl) URL.revokeObjectURL(previewUrl);
  el("preview").hidden = true;
  el("preview").removeAttribute("src");
  el("jobs").replaceChildren();
  for (const id of ["scan", "print", "watch", "refresh"]) el(id).disabled = true;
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
    el("scan").disabled = !session.scan;
    el("print").disabled = !session.print;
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
  const [devices, scans, prints] = await Promise.all([
    client.devices(), scan ? client.jobs("scan") : [], print ? client.jobs("print") : [],
  ]);
  if (current !== active) return;
  el("status").textContent = `可用设备 ${devices.map(d => d.name).join("、")}`;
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

for (const kind of ["scan", "print"]) {
  el(kind).onclick = () => run(async current => {
    const file = el("file").files[0];
    if (kind === "print" && !file) {
      el("status").textContent = "请先选择测试 PDF。";
      return;
    }
    el(kind).disabled = true;
    try {
      const job = kind === "scan"
        ? await current.client.scan({ deviceId: "mock-scanner", mockPages: 1 })
        : await current.client.print(file, { deviceId: "mock-printer" });
      if (current === active) el("status").textContent = `已受理 ${job.jobId}，请刷新查看进度。`;
    } finally {
      if (current === active) el(kind).disabled = false;
    }
  });
}
window.addEventListener("pagehide", clearSession);
