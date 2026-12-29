import { For, Show, type Component } from "solid-js";
import type { Device } from "@open-twain-print/sdk";
import { deviceStatusDetails, deviceStatusSummary, type DeviceStatusMode } from "../lib/deviceStatus";

export const DeviceTelemetryPanel: Component<{
  device: Device | null | undefined;
  mode?: DeviceStatusMode;
}> = (props) => {
  const summary = () => deviceStatusSummary(props.device, props.mode);
  const details = () => deviceStatusDetails(props.device, props.mode);
  const tone = () => {
    const telemetry = props.device?.telemetry;
    const status = props.device?.status.toLowerCase();
    if (status === "offline" || status === "error") return "bad";
    if (telemetry?.live === false || telemetry?.trays?.some((tray) => tray.hasPaper === false)) return "warn";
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
