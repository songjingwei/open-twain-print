import { render } from "solid-js/web";
import { afterEach, expect, it, vi } from "vitest";
import { NetworkPrinters } from "./NetworkPrinters";

afterEach(() => { vi.unstubAllGlobals(); document.body.replaceChildren(); });

it("adds a local IPP printer and explains discovery-only results", async () => {
  const request = vi.fn()
    .mockResolvedValueOnce(new Response("[]"))
    .mockResolvedValueOnce(new Response("discoveryOnly"))
    .mockResolvedValueOnce(new Response('["ipp://192.168.2.7:631/ipp/print"]'))
    .mockResolvedValueOnce(new Response("ok"))
    .mockResolvedValueOnce(new Response("[]"));
  vi.stubGlobal("fetch", request);
  const refresh = vi.fn(async () => {});
  const dispose = render(() => <NetworkPrinters disabled={false} refresh={refresh} />, document.body);
  try {
    const dialog = document.querySelector("dialog")!;
    dialog.showModal = () => { dialog.open = true; };
    document.querySelector("button")!.click();
    await vi.waitFor(() => expect(dialog.textContent).not.toContain("正在读取"));
    const input = dialog.querySelector("input")!;
    input.value = "192.168.2.7";
    input.dispatchEvent(new Event("input", { bubbles: true }));
    dialog.querySelector<HTMLButtonElement>("button[type=submit]")!.click();
    await vi.waitFor(() => expect(dialog.textContent).toContain("无法直接打印 PDF"));
    expect(request).toHaveBeenCalledWith("/api/v1/devices/network-printers/add", expect.objectContaining({
      headers: expect.objectContaining({"X-OTP-Local":"1"}), body: JSON.stringify({address: "192.168.2.7"}),
    }));
    dialog.querySelector<HTMLButtonElement>(".ofc-networkLine button")!.click();
    await vi.waitFor(() => expect(dialog.textContent).toContain("已移除"));
    expect(refresh).toHaveBeenCalledTimes(2);
  } finally { dispose(); }
});
