<div align="center">
  <img src="docs/logo.png" alt="ComfyOrbit Logo" width="88" height="88" />
  <h1>ComfyOrbit</h1>
  <p>Lightweight Windows control deck for <b>Google Cloud GPU ComfyUI</b> instances — private SSH tunneling, live VRAM telemetry, and customizable auto-shutdown protection.</p>
  <p>
    <a href="https://github.com/yht758/comfy-orbit/releases/latest"><img src="https://img.shields.io/github/v/release/yht758/comfy-orbit?color=10B981&label=Release" alt="Latest Release" /></a>
    <a href="https://github.com/yht758/comfy-orbit/actions/workflows/build.yml"><img src="https://github.com/yht758/comfy-orbit/actions/workflows/build.yml/badge.svg" alt="Build Status" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?logo=windows&logoColor=white" alt="Platform" />
    <img src="https://img.shields.io/badge/.NET%204.x-WebView2-512BD4" alt="Runtime" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-zinc.svg" alt="License" /></a>
  </p>
  <p>
    <a href="README.md">简体中文</a> | <b>English</b>
    &nbsp;·&nbsp;
    <a href="https://github.com/yht758/comfy-orbit/releases/latest">Download</a>
    &nbsp;·&nbsp;
    <a href="#quick-start">Quick Start</a>
    &nbsp;·&nbsp;
    <a href="#architecture--security">Architecture</a>
    &nbsp;·&nbsp;
    <a href="#faq">FAQ</a>
  </p>
</div>

<br />

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/preview-dark.png" alt="ComfyOrbit Dark Theme" />
      <br />
      <sub><b>Obsidian Dark Theme</b></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/preview-light.png" alt="ComfyOrbit Light Theme" />
      <br />
      <sub><b>Minimal Light Theme</b></sub>
    </td>
  </tr>
</table>

---

## Highlights

- **Tiny Native Footprint**: ~145 KB x64 executable powered by Windows `.NET Framework 4.x` + `Edge WebView2` — fully offline single-file UI, zero Electron bloat.
- **Zero Public Ports & No Static IP Needed**: Dynamically resolves your VM's ephemeral IP via `gcloud`, then opens a loopback-only OpenSSH tunnel (`127.0.0.1`) with `StrictHostKeyChecking=yes` and `HostKeyAlias`.
- **Customizable Auto-Shutdown Guard**: Pick `1h / 2h / 4h / 6h / 8h / 12h / 24h`, custom `1–24` integer hours, or unlimited. Update it before boot directly inside the start confirmation dialog; always enforces `--instance-termination-action=STOP` (never `DELETE`).
- **On-Demand Spec Switching & Lossless Zone Migration** *(v1.1.0)*: Switch single-GPU L4 machine types (`g2-standard-4/8/12/16`) and toggle `SPOT` ↔ `STANDARD` in place while stopped. Automatically detects GCP `stockout` errors on boot and offers one-click migration via temporary regional machine image to an available sibling zone (only deletes old instance after the new VM is `RUNNING`, and always cleans up temporary images in `finally`), or switching to `STANDARD` on-demand.
- **Live Telemetry & Cost Estimation**: Polls `/system_stats` every 4 seconds asynchronously for VRAM and RAM bars across any CUDA GPU, tracks real uptime and shutdown countdown from GCP `lastStartTimestamp`, and estimates session spend.
- **Zero-Lag Exit**: Non-blocking close flow with a 130 ms fade-out animation and background async SSH cleanup.
- **GUI Config & Built-in Diagnostics**: Configure project, zone, instance name, SSH user, key files, ports, hourly rate, billing ID, and provisioning model (`SPOT` / `STANDARD`) from the Settings tab.

---

## Architecture & Security

```mermaid
flowchart LR
    subgraph Local["Windows Machine"]
        UI["ComfyOrbit (WebView2 UI)"]
        CLI["gcloud CLI (Control Plane)"]
        SSH["OpenSSH Tunnel\n127.0.0.1:localPort"]
        Browser["Local Browser"]
        UI --> CLI
        UI --> SSH
        Browser -->|"HTTP localhost"| SSH
    end

    subgraph GCP["Google Cloud VM (No Public WebUI Port)"]
        Compute["Compute Engine API\nStart / Stop / maxRunDuration"]
        SSHD["sshd :22\nStrictHostKeyChecking + Restricted Key"]
        Comfy["ComfyUI\n127.0.0.1:remotePort"]
        SSHD -->|"Loopback"| Comfy
    end

    CLI -->|"HTTPS OAuth"| Compute
    SSH -->|"Encrypted Forward"| SSHD
```

