<div align="center">

<img src="LogoModern.png" alt="Vacumify — Open-Source Windows Storage Cleaner & MCP Server" width="120" />

# Vacumify

**Fast, local-first Windows disk cleaner, duplicate file finder, AI/LLM bloat hunter, and zero-dependency MCP server.**

[Website](https://kuroi17.github.io/vacumify/) &middot; [npm (`vacumify-mcp`)](https://www.npmjs.com/package/vacumify-mcp) &middot; [Windows Releases](https://github.com/kuroi17/vacumify/releases/latest) &middot; [Glama](https://glama.ai/mcp/servers/kuroi17/Vacumify) &middot; [DevHunt](https://devhunt.org/tool/vacumify)

[![npm version](https://img.shields.io/npm/v/vacumify-mcp?style=flat-square&color=2563EB)](https://www.npmjs.com/package/vacumify-mcp)
[![npm downloads](https://img.shields.io/npm/dw/vacumify-mcp?style=flat-square&color=0EA5E9)](https://www.npmjs.com/package/vacumify-mcp)
[![Platform](https://img.shields.io/badge/Platform-Windows%20%7C%20macOS%20%7C%20Linux-1D4ED8?style=flat-square)](https://kuroi17.github.io/vacumify/)
[![.NET](https://img.shields.io/badge/.NET-10%20WPF-4F46E5?style=flat-square)](https://dotnet.microsoft.com/)
[![Privacy](https://img.shields.io/badge/Privacy-100%25%20Local%20%E2%80%A2%20No%20Telemetry-059669?style=flat-square)](#safety--privacy)

[![kuroi17/Vacumify MCP server](https://glama.ai/mcp/servers/kuroi17/Vacumify/badges/score.svg)](https://glama.ai/mcp/servers/kuroi17/Vacumify)
[![Indexed on TensorBlock MCP Index](https://mcp-index.tensorblock.co/v1/servers/github-kuroi17-vacumify-b90a2be7/badge.svg)](https://www.tensorblock.co/mcp/servers/github-kuroi17-vacumify-b90a2be7)
[![Listed in Awesome MCP Servers](https://sagargupta.online/awesome-mcp-servers/badge.svg)](https://sagargupta.online/awesome-mcp-servers/?q=Vacumify)

<p>
  <a href="https://www.producthunt.com/products/vacumify?embed=true&amp;utm_source=badge-featured&amp;utm_medium=badge&amp;utm_campaign=badge-vacumify" target="_blank" rel="noopener noreferrer"><img alt="Vacumify - Local-first disk cleaner &amp; MCP server for AI coding agents | Product Hunt" width="250" height="54" src="https://api.producthunt.com/widgets/embed-image/v1/featured.svg?post_id=1387554&amp;theme=light&amp;t=1798534751265"></a>
</p>

<img src="docs/assets/demo.gif" alt="Vacumify MCP v1.4 demo — /dev-caches scan, server-enforced 2-step confirmation, and /undo restore" width="760" />

</div>

---

**Vacumify** is an open-source, 100% local storage cleaner with two interfaces: a native **.NET 10 Windows 11 Fluent WPF desktop app** and a standalone, pure Node.js **Model Context Protocol (MCP) server** (`vacumify-mcp`) for **Windows, macOS, and Linux** — built with zero telemetry, server-enforced 2-step confirmation, OS Recycle Bin / Trash safety, and 1-command undo.

## Features

- **Model Context Protocol (MCP) Server** — Connect Vacumify directly to **Claude Code**, **Cursor**, **Claude Desktop**, **Windsurf**, and **Antigravity** via `npx -y vacumify-mcp` (or `Vacumify.exe --mcp`).
- **Server-Enforced 2-Step Confirmation & `--allow-roots`** — Unconfirmed `vacumify_recycle_items` calls automatically return a dry-run preview + 5-minute single-use `confirmToken` bound to the exact paths. Scope operations to approved directories with `--allow-roots`.
- **1-Command Undo (`vacumify_undo` & GUI Undo Last Clean)** — Every recycle batch is logged in `~/.vacumify/history.json` with a `batchId` and can be restored straight back out of the OS Recycle Bin / System Trash.
- **Local AI/LLM & Modern Dev Bloat Hunter** — Detects abandoned project caches (`node_modules`, `.next`, `.nuxt`, `.turbo`, `.venv`, `target`, `bin`/`obj`, Gradle), global package stores (`npm`, `pnpm`, `Bun`, `Yarn`, `pip`, `uv`, `NuGet`, `Cargo`, `Go`), local AI models (**Ollama**, **Hugging Face**, **LM Studio**, **PyTorch**), and **Docker/WSL2 `.vhdx`** bloat with lockfile-aware rebuild commands.
- **1-Click Smart Clean ("Safe Junk Sweep")** — Surfaces zero-risk safe junk: redundant duplicate copies (keeping copy #1 intact), obsolete installers (>30 days untouched), stale temp files (>48 hours), and dead crash dumps.
- **Sub-10s Hybrid Duplicate File Finder** — Parallel multi-core traversal, exact byte-size grouping, 1 KB prefix filtering, and SHA-256 verification (full SHA-256 for files <= 16 MB; 8-point distributed sampling for larger files) with **Keep newest** / **Keep oldest** controls.
- **Instant Disk Usage Rollup & File Triage** — Answer *"Where did my GB go?"* in seconds via `/disk-usage`, plus Forgotten Files (7–90+ days) and Large Files (100 MB+ to 5 GB+) with Active/Dormant/Abandoned project scoring.

## Quick Start (Windows Desktop App)

### Prerequisites
- Windows 10 or Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (or download the standalone binary from [Releases](https://github.com/kuroi17/vacumify/releases/latest))

### Run from Source
```powershell
git clone https://github.com/kuroi17/vacumify.git
cd vacumify
dotnet run --project .\StorageCleaner\StorageCleaner\StorageCleaner.csproj -c Release
```

### Build a Standalone `.exe`
Publish a self-contained Windows x64 build (no .NET runtime required on target PCs):

```powershell
dotnet publish .\StorageCleaner\StorageCleaner\StorageCleaner.csproj -c Release -r win-x64 --self-contained true
```

Output binary:
```text
StorageCleaner\StorageCleaner\bin\Release\net10.0-windows\win-x64\publish\Vacumify.exe
```

## AI Agent Integration (Model Context Protocol / MCP)

Vacumify includes a pure Node.js, zero-dependency **Model Context Protocol (MCP)** server (`vacumify-mcp`) over `stdio` for **Windows, macOS, and Linux** — no desktop GUI installation required.

### Quick Install (npm / npx)

Run directly with zero setup:
```bash
npx -y vacumify-mcp
```

Or install globally:
```bash
npm install -g vacumify-mcp
```

#### Claude Code CLI:
```bash
claude mcp add vacumify npx -y vacumify-mcp
```

#### Claude Desktop / Cursor / Windsurf / Antigravity (`config.json`):
```json
{
  "mcpServers": {
    "vacumify": {
      "command": "npx",
      "args": ["-y", "vacumify-mcp"]
    }
  }
}
```

Optional allowlist scoping: pass `"--allow-roots", "C:\\Users\\You\\Projects,C:\\Users\\You\\Downloads"` (or set `VACUMIFY_ALLOW_ROOTS`) to restrict all MCP operations to approved directories.

#### Install Clean Slash Commands (Antigravity, Claude Code, Cursor):
```bash
npx -y vacumify-mcp install-skills
# Or install to all supported IDEs: npx -y vacumify-mcp install-skills --target all
```

*(Alternatively, point directly to your local executable via `"command": "C:\\path\\to\\Vacumify.exe", "args": ["--mcp"]` or click **Connect AI / MCP** in the GUI sidebar.)*

### 8 Exposed MCP Tools

| Tool | Purpose | Key Options |
| :--- | :--- | :--- |
| `vacumify_disk_usage` | Fast top-level folder breakdown ("Where did my GB go?") + drive capacity | `path`, `limit` (default `15`) |
| `vacumify_scan` | Hybrid SHA-256 duplicate, large file, forgotten file & dev-cache audit | `path`, `forgottenDays` (default `90`), `minLargeFileBytes` (`100 MB`), `minDuplicateBytes` (`100 KB`), `includeHidden` |
| `vacumify_get_dev_caches` | Project caches, global package stores, AI/LLM models & Docker/WSL2 VHDX with risk tiers and rebuild hints | `path`, `olderThanDays`, `includeGlobalCaches` (default `true`) |
| `vacumify_get_safe_junk` | Zero-risk sweep candidates: redundant duplicate copies and obsolete installers/dumps (>30d idle) | `path` |
| `vacumify_clean_temp` | Safely purge or preview stale OS/AppData temp files without touching active/locked files | `olderThanHours` (default `48`), `dryRun` |
| `vacumify_recycle_items` | Move confirmed items to **OS Recycle Bin / System Trash** with server-enforced 2-step `confirmToken` | `paths`, `dryRun`, `confirmToken` |
| `vacumify_undo` | Restore the latest (or specific `batchId`) recycle batch straight out of OS Recycle Bin / Trash | `batchId`, `dryRun` |
| `vacumify_history` | Inspect recent cleanup batches, recycled paths, and lifetime space reclaimed | `limit` (default `10`) |

### Native Slash Commands & MCP Prompts

| Command | Action |
| :--- | :--- |
| `/audit-storage` | Executive storage audit with zero-risk wins and drive-root triage |
| `/disk-usage` | Fast top-folder space breakdown with drive free/used summary |
| `/dev-caches` | Risk-tiered dev caches, package stores, AI/LLM models & rebuild hints |
| `/duplicates` | SHA-256 duplicate clusters with `[KEEP]` vs. `[SAFE TO RECYCLE]` |
| `/forgotten` | Untouched files (>90 days) sorted largest first, ignoring OS noise |
| `/large` | Heavy storage hogs (100 MB+) with recency and activity status |
| `/clean-junk` | Preview and recycle confirmed zero-risk junk to Recycle Bin / Trash |
| `/undo` | Restore the last cleanup batch straight from OS Recycle Bin / Trash |
| `/vacumify` | Quick-reference hub for all cleanup commands |

## Safety & Privacy

- **100% Local & Offline** — No cloud uploads, accounts, ads, telemetry, or background daemons.
- **Server-Enforced 2-Step Confirmation** — Unconfirmed MCP recycle calls automatically fall back to a dry-run preview with a 5-minute single-use `confirmToken` bound to the exact paths.
- **Optional `--allow-roots` Sandboxing** — Lock MCP scans and cleanups to explicitly approved folders.
- **Recycle Bin / Trash Only + 1-Command Undo** — Files are never permanently wiped; restore any batch via `vacumify_undo` or the desktop **Undo Last Clean** button.
- **Protected System Paths & Loop-Safe Traversal** — OS directories (`C:\Windows`, `Program Files`, `ProgramData`, `AppData`, `/System`, `/usr`, `/etc`, `.git`) and symlinks/junctions are strictly guarded and skipped.

---

<div align="center">
  Built with <strong>C# &middot; .NET 10 WPF &middot; Pure Node.js</strong> &mdash; <a href="https://kuroi17.github.io/vacumify/">kuroi17.github.io/vacumify</a>
</div>
