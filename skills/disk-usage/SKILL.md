---
name: disk-usage
description: >-
  Fast top-level folder space breakdown ("Where did my GB go?") with drive
  capacity stats using Vacumify. Use when the user types /disk-usage,
  "where is my space going", or wants to quickly find the heaviest folders.
---

# /disk-usage

Runs a fast top-level directory space rollup so the user immediately sees which folders are consuming the most gigabytes before doing a deep duplicate or forgotten-file scan.

## Execution Workflow

1. **Target Directory**:
   - Use specified path or user home / drive root.

2. **Execute Disk Usage Tool**:
   Call the lazy MCP tool `vacumify_disk_usage`:
   - `ServerName`: "vacumify"
   - `ToolName`: "vacumify_disk_usage"
   - `Arguments`: `{"path": "<target_path>", "limit": 15}`

3. **Format Output**:
   - **Drive Capacity** (if available): Total, Used (%), and Free space.
   - **Heaviest Folders (Top 10)**: Folder name, size, percentage share, and last modified date.
   - **Next Step**: Suggest drilling into the heaviest user folder with `/audit-storage <path>` or `/dev-caches <path>`.

## Rules
- Keep output crisp and scannable.
- Do NOT use emojis anywhere in the output.
