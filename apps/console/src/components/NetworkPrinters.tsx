import { createSignal, For, Show } from "solid-js";

const failures: Record<string, string> = {
  invalid: "请输入其他设备的局域网 IP，或使用 ipp://、ipps:// 地址。支持 631 端口，IPPS 也支持 443。",
  unsupported: "此平台暂不支持网络直印。",
  unreachable: "无法读取打印机。请检查同一局域网、IPP 路径、网络权限及证书，或添加系统打印队列。",
  limit: "最多保存 16 个地址，请先移除不再使用的地址。",
  busy: "正在处理其他设备，请稍后重试。",
};

export function NetworkPrinters(props: { refresh: () => Promise<void>; disabled: boolean }) {
  let dialog!: HTMLDialogElement;
  const [saved, setSaved] = createSignal<string[]>([]);
  const [address, setAddress] = createSignal("");
  const [pending, setPending] = createSignal(false);
  const [message, setMessage] = createSignal("");

  async function request(action: string, value = "") {
    const response = await fetch(`/api/v1/devices/network-printers/${action}`, {
      method: "POST", headers: { "Content-Type": "application/json", "X-OTP-Local": "1" },
      body: JSON.stringify({ address: value }),
    });
    const text = await response.text();
    if (!response.ok) throw new Error(failures[text] ?? "请在本机办公界面中管理打印机，并检查 Agent 版本。");
    return text;
  }

  async function manage(action: "list" | "add" | "remove", value?: string) {
    if (pending()) return;
    setPending(true);
    setMessage("");
    try {
      if (action !== "list") {
        const result = await request(action, value);
        setAddress("");
        await props.refresh();
        setMessage(action === "remove" ? "已移除保存的地址。自动发现的设备仍会显示。" :
          result === "discoveryOnly" ? "已发现设备，但无法直接打印 PDF。请在系统设置中添加打印机。" : "已添加。请关闭此窗口并从设备列表选择打印机。");
      }
      setSaved(JSON.parse(await request("list")));
    } catch (error) {
      setMessage(error instanceof Error ? error.message : "不能连接本机服务。");
    } finally { setPending(false); }
  }

  return <>
    <button class="ofc-refresh" type="button" disabled={props.disabled} onClick={() => { dialog.showModal(); void manage("list"); }}>添加打印机</button>
    <dialog ref={dialog} class="ofc-network" aria-label="网络打印机">
      <h2>网络打印机</h2>
      <p>自动查找同一局域网内的 IPP 打印机。未找到时，可手动添加可信设备的 IP 地址。</p>
      <form onSubmit={e => { e.preventDefault(); void manage("add", address().trim()); }}>
        <label for="printer-address">IP 地址或 IPP 地址</label>
        <input id="printer-address" required maxLength={384} placeholder="192.168.1.20 或 ipps://192.168.1.20/ipp/print" value={address()} onInput={e => setAddress(e.currentTarget.value)} />
        <p>仅填 IP 时使用未加密的 IPP 直印。IPPS 要求设备证书可信。地址仅保存在本机。</p>
        <Show when={saved().length}><strong>已保存的地址</strong></Show>
        <For each={saved()}>{uri => <div class="ofc-networkLine"><span>{uri}</span><button type="button" disabled={pending()} onClick={() => void manage("remove", uri)}>移除</button></div>}</For>
        <p role="status">{pending() ? "正在读取打印机信息…" : message()}</p>
        <div class="ofc-networkLine"><button type="button" onClick={() => dialog.close()}>关闭</button><button type="submit" disabled={pending() || !address().trim()}>验证并添加</button></div>
      </form>
    </dialog>
  </>;
}
