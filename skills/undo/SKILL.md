---
name: undo
description: >-
  Restore files or folders from the most recent Vacumify recycle batch back out
  of the OS Recycle Bin / System Trash using ~/.vacumify/history.json. Use when
  the user types /undo, "undo last clean", or asks to restore recycled files.
---

# /undo

Safely restores the most recent (or a specific) Vacumify cleanup batch from the OS Recycle Bin / System Trash back to its original file paths.

## Execution Workflow

1. **Preview Restore First**:
   Call `vacumify_undo`:
   - `ServerName`: "vacumify"
   - `ToolName`: "vacumify_undo"
   - `Arguments`: `{"dryRun": true}` (pass `batchId` if the user specified one)

2. **Confirm & Restore**:
   - Show the batch timestamp, item count, size, and sample paths to be restored.
   - Once the user confirms (or if they explicitly asked to immediately restore their last clean), call `vacumify_undo` with `{"dryRun": false}` (plus `batchId` if specified).

3. **Report Result**:
   - Report restored count, any items that already existed, and any items no longer present in Recycle Bin / Trash.

## Rules
- Never overwrite files that already exist at the destination path.
- Do NOT use emojis anywhere in the output.
