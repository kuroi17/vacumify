---
name: dev-caches
description: >-
  Audit developer build caches (node_modules, .next, .nuxt, .turbo, target, bin,
  obj, .venv), global package stores (npm, pnpm, Bun, Yarn, pip, uv, Gradle,
  NuGet, Cargo, Go), local AI/LLM models (Ollama, Hugging Face, LM Studio), and
  Docker/WSL2 virtual disks with Git activity context and rebuild commands.
---

# /dev-caches

Scans for developer caches, package stores, and local AI/ML model bloat, classifying every item by project activity and risk tier so active work and slow-to-redownload models are never wiped by accident.

## Execution Workflow

1. **Target Directory**:
   - Use specified path or current workspace / development directory.

2. **Execute Dev Caches Scan**:
   Call the lazy MCP tool `vacumify_get_dev_caches`:
   - `ServerName`: "vacumify"
   - `ToolName`: "vacumify_get_dev_caches"
   - `Arguments`: `{"path": "<target_path>", "includeGlobalCaches": true}`

3. **Format Output**:
   - **Summary**: Total dev cache space found (and AI model store size if present).
   - **Risk-Tiered Classification**:
     - **SAFE — Abandoned Project Caches (>90 days)**: Highest priority for safe cleanup. Always display each cache's exact `rebuildCommand` (e.g. `pnpm install`, `cargo build`, `dotnet restore`).
     - **SAFE — Global Package Stores**: Regeneratable stores (`npm`, `pnpm`, `Bun`, `pip`, `uv`, `Gradle`, `NuGet`, `Cargo`, `Go`) with their prune command.
     - **CAUTION — Local AI / ML Models**: Ollama, Hugging Face, LM Studio, PyTorch caches. Flag as slow to re-download and never pre-select.
     - **CAUTION — Docker / WSL2 Virtual Disks**: Show compact command (`docker system prune -a && wsl --shutdown`) only; NEVER send `.vhdx` files to Recycle Bin.
     - **KEEP — Active Projects (<14 days)**: Protected ongoing work.
   - **Recommended Action**:
     - Offer to recycle confirmed SAFE/ABANDONED caches via `vacumify_recycle_items`.

## Rules
- Never recommend directly recycling Docker/WSL2 `.vhdx` virtual disks.
- Always show the lockfile-detected `rebuildCommand` for project caches.
- Do NOT use emojis anywhere in the output.
