import { Show, type Component } from "solid-js";
import type { Device } from "@open-twain-print/sdk";
import { wsStateLabel, type WsState } from "../lib/jobs";
import { protocolLabel } from "../lib/labels";
import { deviceStatusLabel } from "../lib/deviceStatus";
import "./StatusBar.css";

function ChevronDownIcon() {
  return (
    <svg
      class="otp-connectChevron"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
    >
      <path d="M6 9l6 6 6-6" />
    </svg>
  );
}

export const StatusBar: Component<{
  serviceOk: boolean | null;
  serviceMode: string;
  appVersion?: string;
  update?: {
    currentVersion: string;
    latestVersion?: string | null;
    updateAvailable: boolean;
    busyBlocked: boolean;
    status: string;
  } | null;
  updateBusy?: boolean;
  onCheckUpdate?: () => void;
  onApplyUpdate?: () => void;
  wsState: WsState;
  device: Device | null;
  lastRefreshAt: Date | null;
  onRefreshAll: () => void;
  refreshBusy: boolean;
}> = (props) => {
  const serviceText = () => {
    if (props.serviceOk === null) return "检测中";
    if (props.serviceOk) {
      const mode = props.serviceMode
        ? protocolLabel(props.serviceMode)
        : "";
      return mode ? `正常 · ${mode}` : "正常";
    }
    return "不可用";
  };

  const serviceTone = () => {
    if (props.serviceOk === null) return "warn";
    return props.serviceOk ? "ok" : "bad";
  };

  const wsTone = () => {
    if (props.wsState === "connected") return "ok";
    if (props.wsState === "degraded") return "warn";
    return "warn";
  };

  const aggregateTone = () => {
    if (props.serviceOk === false) return "bad";
    if (props.wsState === "connected" && props.serviceOk) return "ok";
    return "warn";
  };

  const summaryLabel = () => {
    if (props.serviceOk === false) return "连接异常";
    if (props.wsState === "connected" && props.serviceOk) return "连接正常";
    if (props.wsState === "connecting") return "连接中";
    return "部分降级";
  };

  const deviceLine = () => {
    const d = props.device;
    if (!d) return "未发现设备";
    return `${d.name} · ${deviceStatusLabel(d)}`;
  };

  return (
    <div class="otp-connect">
      <details>
        <summary class="otp-connectTrigger" aria-label={`连接状态：${summaryLabel()}`}>
          <span
            class={`otp-connectDot otp-connectDot--${aggregateTone()}`}
            aria-hidden="true"
          />
          <span class="otp-connectLabel">{summaryLabel()}</span>
          <ChevronDownIcon />
        </summary>
        <div class="otp-connectPanel" role="region" aria-label="连接状态详情">
          <dl class="otp-connectRows">
            <div class="otp-connectRow">
              <dt>服务</dt>
              <dd class={`otp-connectVal--${serviceTone()}`}>{serviceText()}</dd>
            </div>
            <div class="otp-connectRow">
              <dt>事件</dt>
              <dd class={`otp-connectVal--${wsTone()}`}>
                {wsStateLabel(props.wsState)}
              </dd>
            </div>
          </dl>
          <p class="otp-connectMeta">设备：{deviceLine()}</p>
          {props.lastRefreshAt && (
            <p class="otp-connectMeta">
              上次刷新：{props.lastRefreshAt.toLocaleString("zh-CN")}
            </p>
          )}
          <p class="otp-connectMeta">Agent 版本：{props.appVersion || "未知"}</p>
          <Show when={props.update?.updateAvailable}>
            <p class="otp-connectMeta">可更新到 {props.update?.latestVersion}</p>
          </Show>
          <div class="otp-connectFooter">
            <button
              type="button"
              class="otp-connectRefresh"
              disabled={props.refreshBusy}
              onClick={() => props.onRefreshAll()}
            >
              {props.refreshBusy ? "刷新中…" : "刷新服务、设备与任务"}
            </button>
            <button
              type="button"
              class="otp-connectRefresh"
              disabled={props.updateBusy}
              onClick={() => props.onCheckUpdate?.()}
            >
              {props.updateBusy ? "检查中…" : "检查 Agent 更新"}
            </button>
            <Show when={props.update?.updateAvailable}>
              <button
                type="button"
                class="otp-connectRefresh"
                disabled={props.updateBusy}
                onClick={() => props.onApplyUpdate?.()}
              >
                安装 Agent 更新
              </button>
            </Show>
          </div>
        </div>
      </details>
    </div>
  );
};
