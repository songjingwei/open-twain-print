import { render } from "solid-js/web";
import { expect, it, vi } from "vitest";
import { AccessPanel } from "./AccessPanel";

it("validates exact origins, confirms each change, and forgets a hidden code", async () => {
  const grant = { origin: "https://school.example:8443", scan: true, print: false };
  const client = {
    origins: vi.fn().mockResolvedValueOnce([]).mockResolvedValueOnce([grant]).mockResolvedValue([]),
    authorize: vi.fn().mockResolvedValue({ code: "one-time", expiresAt: new Date(Date.now() + 60000).toISOString() }),
    revoke: vi.fn().mockResolvedValue({ ok: true }),
  };
  const confirm = vi.spyOn(window, "confirm").mockReturnValue(false);
  const dispose = render(() => <AccessPanel client={client} />, document.body);
  const click = (text: string) => Array.from(document.querySelectorAll("button")).find(b => b.textContent?.includes(text))!.click();
  const wait = () => vi.waitFor(() => expect(document.querySelector("fieldset")?.disabled).toBe(false));
  try {
    click("业务站点授权");
    await wait();
    const input = document.querySelector<HTMLInputElement>('input[type="url"]')!;
    const submit = (value: string) => {
      input.value = value;
      input.dispatchEvent(new Event("input", { bubbles: true }));
      click("授权并生成");
    };
    submit(grant.origin);
    document.querySelector<HTMLInputElement>('input[type="checkbox"]')!.click();
    for (const value of ["http://school.example", "https://*.example", "https://user@school.example", `${grant.origin}/path`]) submit(value);
    expect(confirm).not.toHaveBeenCalled();
    submit(grant.origin);
    expect(confirm).toHaveBeenCalledWith(expect.stringContaining(grant.origin));
    expect(client.authorize).not.toHaveBeenCalled();
    confirm.mockReturnValueOnce(true);
    submit(grant.origin);
    await wait();
    expect(client.authorize).toHaveBeenCalledWith(grant, true);
    expect(document.body.textContent).toContain("one-time");
    click("修改权限");
    expect(document.body.textContent).not.toContain("one-time");
    click("授权并生成");
    expect(client.authorize).toHaveBeenCalledTimes(1);
    click("撤销");
    expect(client.revoke).not.toHaveBeenCalled();
    confirm.mockReturnValueOnce(true);
    click("撤销");
    await wait();
    expect(client.revoke).toHaveBeenCalledWith(grant.origin, true);
    expect(document.body.textContent).toContain("暂无已授权站点");
  } finally {
    dispose();
    confirm.mockRestore();
  }
});
