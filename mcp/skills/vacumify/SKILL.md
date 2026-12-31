---
name: vacumify
description: >-
  Universal storage cleaner and storage audit command center powered by Vacumify.
  Use when the user types /vacumify, "vacumify", or wants an overview of all
  available disk cleaning capabilities and commands.
---

# /vacumify

Central command center for Vacumify storage cleaning and disk auditing tools.

## Available Slash Commands

- `/audit-storage`: Full disk scan with concise executive summary, root drive triage, and zero-risk recommendations.
- `/disk-usage`: Fast top-folder space breakdown ("Where did my GB go?") with drive capacity stats.
- `/forgotten` (or `/forgotten-files`): Scan for files untouched for 90+ days, sorted by largest size first.
- `/large` (or `/large-files`): Identify massive files (100 MB+) eating up storage.
- `/duplicates`: Find identical duplicate files and separate original files from safe-to-delete copies.
- `/dev-caches`: Audit project caches (`node_modules`, `.next`, `.nuxt`, `.turbo`, `target`, `bin`, `obj`, `.venv`), global package stores (`npm`, `pnpm`, `Bun`, `uv`, `Gradle`, `NuGet`, `Cargo`, `Go`), local AI/LLM models (Ollama, Hugging Face, LM Studio), and Docker/WSL2 virtual disks with rebuild hints.
- `/clean-junk`: Safely recycle confirmed zero-risk junk directly to the OS Recycle Bin / System Trash (server-enforced 2-step `confirmToken`).
- `/clean-temp`: Safely purge stale OS and AppData Temp files older than 48 hours.
- `/undo`: Restore the last recycled cleanup batch straight back out of the OS Recycle Bin / System Trash.

You can also call `vacumify_history` to review recent cleanup batches and lifetime space reclaimed.

## How to Run

1. Type any of the commands above directly in the chat prompt.
2. Optionally append a directory path, for example:
   - `/disk-usage C:\Users\Name`
   - `/audit-storage C:\Users\Name\Downloads`
   - `/dev-caches C:\Users\Name\Projects`

## Safety Guarantees
- Zero permanent file destruction: recycled items go to the OS Recycle Bin / System Trash.
- Active project protection: ongoing git projects are protected from automated cleanup.
- Risk-tiered AI model and virtual disk awareness: never auto-deletes Ollama/HuggingFace models or `.vhdx` disks.
- Local cleanup history log recorded in `~/.vacumify/history.json`.
- Do NOT use emojis anywhere in the output.
