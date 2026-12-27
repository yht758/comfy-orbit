# ComfyOrbit

> Cloud GPU Control Deck for **Google Cloud ComfyUI** instances — modern WebView2 UI, private SSH tunneling (no public ports), live VRAM telemetry, and customizable auto-shutdown protection.

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?logo=windows&logoColor=white)](#)
[![Runtime](https://img.shields.io/badge/.NET%20Framework-4.x%20%2B%20WebView2-512BD4)](#)
[![CI](https://github.com/yht758/comfy-orbit/actions/workflows/build.yml/badge.svg)](https://github.com/yht758/comfy-orbit/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-10B981.svg)](LICENSE)

**ComfyOrbit** 是一款轻量、高颜值的 **Google Cloud 云端 GPU ComfyUI 桌面控制台**（主程序约 130 KB，无 Electron 臃肿依赖），让你无需敲 `gcloud` / `ssh` 命令，也能安全、省钱地一键开关机并实时监控显存。

<table>
  <tr>
    <td align="center"><img src="docs/preview-dark.png" alt="Dark Theme Preview" width="380" /><br/><sub><b>黑曜石深色主题</b></sub></td>
    <td align="center"><img src="docs/preview-light.png" alt="Light Theme Preview" width="380" /><br/><sub><b>极简瓷白主题</b></sub></td>
  </tr>
</table>

---

## 核心特性

- **一键开关机 & 自动建立私有 SSH 隧道**
  - 动态获取虚拟机公网 IP，无需额外购买静态 IP。
  - 仅在 `127.0.0.1` 本地转发端口，启用 `StrictHostKeyChecking=yes` + `HostKeyAlias`，**不暴露任何公网 WebUI 端口**。
- **自定义自动关机保护（防忘关机烧钱）**
  - 支持快捷预设 `1h / 2h / 4h / 6h / 8h / 12h / 24h / 不限时` 或自定义 `1–24` 整数小时。
  - 可在「运行计时」卡片随时调整，或在**开机确认框中直接修改**（开机前自动先应用新时长）。
  - 强制锁定 `--instance-termination-action=STOP`（停机保留磁盘，**绝不触发 `DELETE`**）。
- **实时遥测与费用估算**
  - 每 4 秒异步读取 `/system_stats`，实时展示 GPU 显存进度条与系统内存占用（自动适配 L4 / T4 / A100 等任意显卡）。
  - 基于 GCP 真实 `lastStartTimestamp` 计算已运行时长与自动停机倒计时，按可配置单价实时估算本次费用，并提供一键直达 Credits 余额页 / 控制台。
- **现代桌面体验，关闭零卡顿**
  - 融合 Bento Grid、Border Beam 流光边框、Shimmer 按钮、分段滑动导航、内置毛玻璃确认弹窗与可开关的品牌启动动画。
  - 零同步 I/O 退出流：关闭窗口即刻淡出隐藏，后台异步清理 SSH 隧道进程，告别卡死。
- **图形化配置与环境体检**
  - 无需修改源码，可在「设置」页直接配置项目 ID、实例名、可用区、SSH 用户、私钥路径、端口、单价与实例模式（`SPOT` / `STANDARD`）。
  - 内置环境体检（`gcloud.cmd`、SSH 私钥、`known_hosts`、本地端口占用检查与一键释放隧道）及彩色分级日志终端。

---

## 快速开始

### 前置条件
1. Windows 10 / 11（x64，系统自带 .NET Framework 4.x 与 Edge WebView2 运行时）。
2. 已在 Google Cloud 创建好运行 ComfyUI（监听 `127.0.0.1:8188`）的 GPU 虚拟机。
3. 本机已安装并登录 [Google Cloud CLI](https://docs.cloud.google.com/sdk/docs/install-sdk)（`gcloud auth login`）。
4. 已在本机准备好 SSH 私钥与 `known_hosts` 主机指纹校验文件（推荐为隧道配置仅允许端口转发、无交互式 shell 的受限密钥）。

### 构建方式
仓库不包含任何闭源二进制文件。运行 `build.ps1` 会自动从官方 NuGet 拉取 `Microsoft.Web.WebView2` DLL、生成应用图标、编译 `x64` 主程序并执行内置自检：

```powershell
git clone https://github.com/yht758/comfy-orbit.git
cd comfy-orbit
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

或者直接前往 GitHub Actions 下载自动构建的 `ComfyOrbit-win-x64` 产物。

### 首次配置
1. 运行 `dist\ComfyOrbit.exe`（也可以先将 `config.example.json` 复制到 `dist\config.json` 填写）。
2. 打开右上角「**设置**」页：
   - 确认 `Google Cloud CLI` 已就绪并完成 `Google 登录`；
   - 填写你的 `项目 ID`、`实例名`、`可用区`、`SSH 用户名`，并通过「选择」按钮指定本机私钥和 `known_hosts` 文件；
   - 可选填写 `账单 ID`、`预估单价 ($/h)` 与实例模式（`SPOT` / `STANDARD`）；
   - 点击「保存配置」。
3. 切回「**工作台**」，点击「刷新」确认实例状态后即可一键开机使用。

> 配置文件保存优先级：若程序同级目录存在 `config.json`（便携模式），优先读写该文件；否则读写 `%LOCALAPPDATA%\ComfyOrbit\config.json`。

---

## 安全与费用提示

- **请勿提交敏感文件**：`.gitignore` 已默认忽略 `config.json`、`*known_hosts*`、`*.key`、`*.pem` 与构建产物。
- **关闭网页 ≠ 关机**：必须以启动器或 Google Cloud 返回 `TERMINATED` 状态为准才算真正停止计算计费。
- **Spot 回收与磁盘费用**：Spot 实例可能因容量不足无法启动或在运行中被回收；关机后持久磁盘等资源仍可能产生存储费用。预算提醒不是硬性消费上限，费用估算仅供参考，请以 Google Cloud 实时账单为准。

---

## 目录结构

```text
├── .github/workflows/build.yml   # GitHub Actions 自动构建
├── build.ps1                     # 一键构建脚本（自动拉取 WebView2 NuGet）
├── config.example.json           # 配置模板
├── docs/                         # 深色 / 浅色预览截图
└── src/
    ├── ComfyLauncher.cs          # C# WinForms + WebView2 宿主与异步逻辑
    ├── ui.html                   # 离线单文件前端界面（无外网 CDN 依赖）
    └── IconMaker.cs              # 多分辨率矢量图标生成器
```

## License

[MIT](LICENSE)
