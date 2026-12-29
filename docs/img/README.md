# 仓库视觉资源

| 文件 | 用途 |
| --- | --- |
| [logo.svg](./logo.svg) | 主标志（矢量）。README 顶栏优先用它。 |
| [logo.png](./logo.png) | 与 Agent / 桌面相同的打印机标志 PNG（256×256）。 |
| [logo-128.png](./logo-128.png) | 小图 / 生成 `app.ico`。 |
| [scan.png](./scan.png) / [print.png](./print.png) / [jobs.png](./jobs.png) | README 里的桌面截图（青绿主题，真实界面）。 |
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

界面改版后，从真实窗口截图覆盖 `scan.png` / `print.png` / `jobs.png`（PNG，去掉个人路径）。不要从被 gitignore 的 `artifacts/` 只引用、不拷贝。
