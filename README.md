<div align="center">
  <img src="docs/logo.png" alt="ComfyOrbit Logo" width="88" height="88" />
  <h1>ComfyOrbit</h1>
  <p><b>云轨控制台</b> · 专为 <b>Google Cloud GPU ComfyUI</b> 打造的轻量级 Windows 桌面启动器</p>
  <p>
    <a href="https://github.com/yht758/comfy-orbit/releases/latest"><img src="https://img.shields.io/github/v/release/yht758/comfy-orbit?color=10B981&label=Release" alt="Latest Release" /></a>
    <a href="https://github.com/yht758/comfy-orbit/actions/workflows/build.yml"><img src="https://github.com/yht758/comfy-orbit/actions/workflows/build.yml/badge.svg" alt="Build Status" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?logo=windows&logoColor=white" alt="Platform" />
    <img src="https://img.shields.io/badge/.NET%204.x-WebView2-512BD4" alt="Runtime" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-zinc.svg" alt="License" /></a>
  </p>
  <p>
    <b>简体中文</b> | <a href="README_EN.md">English</a>
    &nbsp;·&nbsp;
    <a href="https://github.com/yht758/comfy-orbit/releases/latest">立即下载</a>
    &nbsp;·&nbsp;
    <a href="#快速开始">快速开始</a>
    &nbsp;·&nbsp;
    <a href="#架构与安全设计">架构与安全</a>
    &nbsp;·&nbsp;
    <a href="#常见问题">常见问题</a>
  </p>
</div>

<br />

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/preview-dark.png" alt="ComfyOrbit Dark Theme" />
      <br />
      <sub><b>黑曜石深色主题</b></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/preview-light.png" alt="ComfyOrbit Light Theme" />
      <br />
      <sub><b>极简瓷白主题</b></sub>
    </td>
  </tr>
</table>

---

## 为什么选择 ComfyOrbit？

在 Google Cloud（尤其是使用 Spot 抢占式 GPU 实例）上跑 ComfyUI 时，最头疼的通常是：**命令行繁琐、容易忘记关机烧钱、开放公网端口不安全、以及桌面壳太臃肿**。ComfyOrbit 将控制面、安全隧道和实时遥测收敛进一个约 **145 KB** 的原生 Windows 程序中：

| 对比维度 | 手动 `gcloud` + `ssh` | 直接开放公网 8188 | Electron 打包工具 | **ComfyOrbit** |
| :--- | :---: | :---: | :---: | :---: |
| 主程序体积 | — | — | 120–200 MB | **~145 KB**（系统自带运行时） |
| WebUI 公网暴露面 | 无 | 高风险 | 视实现而定 | **零暴露**（仅绑定 `127.0.0.1`） |
| 固定公网 IP 费用 | 可选 | 通常需要 | 可选 | **无需购买**（动态 IP 自动发现） |
| 防忘关机自动停机 | 手动敲参数 | 无 | 无 | **内置 1–24h / 不限时可视化保护** |
| 实时显存 & 内存监控 | 需 SSH `nvidia-smi` | 仅网页端 | 部分支持 | **每 4 秒异步原生卡片展示** |
| 关闭窗口响应 | — | — | 易残留进程 | **零同步阻塞淡出退出** |

---

## 核心功能

- **一键全自动生命周期**：点击开机后自动完成 `实例启动 → 等待动态 IP → 建立私有 SSH 隧道 → 检测 /system_stats → 打开浏览器` 全流程，停机时二次确认 `TERMINATED` 才视为真正关机。
- **可调自动关机保护**：提供 `1h / 2h / 4h / 6h / 8h / 12h / 24h / 不限时` 快捷胶囊与自定义 `1–24` 整数小时输入；支持在**开机确认框内直接改时长**（开机前自动写入云端再启动）。强制锁定 `--instance-termination-action=STOP`，**绝不删除磁盘**。
- **按需换规格 & Spot 缺货自动换区** *(v1.1.0)*：支持关机态原地秒切单卡 L4 规格（`g2-standard-4/8/12/16`）与 `SPOT` ↔ `STANDARD` 按需模式；开机遇到 `stockout` 缺货时自动弹窗，可一键通过临时机器镜像**无损迁移至同区域有货可用区**（新实例 `RUNNING` 后才释放旧实例并自动删除临时镜像），或原地切按需版立即启动。
- **实时 GPU 遥测与费用估算**：直接读取 GCP `lastStartTimestamp` 与 `maxRunDuration` 计算真实已运行时长与停机倒计时（重启程序不丢计时）；支持 L4 / T4 / A100 等任意 CUDA 显卡的显存与内存占用进度条，并按配置单价实时估算本次费用。
- **全图形化配置与环境体检**：无需改代码即可在「设置」页编辑项目、实例、可用区、SSH 用户、密钥路径、端口、单价及 `SPOT` / `STANDARD` 模式；内置 5 项环境体检（CLI、实例配置、私钥、`known_hosts`、端口占用）与一键释放残留隧道。
- **克制且精致的视觉动效**：内置品牌光束启动动画（可点击跳过或在设置中关闭）、深浅双主题记忆、Border Beam 状态流光边框、Shimmer 主按钮、分段滑动导航、内置毛玻璃弹窗与彩色分级日志终端。

