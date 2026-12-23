import { createSignal, For, onCleanup, onMount, Show } from "solid-js";
import type { OriginGrant, OtpClient, PairingCode } from "@open-twain-print/sdk";
import "./access.css";

type Props = { client: Pick<OtpClient, "origins" | "authorize" | "revoke"> };

function permissions(grant: OriginGrant) {
  return [grant.scan && "扫描及读取扫描页", grant.print && "打印"].filter(Boolean).join("、");
}

function validOrigin(value: string) {
  try {
    const url = new URL(value);
    return url.protocol === "https:" && value === url.origin && value !== location.origin && !value.includes("*");
  } catch {
    return false;
  }
}

export function AccessPanel(props: Props) {
  const [open, setOpen] = createSignal(false);
  return (
    <section class="otp-access" aria-label="业务站点授权">
      <button type="button" aria-expanded={open()} onClick={() => setOpen(!open())}>
        业务站点授权 {open() ? "−" : "+"}
      </button>
      <Show when={open()}><AccessManager client={props.client} /></Show>
    </section>
  );
}

function AccessManager(props: Props) {
  const [list, setList] = createSignal<OriginGrant[]>();
  const [origin, setOrigin] = createSignal("");
  const [scan, setScan] = createSignal(false);
  const [print, setPrint] = createSignal(false);
  const [issued, setIssued] = createSignal<PairingCode & { origin: string }>();
  const [busy, setBusy] = createSignal(false);
  const [error, setError] = createSignal("");
  let disposed = false;
  let timer: ReturnType<typeof setTimeout> | undefined;
  onCleanup(() => {
    disposed = true;
    clearTimeout(timer);
    setIssued(undefined);
  });

  function edit(grant: OriginGrant) {
    setOrigin(grant.origin);
    setScan(grant.scan);
    setPrint(grant.print);
    setIssued(undefined);
    setError("");
  }

  async function update(change?: () => Promise<void>) {
    if (busy()) return;
    setBusy(true);
    setError("");
    setIssued(undefined);
    clearTimeout(timer);
    try {
      if (change) await change();
      if (!disposed) setList(await props.client.origins());
    } catch {
      setList(undefined);
      setError("无法核实授权状态，请检查本机服务并刷新列表。重新生成配对码会使旧会话失效。");
    } finally {
      setBusy(false);
    }
  }
  onMount(() => void update());

  function authorize() {
    const grant = { origin: origin().trim(), scan: scan(), print: print() };
    if (!validOrigin(grant.origin) || !(grant.scan || grant.print)) {
      setError("请填写完整 HTTPS 来源（不含路径、尾斜线、通配符或默认端口），并至少选择一项权限。");
      return;
    }
    if (!window.confirm(`确认授权以下站点并生成一次性配对码？\n\n${grant.origin}\n${permissions(grant)}\n\n将替换该站点的全部权限，旧会话和旧配对码立即失效。`)) return;
    void update(async () => {
      const result = await props.client.authorize(grant, true);
      if (disposed) return;
      setIssued({ ...result, origin: grant.origin });
      timer = setTimeout(() => setIssued(undefined), Math.max(0, Date.parse(result.expiresAt) - Date.now()));
    });
  }

  function revoke(grant: OriginGrant) {
    if (!window.confirm(`确认撤销以下站点的授权？\n\n${grant.origin}\n${permissions(grant)}\n\n该站点的会话和配对码立即失效。`)) return;
    void update(async () => {
      await props.client.revoke(grant.origin, true);
      if (origin().trim() === grant.origin) edit({ origin: "", scan: false, print: false });
    });
  }

  return (
    <div aria-busy={busy()}>
      <p>只授权可信站点。权限覆盖该来源下的所有页面。重新生成配对码将使该站点的旧会话失效。</p>
      <fieldset disabled={busy()}>
        <input aria-label="HTTPS 业务来源" type="url" autocomplete="off" spellcheck={false}
          placeholder="https://school.example" value={origin()} onInput={e => setOrigin(e.currentTarget.value)} />
        <label><input type="checkbox" checked={scan()} onChange={e => setScan(e.currentTarget.checked)} />扫描</label>
        <label><input type="checkbox" checked={print()} onChange={e => setPrint(e.currentTarget.checked)} />打印</label>
        <button type="button" onClick={authorize}>授权并生成配对码</button>
        <button type="button" onClick={() => void update()}>刷新列表</button>
      </fieldset>
      <Show when={issued()}>{code => (
        <div class="otp-issued">
          仅在 {code().origin} 输入一次性配对码 <strong>{code().code}</strong>
          <span>有效至 {new Date(code().expiresAt).toLocaleString()}（本机时间）</span>
          <button type="button" onClick={() => setIssued(undefined)}>隐藏配对码</button>
        </div>
      )}</Show>
      <Show when={error()}><p role="alert">{error()}</p></Show>
      <Show when={list()?.length === 0 && !busy()}><p>暂无已授权站点</p></Show>
      <For each={list()}>{grant => (
        <div class="otp-grant">
          <bdi>{grant.origin}</bdi><span>{permissions(grant)}</span>
          <button type="button" disabled={busy()} onClick={() => edit(grant)}>修改权限 / 重新配对</button>
          <button type="button" disabled={busy()} onClick={() => revoke(grant)}>撤销</button>
        </div>
      )}</For>
    </div>
  );
}