---

## Quick Start

### Prerequisites
- Windows 10 / 11 (x64) with .NET Framework 4.x and Edge WebView2 Runtime.
- A Google Cloud GPU VM running ComfyUI bound to `127.0.0.1:8188`.
- [Google Cloud CLI](https://docs.cloud.google.com/sdk/docs/install-sdk) installed and signed in (`gcloud auth login`).
- An SSH private key and verified `known_hosts` file (a restricted port-forwarding-only key is strongly recommended).

### Option A: Download Release (Recommended)
1. Download `ComfyOrbit-v1.1.0-win-x64.zip` from [**Releases**](https://github.com/yht758/comfy-orbit/releases/latest).
2. Extract and run `ComfyOrbit.exe` (optionally verify integrity using `SHA256SUMS.txt`).
3. Open **Settings**, complete `gcloud` login if needed, fill in your instance & SSH details, and click **Save**.

### Option B: Build from Source
```powershell
git clone https://github.com/yht758/comfy-orbit.git
cd comfy-orbit
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

To build a release ZIP and SHA-256 checksum locally:
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -PackageZip -Version v1.0.0
```

> **Note**: No proprietary DLLs are committed to the repository. `build.ps1` downloads `Microsoft.Web.WebView2` automatically from official NuGet and runs `--self-test`.

---

## Configuration (`config.json`)

Portable `config.json` next to `ComfyOrbit.exe` takes precedence; otherwise `%LOCALAPPDATA%\ComfyOrbit\config.json` is used.

| Field | Type | Default | Description |
| :--- | :---: | :---: | :--- |
| `projectId` | `string` | `""` | GCP project ID (required) |
| `zone` | `string` | `"asia-northeast1-c"` | Compute Engine zone (required) |
| `instanceName` | `string` | `""` | VM instance name (required) |
| `machineType` | `string` | `"g2-standard-4"` | Machine type (`g2-standard-4/8/12/16` switchable via GUI) |
| `sshUser` | `string` | `""` | SSH username on the VM (required) |
| `sshKeyPath` | `string` | `""` | Local SSH private key path |
| `knownHostsPath` | `string` | `""` | Local `known_hosts` verification file path |
| `localPort` | `number` | `18188` | Local loopback port |
| `remotePort` | `number` | `8188` | Remote ComfyUI loopback port |
| `gpuLabel` | `string` | `"Cloud GPU"` | Idle GPU display label |
| `regionLabel` | `string` | `"GPU"` | Short badge text in title bar |
| `hourlyCostUsd` | `number` | `0.52` | Reference hourly cost (USD) for estimation |
| `billingAccountId` | `string` | `""` | Optional billing account ID for direct Credits link |
| `provisioningModel` | `string` | `"SPOT"` | `"SPOT"` or `"STANDARD"` |

---

## FAQ

- **Why can't I change auto-shutdown duration while the VM is running?**  
  GCP `instances set-scheduling` only allows updating `maxRunDuration` when the instance is `TERMINATED`. Stop the VM first, or choose the new limit right inside the start confirmation dialog before booting.
- **Does closing the browser stop billing?**  
  No. Billing stops only when the VM state reaches `TERMINATED`.
- **Will persistent disks still cost money while stopped?**  
  Yes, storage and snapshots may still incur charges. Cost estimates in the UI are approximate; always check Google Cloud Billing.

## License

Released under the [MIT License](LICENSE). See [CHANGELOG.md](CHANGELOG.md) for release notes.

> **Third-Party & Trademark Notice**: The Microsoft Edge WebView2 binaries bundled in Release archives are Copyright © Microsoft Corporation and governed by the Microsoft Edge WebView2 SDK License (see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)). ComfyOrbit is an independent open-source project and is not affiliated with or endorsed by Comfy Org, Google Cloud, NVIDIA, or Microsoft.
