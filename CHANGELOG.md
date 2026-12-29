# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html)
once a `v*` GitHub Release exists. Until then, treat `main` as unreleased.

## [Unreleased]

### Added

- Install `-Headless` / `--headless` (`OTP_HEADLESS`; GUI vs headless as one Agent).
- Windows per-user Inno Setup installer (`OpenTwainPrint-win-x64-setup.exe`): wizard, HKCU autostart via `start-agent.vbs`, optional Authenticode when a cert is configured.
- Smaller **headless** artifacts without `desktop/`：`OpenTwainPrint-win-x64-headless-setup.exe` / `-headless.zip`，以及 macOS / Linux 的 `*-headless.zip`。同一 Agent，浏览器控制台仍可用。
- Production Agent hides mock devices (`OTP_MOCK=1` or Development to list them).
- Docs: README, overview, building, FAQ treat GUI and headless as equal run modes of `OpenTwainPrint.Agent` (browser console always available; closing the window does not stop jobs; headless is not a Windows service).
- Delete finished job history: `POST /api/v1/{scan|print}/jobs/{jobId}/purge`; desktop and console show **删除** on completed / cancelled / failed rows.

### Changed

- Windows / macOS / Linux 发行包去掉 pdb、createdump、调试器辅助 dll、控制台 source map 和静态资源的 `.gz`/`.br` 副本，安装体积明显下降。Agent 与 Desktop 仍各自 self-contained（Skia 主版本不同，不能共用一份运行时）。

### Fixed

- (none yet under a versioned release)

[Unreleased]: https://github.com/songjingwei/open-twain-print/compare/HEAD
