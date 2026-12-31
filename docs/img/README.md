# 仓库视觉资源

| 文件 | 用途 |
| --- | --- |
| [logo.svg](./logo.svg) | 主标志（矢量）。README 顶栏优先用它。 |
| [logo.png](./logo.png) | 与 Agent / 桌面相同的打印机标志 PNG（256×256）。 |
| [logo-128.png](./logo-128.png) | 小图 / 生成 `app.ico`。 |
| [scan.png](./scan.png) / [print.png](./print.png) / [jobs.png](./jobs.png) | 模拟复合机的三页扫描、PDF 打印和任务记录。 |
| [network.png](./network.png) | 「打印 → 添加打印机」弹窗，使用示例私网地址。 |
| `src/OpenTwainPrint.Agent/assets/app.ico` | 由 `logo-128.png` 打成的托盘 / 窗口图标。 |

**整目录必须提交进 Git。** 只写 `src="./docs/img/logo.svg"` 而文件未跟踪时，GitHub 上会 404。`artifacts/` 被 `.gitignore` 忽略，截图不要只放在那里。**不要用合成图或占位图冒充界面。**

## 生成 PNG

任选其一（在仓库根目录）：

```bash
# ImageMagick
magick -background none docs/img/logo.svg -resize 512x512 docs/img/logo.png
magick -background none docs/img/logo.svg -resize 128x128 docs/img/logo-128.png
```

```bash
# Inkscape
inkscape docs/img/logo.svg --export-type=png --export-filename=docs/img/logo.png -w 512 -h 512
```

```bash
# cairosvg (Python)
python -m cairosvg docs/img/logo.svg -o docs/img/logo.png -W 512 -H 512
```

## 更新桌面截图

本组截图使用 Edge 打开本机 Agent 托管的办公界面，视口为 1180 × 820，设备像素比为 1.5。桌面 WebView 和浏览器使用同一套页面。

1. 启用 `OTP_MOCK=1`，使用独立的临时数据目录，选择「模拟复合机」。
2. 模拟扫描三页，等缩略图加载完成后截图。下载多页 PDF，在打印页导入为 `课堂练习.pdf`，等待预览渲染。
3. 打开「添加打印机」，填入示例地址 `192.168.1.20` 后截图。关闭弹窗，不提交示例地址。
4. 提交模拟打印，打开「任务记录」查看结果。可裁去记录下方的空白和弹窗周围多余区域。提交前确认没有真实设备名称、个人路径或用户文档。
