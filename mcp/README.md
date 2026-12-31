<div align="center">

<img src="https://raw.githubusercontent.com/kuroi17/vacumify/master/LogoModern.png" alt="Vacumify — Local-First Storage Cleaner & MCP Server" width="120" />

# Vacumify MCP (`vacumify-mcp`)

**Fast, local-first storage cleaner, duplicate file finder, AI/ML bloat hunter, and dev-cache auditor for AI agents.**

[Website](https://kuroi17.github.io/vacumify/) &middot; [GitHub](https://github.com/kuroi17/vacumify) &middot; [Windows App Releases](https://github.com/kuroi17/vacumify/releases/latest) &middot; [Glama](https://glama.ai/mcp/servers/kuroi17/Vacumify) &middot; [DevHunt](https://devhunt.org/tool/vacumify)

[![npm version](https://img.shields.io/npm/v/vacumify-mcp?style=flat-square&color=2563EB)](https://www.npmjs.com/package/vacumify-mcp)
[![npm downloads](https://img.shields.io/npm/dw/vacumify-mcp?style=flat-square&color=0EA5E9)](https://www.npmjs.com/package/vacumify-mcp)
[![Platform](https://img.shields.io/badge/Platform-Windows%20%7C%20macOS%20%7C%20Linux-1D4ED8?style=flat-square)](https://github.com/kuroi17/vacumify)
[![Dependencies](https://img.shields.io/badge/Dependencies-Zero%20(Pure%20Node.js)-9333EA?style=flat-square)](https://www.npmjs.com/package/vacumify-mcp)
[![Privacy](https://img.shields.io/badge/Privacy-100%25%20Local%20%E2%80%A2%20No%20Telemetry-059669?style=flat-square)](#safety--privacy)

[![kuroi17/Vacumify MCP server](https://glama.ai/mcp/servers/kuroi17/Vacumify/badges/score.svg)](https://glama.ai/mcp/servers/kuroi17/Vacumify)
[![Indexed on TensorBlock MCP Index](https://mcp-index.tensorblock.co/v1/servers/github-kuroi17-vacumify-b90a2be7/badge.svg)](https://www.tensorblock.co/mcp/servers/github-kuroi17-vacumify-b90a2be7)
[![Listed in Awesome MCP Servers](https://sagargupta.online/awesome-mcp-servers/badge.svg)](https://sagargupta.online/awesome-mcp-servers/?q=Vacumify)

<p>
  <a href="https://www.producthunt.com/products/vacumify?embed=true&amp;utm_source=badge-featured&amp;utm_medium=badge&amp;utm_campaign=badge-vacumify" target="_blank" rel="noopener noreferrer"><img alt="Vacumify - Local-first disk cleaner &amp; MCP server for AI coding agents | Product Hunt" width="250" height="54" src="https://api.producthunt.com/widgets/embed-image/v1/featured.svg?post_id=1387554&amp;theme=light&amp;t=1798534751265"></a>
</p>

<img src="https://raw.githubusercontent.com/kuroi17/vacumify/master/docs/assets/demo.gif" alt="Vacumify MCP v1.4 demo — /dev-caches scan, server-enforced 2-step confirmation, and /undo restore" width="760" />

</div>

---

**Vacumify MCP** connects your AI agent (**Claude Code**, **Cursor**, **Claude Desktop**, **Windsurf**, **Google Antigravity**) directly to a pure Node.js, zero-dependency disk auditor over `stdio`. No desktop GUI or `.exe` download required — works natively on **Windows, macOS, and Linux** with server-enforced 2-step confirmation and OS Recycle Bin / System Trash safety.

## Why Vacumify MCP?

- **Server-Enforced 2-Step Confirmation + Root Allowlist (`v1.4`)** — `vacumify_recycle_items` refuses unconfirmed deletions at the server layer: calling it without a valid single-use `confirmToken` (5-minute TTL, bound to the exact paths) automatically returns a dry-run preview first. Scope the server to approved folders with `--allow-roots` or `VACUMIFY_ALLOW_ROOTS`.
- **1-Command Undo (`vacumify_undo` / `/undo`)** — Every recycle batch is logged with a `batchId` in `~/.vacumify/history.json` and can be restored straight back out of the OS Recycle Bin / System Trash.
- **Local AI / LLM & Modern Dev Bloat Hunter** — Detects abandoned project caches (`node_modules`, `.next`, `.nuxt`, `.turbo`, `.venv`, `target`, `bin`/`obj`), global stores (`npm`, `pnpm`, `Bun`, `Yarn`, `pip`, `uv`, `Gradle`, `NuGet`, `Cargo`, `Go`), local AI model caches (**Ollama**, **Hugging Face**, **LM Studio**, **PyTorch**), and **Docker/WSL2 `.vhdx`** bloat with lockfile-aware rebuild commands.
- **Zero Decision Fatigue** — Returns concise executive recommendations separated into **Zero-Risk Wins** vs. **Review Needed** plus instant top-folder space rollups (`vacumify_disk_usage`).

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

#### Optional: Restrict to Approved Folders (`--allow-roots`)
```json
{
  "mcpServers": {
    "vacumify": {
      "command": "npx",
      "args": ["-y", "vacumify-mcp", "--allow-roots", "C:\\Users\\You\\Projects,C:\\Users\\You\\Downloads"]
    }
  }
}
```

#### Global Install (Optional)
```bash
npm install -g vacumify-mcp
```

### 2. Install Clean Slash Commands (1-Line Setup)

Install clean `/audit-storage`, `/disk-usage`, `/dev-caches`, `/duplicates`, `/forgotten`, `/large`, `/clean-junk`, and `/undo` slash commands directly into **Antigravity**, **Claude Code**, or **Cursor**:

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
| `vacumify_recycle_items` | Move confirmed files or folders to the **OS Recycle Bin / System Trash** with server-enforced 2-step `confirmToken` | `paths`, `dryRun`, `confirmToken` |
| `vacumify_undo` | Restore the latest (or specific `batchId`) recycle batch back out of OS Recycle Bin / System Trash | `batchId`, `dryRun` |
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
| `/undo` | Restore the last cleanup batch straight from OS Recycle Bin / Trash |
| `/vacumify` | Quick-reference hub for all cleanup commands |

---

## Safety & Privacy

- **100% Local & Offline** — Pure Node.js (`>=18.0.0`), zero third-party npm dependencies, zero telemetry, zero cloud uploads.
- **Server-Enforced 2-Step Confirmation** — Unconfirmed recycle calls automatically return a dry-run preview + 5-minute single-use `confirmToken` bound to the exact paths.
- **Optional `--allow-roots` Sandboxing** — Restrict every scan and recycle call to explicitly allowed directories.
- **Recycle Bin / Trash + 1-Command Undo** — Never hard-deletes user files; moves items to Windows Recycle Bin, macOS Trash, or Linux `gio trash`, restorable via `vacumify_undo`.
- **System Directory Guardrails** — OS directories (`C:\Windows`, `Program Files`, `/System`, `/usr`, `/etc`, `.git`) and symlinks/junctions are strictly protected and skipped.

---

<div align="center">
  Website: <a href="https://kuroi17.github.io/vacumify/">kuroi17.github.io/vacumify</a> &middot; Native Windows 11 WPF Desktop App: <a href="https://github.com/kuroi17/vacumify">GitHub Repository</a>
</div>
