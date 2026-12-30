# Third-Party Notices

OpenTwainPrint 分发包（包括 `OpenTwainPrint-win-x64.zip` 与内嵌前端静态资源）包含以下第三方开源组件。各组件的版权与许可条款归其各自作者所有。

桌面壳是独立 MyGo 进程（`desktop/OpenTwainPrint.Desktop`），用系统 WebView 加载 Agent 同源办公界面；关窗口会藏到托盘，不停止 Agent。Windows 需要 [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)（Win11 通常已带；Win10 需安装，建议 **1809 x64 及以上**）。无 WebView2 时请用 headless 包或浏览器打开 `http://127.0.0.1:19876/`。

## 1. LGPL 组件与替换说明

### NAPS2.Sdk / NAPS2.Images.Gdi / NAPS2.Images.Skia / NAPS2.Sdk.Worker.Win32 (1.6.1)
- **许可证**：LGPL-2.1-or-later（部分组件可能包含其他兼容开源许可）
- **项目地址**：https://github.com/cyanfish/naps2
- **NuGet 许可页**：https://www.nuget.org/packages/NAPS2.Sdk/1.6.1/License
- **用户替换说明**：`OpenTwainPrint.Agent` 采用常规目录发布（非单文件捆绑、非 AOT 静态链接），发布目录中包含独立的 `NAPS2.*.dll` 与 `NAPS2.Worker.exe`。用户可自行获取上述版本的对应源码编译接口兼容的二进制文件，并直接替换发布目录中的同名文件。

## 2. 其他核心第三方组件

| 组件 | 版本 | 许可证 | 项目地址 |
| --- | --- | --- | --- |
| bblanchon.PDFium.Win32 / Linux / macOS (PDFium；Agent 打印) | 162.0.8230 | Apache-2.0 / BSD-3-Clause | https://github.com/bblanchon/pdfium-binaries |
| SkiaSharp & SkiaSharp.NativeAssets.*（Agent） | 4.156.0 | MIT | https://github.com/mono/SkiaSharp |
| Microsoft.Data.Sqlite | 10.0.13 | MIT | https://github.com/dotnet/efcore |
| System.Drawing.Common | 10.0.13 | MIT | https://github.com/dotnet/winforms |
| .NET / ASP.NET Core Runtime | 10.0 | MIT | https://github.com/dotnet/runtime |
| MyGo（桌面壳运行时） | 1.0.0-beta.19 | MIT / Apache-2.0 | https://github.com/egoist/mygo |
| solid-js（前端静态资源） | 1.9.5 | MIT | https://github.com/solidjs/solid |
| pdfjs-dist（前端静态资源） | 5.7.284 | Apache-2.0 | https://github.com/mozilla/pdf.js |
| pdf-lib（前端静态资源，按需加载） | 1.17.1 | MIT | https://github.com/Hopding/pdf-lib |

> 说明：如本发行包用于商业或校园规模分发，请在正式发版前由法务或合规负责人再次核对所有传递依赖的完整许可证文本。