---

## 架构与安全设计

```mermaid
flowchart LR
    subgraph Local["Windows 本机"]
        UI["ComfyOrbit (WebView2 界面)"]
        CLI["gcloud CLI (管控面)"]
        SSH["OpenSSH 私有隧道\n127.0.0.1:localPort"]
        Browser["本地浏览器"]
        UI --> CLI
        UI --> SSH
        Browser -->|"HTTP localhost"| SSH
    end

    subgraph GCP["Google Cloud 虚拟机 (无公网 WebUI 端口)"]
        Compute["Compute Engine API\n启停 / 查询 / maxRunDuration"]
        SSHD["sshd :22\nStrictHostKeyChecking + 受限公钥"]
        Comfy["ComfyUI\n127.0.0.1:remotePort"]
        SSHD -->|"Loopback"| Comfy
    end

    CLI -->|"HTTPS OAuth"| Compute
    SSH -->|"加密转发 (动态 IP)"| SSHD
```

- **严格主机校验**：强制启用 `StrictHostKeyChecking=yes`、`HostKeyAlias=<instanceName>`、`IdentitiesOnly=yes` 与 `UserKnownHostsFile`，防止中间人攻击。
- **零硬编码敏感信息**：开源仓库不含任何个人配置、私钥、凭据或微软闭源 DLL（构建脚本自动从官方 NuGet 拉取 `Microsoft.Web.WebView2`）。

---

## 快速开始

