import { For, Show, type Component } from "solid-js";
import type { Device } from "@open-twain-print/sdk";
import { deviceStatusDetails, deviceStatusSummary, feederLine, type DeviceStatusMode } from "../lib/deviceStatus";

export const DeviceTelemetryPanel: Component<{
  device: Device | null | undefined;
  mode?: DeviceStatusMode;
  scanFeederFailure?: boolean;
}> = (props) => {
  const summary = () => {
    const status = deviceStatusSummary(props.device, props.mode);
    if (!props.scanFeederFailure) return status;
    return [status.split(" · ").filter(part => part !== feederLine(props.device, props.mode)).join(" · "), "最近一次扫描：缺纸"].filter(Boolean).join(" · ");
  };
  const details = () => {
    const lines = deviceStatusDetails(props.device, props.mode);
    if (!props.scanFeederFailure) return lines;
    const feeder = feederLine(props.device, props.mode);
    const source = props.device?.telemetry?.live ? "设备当前报告" : "上次设备读数";
    const observed = props.device?.telemetry?.observedAt;
    return ["最近一次扫描未能进纸，设备返回缺纸。", ...lines.map(line => line === feeder
      ? `${source}：${line}${observed ? `（${new Date(observed).toLocaleTimeString("zh-CN")}）` : ""}`
      : line)];
  };
  const tone = () => {
    const telemetry = props.device?.telemetry;
    const status = props.device?.status.toLowerCase();
    if (status === "offline" || status === "error") return "bad";
    if (props.scanFeederFailure || (props.mode === "scan" && telemetry?.feederHasPaper === false) || telemetry?.live === false || telemetry?.trays?.some((tray) => tray.hasPaper === false)) return "warn";
    if (status === "online" || status === "idle" || status === "loaded") return "ok";
    return "warn";
  };

  return (
    <Show when={props.device && summary()}>
      <div class="otp-tel">
        <span class={`otp-deviceStatus otp-deviceStatus--${tone()}`}>{summary()}</span>
        <Show when={details().length}>
          <details class="otp-telDetails">
            <summary>纸路与耗材</summary>
            <ul class="otp-telPanel">
              <For each={details()}>{(line) => <li>{line}</li>}</For>
            </ul>
          </details>
        </Show>
      </div>
    </Show>
  );
};
