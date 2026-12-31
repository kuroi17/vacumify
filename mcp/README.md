<div align="center">

<img src="https://raw.githubusercontent.com/kuroi17/Vacumify/master/LogoModern.png" alt="Vacumify — Local-First Storage Cleaner & MCP Server" width="120" />

# Vacumify MCP (`vacumify-mcp`)

**Fast, local-first storage cleaner, duplicate file finder, AI/ML bloat hunter, and dev-cache auditor for AI agents.**

[![npm version](https://img.shields.io/npm/v/vacumify-mcp?style=flat-square&color=2563EB)](https://www.npmjs.com/package/vacumify-mcp)
[![Platform](https://img.shields.io/badge/Platform-Windows%20%7C%20macOS%20%7C%20Linux-1D4ED8?style=flat-square)](https://github.com/kuroi17/Vacumify)
[![Dependencies](https://img.shields.io/badge/Dependencies-Zero%20(Pure%20Node.js)-9333EA?style=flat-square)](https://www.npmjs.com/package/vacumify-mcp)
[![kuroi17/Vacumify MCP server](https://glama.ai/mcp/servers/kuroi17/Vacumify/badges/score.svg)](https://glama.ai/mcp/servers/kuroi17/Vacumify)
[![Privacy](https://img.shields.io/badge/Privacy-100%25%20Local%20%E2%80%A2%20No%20Telemetry-059669?style=flat-square)](#safety--privacy)

</div>

[![Indexed on TensorBlock MCP Index](https://mcp-index.tensorblock.co/v1/servers/github-kuroi17-vacumify-b90a2be7/badge.svg)](https://www.tensorblock.co/mcp/servers/github-kuroi17-vacumify-b90a2be7)

---

**Vacumify MCP** connects your AI agent (**Claude Code**, **Cursor**, **Claude Desktop**, **Windsurf**, **Google Antigravity**) directly to a pure Node.js, zero-dependency disk auditor over `stdio`. No desktop GUI or `.exe` download required — works natively on **Windows, macOS, and Linux** with OS Recycle Bin / System Trash safety.

## Why Vacumify MCP?

- **Zero Decision Fatigue** — Returns concise executive recommendations separated into **Zero-Risk Wins** vs. **Review Needed** instead of dumping 50-row raw file tables.
- **Local AI / LLM & Modern Dev Bloat Hunter** — Detects abandoned project caches (`node_modules`, `.next`, `.nuxt`, `.turbo`, `.venv`, `target`, `bin`/`obj`), global stores (`npm`, `pnpm`, `Bun`, `Yarn`, `pip`, `uv`, `Gradle`, `NuGet`, `Cargo`, `Go`), local AI model caches (**Ollama**, **Hugging Face**, **LM Studio**, **PyTorch**), and **Docker/WSL2 `.vhdx`** bloat.
- **Lockfile-Aware Rebuild Hints** — Attaches the exact recovery command (`pnpm install`, `bun install`, `uv sync`, `dotnet restore`, `cargo build`) next to every flagged cache.
- **Instant Folder Rollup** — Answer *"Where did my GB go?"* in seconds via `vacumify_disk_usage` before running deep duplicate scans.
- **Cleanup History Journal** — Every recycle and temp cleanup batch is logged locally in `~/.vacumify/history.json` so you can track lifetime reclaimed space and recent batches.

---

## Quick Start

### 1. Add to Your AI Client

#### Claude Code CLI
```bash
claude mcp add vacumify npx -y vacumify-mcp
```

#### Cursor / Claude Desktop / Windsurf / Antigravity (`mcp_config.json`)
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

#### Global Install (Optional)
```bash
npm install -g vacumify-mcp
```

### 2. Install Clean Slash Commands (1-Line Setup)

Install clean `/audit-storage`, `/disk-usage`, `/dev-caches`, `/duplicates`, `/forgotten`, `/large`, and `/clean-junk` slash commands directly into **Antigravity**, **Claude Code**, or **Cursor**:

```bash
npx -y vacumify-mcp install-skills
```

Target a specific IDE or all of them at once:
```bash
npx -y vacumify-mcp install-skills --target all
# Supported targets: auto (default), antigravity, claude, cursor, all
```

---

## Exposed MCP Tools

| Tool | Purpose | Key Options |
| :--- | :--- | :--- |
| `vacumify_disk_usage` | Fast top-level folder breakdown ("Where did my GB go?") + drive capacity | `path`, `limit` (default `15`) |
| `vacumify_scan` | Hybrid SHA-256 duplicate, large file, forgotten file & dev-cache audit | `path`, `forgottenDays` (default `90`), `minLargeFileBytes` (default `100 MB`), `minDuplicateBytes` (default `100 KB`), `includeHidden` |
| `vacumify_get_dev_caches` | Project caches, global package stores, AI/LLM models & Docker/WSL2 VHDX with risk tiers and rebuild commands | `path`, `olderThanDays`, `includeGlobalCaches` (default `true`) |
| `vacumify_get_safe_junk` | Zero-risk sweep candidates: redundant duplicate copies (copy #1 preserved) and obsolete installers/dumps (>30d idle) | `path` |
| `vacumify_clean_temp` | Safely purge or preview stale OS/AppData temp files without touching active/locked files | `olderThanHours` (default `48`), `dryRun` |
| `vacumify_recycle_items` | Move confirmed files or folders to the **OS Recycle Bin / System Trash** (Windows, macOS, Linux) | `paths`, `dryRun` |
| `vacumify_history` | Inspect recent cleanup batches, recycled paths, and lifetime space reclaimed | `limit` (default `10`) |

---

## Slash Commands & Native MCP Prompts

| Command | Action |
| :--- | :--- |
| `/audit-storage` | Executive storage audit with zero-risk wins and drive-root triage |
| `/disk-usage` | Fast top-folder space breakdown with drive free/used summary |
| `/dev-caches` | Risk-tiered dev caches, package stores, AI/LLM models & rebuild commands |
| `/duplicates` | SHA-256 duplicate clusters with explicit `[KEEP]` vs. `[SAFE TO RECYCLE]` |
| `/forgotten` | Untouched files (>90 days) sorted largest first, ignoring OS noise |
| `/large` | Heavy storage hogs (100 MB+) with recency and activity status |
| `/clean-junk` | Preview and recycle confirmed zero-risk junk to Recycle Bin / Trash |
| `/vacumify` | Quick-reference hub for all cleanup commands |

---

## Safety & Privacy

- **100% Local & Offline** — Pure Node.js (`>=18.0.0`), zero third-party npm dependencies, zero telemetry, zero cloud uploads.
- **Recycle Bin / Trash Only** — `vacumify_recycle_items` moves items to the Windows Recycle Bin, macOS Trash, or Linux `gio trash`. Never hard-deletes user files.
- **Risk-Tiered Protection** — Active git projects (<14 days), local AI models (`CAUTION_SLOW_REDOWNLOAD`), and Docker/WSL2 `.vhdx` disks (`CAUTION_VIRTUAL_DISK`) are clearly guarded against accidental wipes.
- **System Directory Guardrails** — OS directories (`C:\Windows`, `Program Files`, `/System`, `/usr`, `/etc`, `.git`) and symlinks/junctions are strictly protected and skipped.

---

<div align="center">
  Also available as a native <strong>Windows 11 Fluent WPF Desktop App</strong> — <a href="https://github.com/kuroi17/Vacumify">View Full Repository on GitHub</a>
</div>