### 前置条件
1. **系统**：Windows 10 / 11（x64，自带 .NET Framework 4.x 与 Microsoft Edge WebView2 运行时）。
2. **云端实例**：已在 Google Cloud 创建好 GPU 虚拟机，且 ComfyUI 监听在云端 `127.0.0.1:8188`。
3. **CLI 工具**：已安装并登录 [Google Cloud CLI](https://docs.cloud.google.com/sdk/docs/install-sdk)（运行 `gcloud auth login`）。
4. **SSH 材料**：本机已准备好 SSH 私钥和对应的 `known_hosts` 校验文件（强烈建议使用无 shell 权限的受限转发密钥，参考下方折叠说明）。

### 方式一：下载开箱即用版（推荐）
1. 前往 [**Releases**](https://github.com/yht758/comfy-orbit/releases/latest) 下载 `ComfyOrbit-v1.1.1-win-x64.zip`。
2. 解压到任意英文或中文目录（建议 D 盘），双击运行 `ComfyOrbit.exe`。
3. 可选：使用 `SHA256SUMS.txt` 校验压缩包完整性：
   ```powershell
   Get-FileHash .\ComfyOrbit-v1.1.1-win-x64.zip -Algorithm SHA256
   ```

### 方式二：从源码一键构建
```powershell
git clone https://github.com/yht758/comfy-orbit.git
cd comfy-orbit
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

构建完成后输出位于 `dist\ComfyOrbit.exe`（自动包含 `dist\webview2\` 与 `config.example.json`），并会自动运行 `--self-test` 校验核心逻辑。

### 首次配置
1. 启动 `ComfyOrbit.exe`，进入顶部「**设置**」页。
2. 在 **Google Cloud CLI** 卡片确认已识别 `gcloud.cmd`，点击「Google 登录」完成授权。
3. 在 **实例与 SSH 配置** 卡片填写 `项目 ID`、`实例名`、`可用区`、`SSH 用户名`，点击「选择」定位私钥与 `known_hosts` 文件，然后点击「**保存配置**」。
4. 切回「**工作台**」，点击「刷新」确认状态后即可一键开机使用。

> **配置存储位置**：若程序同级目录存在 `config.json`（便携模式），优先读写该文件；否则自动读写 `%LOCALAPPDATA%\ComfyOrbit\config.json`。

---

## 配置项参考 (`config.json`)

| 字段 | 类型 | 默认值 | 说明 |
| :--- | :---: | :---: | :--- |
| `projectId` | `string` | `""` | Google Cloud 项目 ID（必填） |
| `zone` | `string` | `"asia-northeast1-c"` | 实例所在可用区（必填） |
| `instanceName` | `string` | `""` | Compute Engine 实例名（必填） |
| `machineType` | `string` | `"g2-standard-4"` | 当前机型规格（支持在「换配置」中切换 `g2-standard-4/8/12/16`） |
| `sshUser` | `string` | `""` | 云端 SSH 用户名（必填） |
| `sshKeyPath` | `string` | `""` | 本机 SSH 私钥绝对路径 |
| `knownHostsPath` | `string` | `""` | 本机 `known_hosts` 校验文件绝对路径 |
| `localPort` | `number` | `18188` | 本机 `127.0.0.1` 映射端口 |
| `remotePort` | `number` | `8188` | 云端 ComfyUI 监听端口 |
| `gpuLabel` | `string` | `"Cloud GPU"` | 未连接时卡片显示的显卡文案 |
| `regionLabel` | `string` | `"GPU"` | 顶部标题栏右侧徽标短名 |
| `hourlyCostUsd` | `number` | `0.52` | 单价估算（美元/小时，仅用于显示参考） |
| `billingAccountId` | `string` | `""` | 选填，填写后「额度」按钮直达该账单 Credits 页 |
| `provisioningModel` | `string` | `"SPOT"` | `"SPOT"`（抢占式）或 `"STANDARD"`（按需） |

---

## 云端环境参考

<details>
<summary><b>1. 创建仅允许端口转发的受限 SSH 隧道密钥（推荐）</b></summary>

在本机生成无交互口令的专用隧道密钥：
```powershell
ssh-keygen -t ed25519 -N "" -f "$HOME\.ssh\comfyui_tunnel_key" -C "comfyui-tunnel"
```

在云端 `/home/<sshUser>/.ssh/authorized_keys2`（或 `authorized_keys`）中追加公钥，并加上最小权限限制：
```text
restrict,port-forwarding,permitopen="127.0.0.1:8188",command="/bin/false" ssh-ed25519 AAAA... comfyui-tunnel
```

随后通过可信渠道（如已认证的 GCP Console SSH 或 `gcloud compute ssh`）获取主机指纹写入本机 `known_hosts`，首列别名设为你的 `instanceName`：
```text
comfyui-spot ssh-ed25519 AAAA...
```
</details>

<details>
<summary><b>2. 云端 ComfyUI systemd 开机自启服务模板</b></summary>

`/etc/systemd/system/comfyui-cloud.service`：
```ini
[Unit]
Description=ComfyUI Private Web Service
After=network.target

[Service]
Type=simple
User=YOUR_USER
WorkingDirectory=/home/YOUR_USER/ComfyUI
ExecStart=/home/YOUR_USER/comfyui-venv/bin/python main.py --listen 127.0.0.1 --port 8188
Environment=PYTHONUNBUFFERED=1
Restart=on-failure
RestartSec=10

[Install]
WantedBy=multi-user.target
```

启用服务：
```bash
sudo systemctl daemon-reload
sudo systemctl enable --now comfyui-cloud.service
```
</details>

---

## 常见问题

**Q：为什么虚拟机运行中不能修改自动关机时长？**  
Google Cloud `instances set-scheduling` API 强制要求实例处于 `TERMINATED`（已关机）状态才能修改 `maxRunDuration`。请先点击「停止虚拟机」，再调整时长；或直接关机后在「一键开机」弹窗里选择新时长一步启动。

**Q：关闭浏览器网页或直接关掉 ComfyOrbit 窗口会停止计费吗？**  
**不会。** 关闭网页不会影响云端虚拟机；若选择「仅关闭窗口（保持运行）」，服务器仍会继续计费。只有看到实例状态变为 `TERMINATED` 才表示计算计费已停止。

**Q：Spot 实例为什么有时候开机失败或中途自己关了？**  
Spot 抢占式实例价格低廉但没有容量保证，当可用区 GPU 资源紧张时可能无法启动或被平台回收。建议长任务拆分成小批并及时把生成的图片/视频下载到本地。

**Q：提示本地 `18188` 端口被占用怎么办？**  
打开「设置 → 环境体检」查看占用状态。如果是本程序启动的隧道进程，点「释放隧道」即可；如果是外部旧 SSH 会话，结束对应 `ssh.exe` 或在配置中更换 `localPort`。

---

## 费用与安全免责声明

- 本工具仅调用你本机已授权的 `gcloud` 与 `ssh`，不会上传任何凭据或遥测数据。
- 关机后持久磁盘、快照等资源仍可能产生存储费用；Google Cloud 预算提醒并非硬性消费上限，界面费用估算仅供参考，请以 Google Cloud 实时账单为准。
- 请务必妥善保管本地 SSH 私钥，不要提交到任何公共代码仓库或网盘。

## 项目结构

```text
├── .github/workflows/build.yml   # CI 自动构建与 Tag Release 发布
├── build.ps1                     # 一键构建、自检与 Release ZIP 打包脚本
├── CHANGELOG.md                  # 版本更新日志
├── config.example.json           # 配置模板
├── docs/                         # 品牌 Logo 与深/浅双主题预览图
├── LICENSE                       # MIT 开源协议
├── README.md                     # 中文文档
├── README_EN.md                  # 英文文档
└── src/
    ├── ComfyLauncher.cs          # C# WinForms + WebView2 宿主与异步核心逻辑
    ├── ui.html                   # 离线单文件前端界面（无外网 CDN 依赖）
    └── IconMaker.cs              # 多分辨率矢量图标生成器
```

## License

基于 [MIT License](LICENSE) 开源。欢迎提交 Issue 与 Pull Request 一起改进 ComfyOrbit。

> **第三方组件与商标声明**：二进制 Release 包内附带的 Microsoft Edge WebView2 组件版权归 Microsoft Corporation 所有，适用微软 WebView2 SDK 许可（详见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)）。本项目为独立开源工具，与 Comfy Org、Google Cloud、NVIDIA 或 Microsoft 无官方隶属或背书关系。
