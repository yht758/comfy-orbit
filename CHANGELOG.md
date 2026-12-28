# Changelog

All notable changes to **ComfyOrbit** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [v1.1.0] - 2026-12-28

### Added
- **On-Demand Instance Spec & Provisioning Model Switching**: Switch single-GPU L4 machine types (`g2-standard-4 / 8 / 12 / 16`) and toggle `SPOT` ↔ `STANDARD` in place while stopped, preserving persistent disks and enforcing `STOP` termination policy.
- **Lossless Zone Migration & Stockout Auto-Fallback**: Automatically detects GCP `stockout` / `ZONE_RESOURCE_POOL_EXHAUSTED` errors on boot and offers one-click actions to migrate via temporary regional machine image to an available sibling zone (keeping Spot, cleaning up the old instance only after the new VM reaches `RUNNING`, and always deleting the temporary image in `finally`), or switch to `STANDARD` on-demand and boot immediately.
- **Cross-Zone Auto-Discovery**: Automatically locates the VM via `instances list` if its zone changes externally and syncs `zone` / `machineType` / `provisioningModel` to `config.json`.
- **Expanded Self-Tests**: Added unit checks for region/URL parsing, stockout detection, `set-machine-type`, `set-scheduling` (SPOT & STANDARD × limited/unlimited), and machine-image migration argument builders.

## [v1.0.0] - 2026-12-28

### Added
- **Lightweight Native Desktop Host**: Built with C# (.NET Framework 4.x x64) and Microsoft Edge WebView2 (~145 KB main executable, zero Electron overhead, fully offline single-file UI).
- **Modern Dual-Theme UI & Launch Animation**: Obsidian Dark & Minimal Light themes with smooth theme switching, GPU-accelerated launch beam splash screen (click to skip or toggle off), Bento telemetry grid, Border Beam status indicator, Shimmer primary button, sliding segmented navigation, and glassmorphism modal dialogs.
- **Zero-Lag Exit Flow**: Non-blocking window close with a 130 ms fade-out animation and background async SSH tunnel cleanup.
- **One-Click Cloud Lifecycle & Private SSH Tunnel**: Automatically starts the existing GCP GPU instance, discovers its ephemeral public IP, establishes a loopback-only SSH port forward (`127.0.0.1`) with strict host-key verification (`StrictHostKeyChecking=yes` + `HostKeyAlias`), and opens ComfyUI once `/system_stats` responds.
- **Customizable Auto-Shutdown Guard**: Choose `1h / 2h / 4h / 6h / 8h / 12h / 24h`, custom `1–24` hours, or unlimited directly from the dashboard timer card, settings page, or start confirmation dialog. Enforces `--instance-termination-action=STOP` (never `DELETE`).
- **Live GPU Telemetry & Cost Estimation**: Polls `/system_stats` every 4 seconds asynchronously for live VRAM and system RAM usage across any CUDA GPU, tracks real uptime and auto-stop countdown from GCP `lastStartTimestamp`, and estimates session cost using a configurable hourly rate.
- **GUI Configuration & Diagnostics**: Edit GCP project, zone, instance name, SSH user, key paths (with file picker), ports, GPU labels, billing account ID, and provisioning model (`SPOT` / `STANDARD`) without touching source code. Includes environment diagnostics, tunnel release button, and color-coded log terminal.
- **Automated Build & Release CI**: GitHub Actions workflow pulling `Microsoft.Web.WebView2` from official NuGet, running `--self-test`, packaging `win-x64` ZIP archives with `SHA256SUMS.txt`, and publishing release assets on `v*` tags.
