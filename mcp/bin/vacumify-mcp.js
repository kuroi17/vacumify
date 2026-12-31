#!/usr/bin/env node
'use strict';

const fs = require('fs');
const path = require('path');
const os = require('os');
const crypto = require('crypto');
const readline = require('readline');
const scanner = require('../lib/scanner');

const SERVER_NAME = 'vacumify';
const SERVER_VERSION = '1.4.1';
const PROTOCOL_VERSION = '2024-11-05';
const MS_PER_DAY = 24 * 60 * 60 * 1000;
const CONFIRM_TOKEN_TTL_MS = 5 * 60 * 1000; // 5 minutes
const PENDING_CONFIRMATIONS = new Map();

function parseAllowedRoots() {
  const rawList = [];
  for (let i = 0; i < process.argv.length; i++) {
    const arg = process.argv[i];
    if (arg === '--allow-roots' && process.argv[i + 1]) {
      rawList.push(...process.argv[i + 1].split(','));
      i++;
    } else if (arg.startsWith('--allow-roots=')) {
      rawList.push(...arg.slice('--allow-roots='.length).split(','));
    }
  }
  if (process.env.VACUMIFY_ALLOW_ROOTS) {
    rawList.push(...process.env.VACUMIFY_ALLOW_ROOTS.split(','));
  }
  return Array.from(new Set(
    rawList
      .map((s) => s.trim())
      .filter(Boolean)
      .map((p) => {
        const resolved = path.resolve(p);
        try { return fs.realpathSync(resolved); } catch { return resolved; }
      })
  ));
}

const ALLOWED_ROOTS = parseAllowedRoots();

function assertPathAllowed(targetPath) {
  if (ALLOWED_ROOTS.length === 0) return;
  let canonical = path.resolve(targetPath);
  try { canonical = fs.realpathSync(canonical); } catch {}
  const lowerTarget = canonical.toLowerCase();
  const ok = ALLOWED_ROOTS.some((root) => {
    const lowerRoot = root.toLowerCase();
    return lowerTarget === lowerRoot || lowerTarget.startsWith(lowerRoot + path.sep);
  });
  if (!ok) {
    throw new Error(`Path "${targetPath}" is outside configured --allow-roots (${ALLOWED_ROOTS.join(', ')}).`);
  }
}

function makePathsKey(paths) {
  return paths
    .map((p) => path.resolve(String(p)).toLowerCase())
    .sort()
    .join('\n');
}

function issueConfirmToken(paths) {
  const now = Date.now();
  for (const [k, v] of PENDING_CONFIRMATIONS.entries()) {
    if (v.expiresAt <= now) PENDING_CONFIRMATIONS.delete(k);
  }
  const token = crypto.randomBytes(6).toString('hex');
  PENDING_CONFIRMATIONS.set(token, {
    pathsKey: makePathsKey(paths),
    expiresAt: now + CONFIRM_TOKEN_TTL_MS
  });
  return token;
}

function consumeConfirmToken(token, paths) {
  if (!token || typeof token !== 'string') return { valid: false, reason: 'Missing confirmToken. Run a dry-run preview first and pass the returned confirmToken to confirm recycling.' };
  const rec = PENDING_CONFIRMATIONS.get(token.trim());
  if (!rec) return { valid: false, reason: 'Invalid or already used confirmToken. Review the fresh preview below and confirm with the new confirmToken.' };
  if (rec.expiresAt <= Date.now()) {
    PENDING_CONFIRMATIONS.delete(token.trim());
    return { valid: false, reason: 'confirmToken expired (>5 min). Review the fresh preview below and confirm with the new confirmToken.' };
  }
  if (rec.pathsKey !== makePathsKey(paths)) {
    return { valid: false, reason: 'confirmToken does not match the requested paths. Review the fresh preview below and confirm with the new confirmToken.' };
  }
  PENDING_CONFIRMATIONS.delete(token.trim());
  return { valid: true };
}

if (process.argv.includes('install-skills') || process.argv.includes('--install-skills')) {
  try {
    const skillsSource = path.resolve(__dirname, '..', 'skills');
    if (!fs.existsSync(skillsSource)) {
      console.error(`Skills directory not found at ${skillsSource}`);
      process.exit(1);
    }

    const home = os.homedir();
    const targetFlagIdx = process.argv.findIndex((a) => a === '--target' || a.startsWith('--target='));
    let requestedTarget = 'auto';
    if (targetFlagIdx !== -1) {
      const arg = process.argv[targetFlagIdx];
      requestedTarget = arg.includes('=')
        ? arg.split('=')[1].trim().toLowerCase()
        : (process.argv[targetFlagIdx + 1] || 'auto').trim().toLowerCase();
    }

    const targets = [];
    const antigravityBase = path.join(home, '.gemini', 'config', 'skills');
    const claudeBase = path.join(home, '.claude', 'commands');
    const cursorBase = path.join(home, '.cursor', 'commands');

    if (requestedTarget === 'all') {
      targets.push({ name: 'Antigravity', mode: 'skill-dir', dir: antigravityBase });
      targets.push({ name: 'Claude Code', mode: 'command-md', dir: claudeBase });
      targets.push({ name: 'Cursor', mode: 'command-md', dir: cursorBase });
    } else if (requestedTarget === 'antigravity') {
      targets.push({ name: 'Antigravity', mode: 'skill-dir', dir: antigravityBase });
    } else if (requestedTarget === 'claude') {
      targets.push({ name: 'Claude Code', mode: 'command-md', dir: claudeBase });
    } else if (requestedTarget === 'cursor') {
      targets.push({ name: 'Cursor', mode: 'command-md', dir: cursorBase });
    } else {
      // Auto-detect installed agent environments
      if (fs.existsSync(path.join(home, '.gemini'))) {
        targets.push({ name: 'Antigravity', mode: 'skill-dir', dir: antigravityBase });
      }
      if (fs.existsSync(path.join(home, '.claude'))) {
        targets.push({ name: 'Claude Code', mode: 'command-md', dir: claudeBase });
      }
      if (fs.existsSync(path.join(home, '.cursor'))) {
        targets.push({ name: 'Cursor', mode: 'command-md', dir: cursorBase });
      }
      if (targets.length === 0) {
        targets.push({ name: 'Antigravity', mode: 'skill-dir', dir: antigravityBase });
      }
    }

    const skillFolders = fs.readdirSync(skillsSource, { withFileTypes: true })
      .filter((d) => d.isDirectory())
      .map((d) => d.name);

    const stripFrontmatter = (md) => md.replace(/^---[\s\S]*?---\r?\n+/, '').trimStart();

    for (const t of targets) {
      fs.mkdirSync(t.dir, { recursive: true });
      for (const folder of skillFolders) {
        const srcSkillMd = path.join(skillsSource, folder, 'SKILL.md');
        if (!fs.existsSync(srcSkillMd)) continue;
        if (t.mode === 'skill-dir') {
          const destFolder = path.join(t.dir, folder);
          fs.mkdirSync(destFolder, { recursive: true });
          fs.copyFileSync(srcSkillMd, path.join(destFolder, 'SKILL.md'));
        } else {
          const raw = fs.readFileSync(srcSkillMd, 'utf8');
          fs.writeFileSync(path.join(t.dir, `${folder}.md`), stripFrontmatter(raw), 'utf8');
        }
      }
      console.log(`Installed Vacumify slash commands for ${t.name} -> ${t.dir}`);
    }

    console.log('\nAvailable slash commands:');
    console.log('  /audit-storage   - Comprehensive disk audit and zero-risk wins');
    console.log('  /disk-usage      - Instant top-folder space breakdown ("Where did my GB go?")');
    console.log('  /forgotten       - Scan for dormant files untouched >90 days');
    console.log('  /large           - Scan for massive files >100 MB');
    console.log('  /duplicates      - Group identical files with keep/safe markers');
    console.log('  /dev-caches      - Inspect build caches, AI models & package stores with rebuild hints');
    console.log('  /clean-junk      - Safe sweep of verified junk to Recycle Bin');
    console.log('  /undo            - Restore the last recycled cleanup batch from Recycle Bin / Trash');
    console.log('  /vacumify        - Overview hub and command reference');
    console.log('\nTip: Use --target antigravity|claude|cursor|all to specify target IDEs.');
    process.exit(0);
  } catch (err) {
    console.error('Failed to install skills:', err.message);
    process.exit(1);
  }
}

const TOOLS = [
  {
    name: 'vacumify_scan',
    description:
      'Scan a local folder to identify large files, duplicate file groups, forgotten files, and developer caches with Active/Dormant/Abandoned project context. Read-only operation.',
    inputSchema: {
      type: 'object',
      properties: {
        path: {
          type: 'string',
          description: 'Directory path to scan (e.g. C:\\Users\\Name\\Downloads or /home/user/Projects).'
        },
        includeHidden: {
          type: 'boolean',
          description: 'Include hidden files and folders (default: false).'
        },
        minDuplicateBytes: {
          type: 'integer',
          description: 'Minimum file size in bytes for duplicate detection (default: 102400 = 100 KB).'
        },
        minLargeFileBytes: {
          type: 'integer',
          description: 'Minimum file size in bytes to flag as a large file (default: 104857600 = 100 MB).'
        },
        forgottenDays: {
          type: 'integer',
          description: 'Days since last access/modification to flag a file as forgotten (default: 90).'
        }
      },
      required: ['path']
    }
  },
  {
    name: 'vacumify_get_dev_caches',
    description:
      'Scan a workspace or Projects directory for reclaimable developer caches (node_modules, .next, .nuxt, .turbo, .NET bin/obj, Python venv/.venv/__pycache__, Rust/Maven target, .gradle), global package stores (npm, pnpm, Bun, Yarn, pip, uv, Gradle, NuGet, Cargo, Go), local AI/LLM model bloat (Ollama, Hugging Face, LM Studio, PyTorch), and Docker/WSL2 VHDX disks — with git activity status, risk tiers, and exact rebuild commands.',
    inputSchema: {
      type: 'object',
      properties: {
        path: {
          type: 'string',
          description: 'Root workspace or Projects directory path to scan.'
        },
        olderThanDays: {
          type: 'integer',
          description: 'Optional filter: only return caches in projects untouched for at least N days.'
        },
        includeGlobalCaches: {
          type: 'boolean',
          description: 'Include machine-wide package caches, local AI/LLM model stores (Ollama, Hugging Face, LM Studio), and Docker/WSL2 virtual disks (default: true).'
        }
      },
      required: ['path']
    }
  },
  {
    name: 'vacumify_disk_usage',
    description:
      'Fast top-level folder space breakdown ("Where did my GB go?") with drive capacity stats. Much faster than a full duplicate scan for pinpointing heavy folders on a drive or home directory.',
    inputSchema: {
      type: 'object',
      properties: {
        path: {
          type: 'string',
          description: 'Directory or drive root path to analyze (e.g. C:\\Users\\Name or /Users/Name).'
        },
        limit: {
          type: 'integer',
          description: 'Maximum number of heaviest folders to return (default: 15, max: 50).'
        }
      },
      required: ['path']
    }
  },
  {
    name: 'vacumify_history',
    description:
      'Inspect recent Vacumify cleanup batches, recycled item paths, and lifetime storage reclaimed from the local recovery journal (~/.vacumify/history.json).',
    inputSchema: {
      type: 'object',
      properties: {
        limit: {
          type: 'integer',
          description: 'Maximum number of recent cleanup batches to return (default: 10, max: 50).'
        }
      }
    }
  },
  {
    name: 'vacumify_clean_temp',
    description:
      'Safely purge or preview stale temporary files older than a specified age (default: 48 hours) from OS and AppData Temp directories without touching active/locked files or recent session scratchpads.',
    inputSchema: {
      type: 'object',
      properties: {
        olderThanHours: {
          type: 'integer',
          description: 'Minimum age in hours for temporary files to be purged (default: 48).'
        },
        dryRun: {
          type: 'boolean',
          description: 'If true, preview reclaimable space without deleting files (default: false).'
        }
      }
    }
  },
  {
    name: 'vacumify_get_safe_junk',
    description:
      'Identify safe-to-delete junk candidates in a folder: redundant duplicate copies (preserving original) and obsolete installers (.msi/.exe/.dmp/old .log untouched >30 days).',
    inputSchema: {
      type: 'object',
      properties: {
        path: {
          type: 'string',
          description: 'Directory path to analyze.'
        }
      },
      required: ['path']
    }
  },
  {
    name: 'vacumify_recycle_items',
    description:
      'Safely move specified files or folders into the OS Recycle Bin / System Trash with server-enforced 2-step confirmation (NEVER permanently deletes, blocks critical OS paths, and enforces --allow-roots when set). First call returns a dry-run preview and a short-lived confirmToken; pass that confirmToken with dryRun: false to execute.',
    inputSchema: {
      type: 'object',
      properties: {
        paths: {
          type: 'array',
          items: { type: 'string' },
          description: 'List of absolute file or directory paths to move to Recycle Bin / Trash.'
        },
        dryRun: {
          type: 'boolean',
          description: 'If true, preview what would be recycled and issue a 5-minute confirmToken without moving any files (default: false; note: calling without a valid confirmToken automatically falls back to a dry-run preview).'
        },
        confirmToken: {
          type: 'string',
          description: 'Single-use confirmation token returned by a dry-run preview for the exact same paths. Required on the server side to execute recycling.'
        }
      },
      required: ['paths']
    }
  },
  {
    name: 'vacumify_undo',
    description:
      'Restore files or folders from the most recent (or specified) Vacumify recycle batch back out of the OS Recycle Bin / System Trash to their original paths using ~/.vacumify/history.json.',
    inputSchema: {
      type: 'object',
      properties: {
        batchId: {
          type: 'string',
          description: 'Optional batchId from vacumify_recycle_items or vacumify_history (defaults to the most recent un-restored recycle batch).'
        },
        dryRun: {
          type: 'boolean',
          description: 'If true, preview which items would be restored without moving anything (default: false).'
        }
      }
    }
  }
];

const PROMPTS = [
  {
    name: 'audit-storage',
    description: 'Comprehensive storage audit covering dev caches, duplicates, forgotten files, and large files.',
    arguments: [
      {
        name: 'path',
        description: 'Directory path to audit (optional; defaults to asking or current workspace).',
        required: false
      }
    ]
  },
  {
    name: 'duplicates',
    description: 'Find duplicate file groups and safely recycle redundant copies.',
    arguments: [
      {
        name: 'path',
        description: 'Directory path to scan for duplicates (optional).',
        required: false
      }
    ]
  },
  {
    name: 'forgotten-files',
    description: 'Find untouched/forgotten files older than a configurable day threshold (default 90 days).',
    arguments: [
      {
        name: 'path',
        description: 'Directory path to inspect (optional).',
        required: false
      },
      {
        name: 'days',
        description: 'Inactivity threshold in days (default: 90).',
        required: false
      }
    ]
  },
  {
    name: 'large-files',
    description: 'Find oversized files exceeding a size threshold (default 100 MB).',
    arguments: [
      {
        name: 'path',
        description: 'Directory path to inspect (optional).',
        required: false
      },
      {
        name: 'minSizeMb',
        description: 'Minimum file size in MB (default: 100).',
        required: false
      }
    ]
  },
  {
    name: 'dev-caches',
    description: 'Scan workspace for bloated developer caches, AI/LLM models, and package stores scored by activity and risk tier.',
    arguments: [
      {
        name: 'path',
        description: 'Workspace or Projects directory path (optional).',
        required: false
      },
      {
        name: 'olderThanDays',
        description: 'Optional minimum days untouched filter.',
        required: false
      }
    ]
  },
  {
    name: 'disk-usage',
    description: 'Fast top-folder space breakdown to see immediately where gigabytes are going.',
    arguments: [
      {
        name: 'path',
        description: 'Directory or drive root path (optional).',
        required: false
      }
    ]
  },
  {
    name: 'undo',
    description: 'Restore the last Vacumify cleanup batch from the OS Recycle Bin / System Trash.',
    arguments: [
      {
        name: 'batchId',
        description: 'Optional cleanup batchId (defaults to most recent batch).',
        required: false
      }
    ]
  }
];

function sendMessage(msg) {
  process.stdout.write(JSON.stringify(msg) + '\n');
}

function sendResult(id, result) {
  sendMessage({ jsonrpc: '2.0', id, result });
}

function sendError(id, code, message, data) {
  const err = { code, message };
  if (data !== undefined) err.data = data;
  sendMessage({ jsonrpc: '2.0', id, error: err });
}

function toolTextResult(payload, isError = false) {
  return {
    content: [
      {
        type: 'text',
        text: typeof payload === 'string' ? payload : JSON.stringify(payload, null, 2)
      }
    ],
    ...(isError ? { isError: true } : {})
  };
}

function resolveValidDir(inputPath) {
  if (!inputPath || typeof inputPath !== 'string' || !inputPath.trim()) {
    throw new Error('Missing required "path" argument.');
  }
  const resolved = path.resolve(inputPath.trim());
  assertPathAllowed(resolved);
  if (!fs.existsSync(resolved)) {
    throw new Error(`Directory not found: ${resolved}`);
  }
  const stat = fs.statSync(resolved);
  if (!stat.isDirectory()) {
    throw new Error(`Path is not a directory: ${resolved}`);
  }
  return resolved;
}

function enrichActivity(targetPath, fallbackMs) {
  const act = scanner.getProjectActivity(targetPath, fallbackMs);
  return {
    activityStatus: act.status,
    daysUntouched: act.daysUntouched
  };
}

async function handleVacumifyScan(args) {
  const targetPath = resolveValidDir(args.path);
  const includeHidden = Boolean(args.includeHidden);
  const minDuplicateBytes = Number.isFinite(args.minDuplicateBytes)
    ? Math.max(1, Number(args.minDuplicateBytes))
    : 100 * 1024;
  const minLargeFileBytes = Number.isFinite(args.minLargeFileBytes)
    ? Math.max(1, Number(args.minLargeFileBytes))
    : 100 * 1024 * 1024;
  const forgottenDays = Number.isFinite(args.forgottenDays)
    ? Math.max(1, Number(args.forgottenDays))
    : 90;

  const result = await scanner.scanDirectory(targetPath, {
    includeHidden,
    minDuplicateBytes,
    fastLargeSampling: true
  });

  const nowMs = Date.now();
  const forgottenCutoffMs = nowMs - forgottenDays * MS_PER_DAY;

  const topLargeFiles = result.files
    .filter((f) => f.size >= minLargeFileBytes)
    .sort((a, b) => b.size - a.size)
    .slice(0, 25)
    .map((f) => ({
      path: f.path,
      name: f.name,
      size: f.size,
      sizeFormatted: scanner.formatBytes(f.size),
      lastWrite: scanner.formatDate(f.lastWriteMs),
      lastAccess: scanner.formatDate(f.lastAccessMs),
      ...enrichActivity(f.path, f.lastWriteMs)
    }));

  const forgottenAll = result.files.filter(
    (f) => f.size > 0 && Math.max(f.lastAccessMs || 0, f.lastWriteMs || 0) < forgottenCutoffMs
  );
  const topForgottenFiles = forgottenAll
    .sort((a, b) => b.size - a.size)
    .slice(0, 25)
    .map((f) => {
      const lastTouchMs = Math.max(f.lastAccessMs || 0, f.lastWriteMs || 0);
      const daysIdle = Math.max(0, Math.floor((nowMs - lastTouchMs) / MS_PER_DAY));
      return {
        path: f.path,
        name: f.name,
        size: f.size,
        sizeFormatted: scanner.formatBytes(f.size),
        daysIdle,
        lastAccess: scanner.formatDate(f.lastAccessMs),
        lastWrite: scanner.formatDate(f.lastWriteMs),
        ...enrichActivity(f.path, f.lastWriteMs)
      };
    });

  const groupsMap = new Map();
  for (const f of result.files) {
    if (!f.duplicateGroupId) continue;
    let list = groupsMap.get(f.duplicateGroupId);
    if (!list) {
      list = [];
      groupsMap.set(f.duplicateGroupId, list);
    }
    list.push(f);
  }

  const topDuplicateGroups = Array.from(groupsMap.entries())
    .map(([groupId, items]) => {
      const sorted = items.slice().sort((a, b) => (a.lastWriteMs || 0) - (b.lastWriteMs || 0));
      const unitSize = sorted[0]?.size || 0;
      const reclaimableBytes = unitSize * Math.max(0, sorted.length - 1);
      const anchor = sorted[0];
      return {
        groupId,
        fileCount: sorted.length,
        unitSize,
        reclaimableBytes,
        reclaimableFormatted: scanner.formatBytes(reclaimableBytes),
        ...enrichActivity(anchor.path, anchor.lastWriteMs),
        paths: sorted.map((x) => x.path)
      };
    })
    .sort((a, b) => b.reclaimableBytes - a.reclaimableBytes)
    .slice(0, 20);

  const devCaches = result.devCaches
    .slice()
    .sort((a, b) => b.size - a.size)
    .slice(0, 30)
    .map((c) => ({
      path: c.path,
      projectName: c.projectName,
      cacheType: c.cacheType,
      size: c.size,
      sizeFormatted: scanner.formatBytes(c.size),
      lastModified: scanner.formatDate(c.lastModifiedMs),
      ...enrichActivity(c.path, c.lastModifiedMs)
    }));

  const safeJunkCandidates = scanner.identifySafeJunk(result.files);
  const abandonedCaches = devCaches.filter((c) => c.activityStatus === 'ABANDONED');

  const zeroRiskItems = [
    ...safeJunkCandidates.map((f) => ({
      path: f.path,
      name: f.name,
      size: f.size,
      sizeFormatted: scanner.formatBytes(f.size),
      reason: f.duplicateGroupId
        ? 'Redundant duplicate copy (original preserved)'
        : 'Obsolete installer / crash dump (>30d idle)',
      category: f.duplicateGroupId ? 'duplicate' : 'obsolete_installer'
    })),
    ...abandonedCaches.map((c) => ({
      path: c.path,
      name: `${c.projectName} (${c.cacheType})`,
      size: c.size,
      sizeFormatted: c.sizeFormatted,
      reason: `Dead dev cache in abandoned project (${c.daysUntouched}d idle)`,
      category: 'abandoned_cache'
    }))
  ].sort((a, b) => b.size - a.size);

  const zeroRiskBytes = zeroRiskItems.reduce((acc, item) => acc + item.size, 0);

  const zeroRiskSummary = {
    totalItems: zeroRiskItems.length,
    reclaimableBytes: zeroRiskBytes,
    reclaimableFormatted: scanner.formatBytes(zeroRiskBytes),
    topRecommendations: zeroRiskItems.slice(0, 5)
  };

  const reviewNeededSummary = {
    largeFilesCount: topLargeFiles.length,
    forgottenFilesCount: forgottenAll.length,
    activeOrDormantCachesCount: devCaches.filter((c) => c.activityStatus !== 'ABANDONED').length,
    topLargeCandidates: topLargeFiles.slice(0, 3),
    topForgottenCandidates: topForgottenFiles.slice(0, 3)
  };

  return {
    scannedPath: targetPath,
    totalFiles: result.files.length,
    totalBytes: result.bytesScanned,
    totalFormatted: scanner.formatBytes(result.bytesScanned),
    conditions: {
      forgottenDays,
      minLargeFileBytes,
      minDuplicateBytes,
      includeHidden
    },
    zeroRiskSummary,
    reviewNeededSummary,
    reclaimableDuplicateBytes: result.reclaimableDuplicateBytes,
    reclaimableDuplicateFormatted: scanner.formatBytes(result.reclaimableDuplicateBytes),
    duplicateGroupCount: groupsMap.size,
    forgottenFilesCount: forgottenAll.length,
    devCacheCount: result.devCaches.length,
    devCacheTotalBytes: result.devCaches.reduce((acc, c) => acc + c.size, 0),
    devCacheTotalFormatted: scanner.formatBytes(result.devCaches.reduce((acc, c) => acc + c.size, 0)),
    zeroRiskItems: zeroRiskItems.slice(0, 50),
    topLargeFiles,
    topForgottenFiles,
    topDuplicateGroups,
    devCaches,
    errorsCount: result.errors.length
  };
}

async function handleGetDevCaches(args) {
  const targetPath = resolveValidDir(args.path);
  const olderThanDays =
    args.olderThanDays !== undefined && args.olderThanDays !== null
      ? Math.max(0, Number(args.olderThanDays))
      : null;

  const result = await scanner.scanDirectory(targetPath, {
    includeHidden: false,
    minDuplicateBytes: 100 * 1024,
    fastLargeSampling: true
  });

  let caches = result.devCaches.map((c) => {
    const activity = scanner.getProjectActivity(c.path, c.lastModifiedMs);
    return {
      path: c.path,
      projectName: c.projectName,
      cacheType: c.cacheType,
      category: 'project_cache',
      riskTier: 'SAFE_REGENERATABLE',
      rebuildCommand: scanner.getRebuildCommand(c.path, c.cacheType),
      size: c.size,
      sizeFormatted: scanner.formatBytes(c.size),
      lastModified: scanner.formatDate(c.lastModifiedMs),
      activityStatus: activity.status,
      daysUntouched: activity.daysUntouched,
      projectRoot: activity.projectRoot
    };
  });

  if (olderThanDays !== null && Number.isFinite(olderThanDays)) {
    caches = caches.filter((c) => c.daysUntouched >= olderThanDays);
  }

  if (args.includeGlobalCaches !== false) {
    const globalCaches = await scanner.getGlobalDevCaches();
    caches.push(...globalCaches);
  }

  caches.sort((a, b) => b.size - a.size);
  const totalBytes = caches.reduce((acc, c) => acc + c.size, 0);
  const aiCaches = caches.filter((c) => c.category === 'ai_ml_models');
  const vmCaches = caches.filter((c) => c.category === 'container_vm');

  return {
    scannedPath: targetPath,
    olderThanDays,
    cacheCount: caches.length,
    totalBytes,
    totalFormatted: scanner.formatBytes(totalBytes),
    aiModelCachesCount: aiCaches.length,
    aiModelCachesFormatted: scanner.formatBytes(aiCaches.reduce((acc, c) => acc + c.size, 0)),
    virtualDisksCount: vmCaches.length,
    caches
  };
}

async function handleDiskUsage(args) {
  const targetPath = resolveValidDir(args.path);
  const limit = Number.isFinite(args.limit) ? Number(args.limit) : 15;
  return await scanner.getDiskUsage(targetPath, { limit });
}

async function handleHistory(args) {
  const limit = Number.isFinite(args.limit) ? Number(args.limit) : 10;
  return scanner.getCleanupHistory(limit);
}

async function handleGetSafeJunk(args) {
  const targetPath = resolveValidDir(args.path);
  const result = await scanner.scanDirectory(targetPath, {
    includeHidden: false,
    minDuplicateBytes: 100 * 1024,
    fastLargeSampling: true
  });

  const junk = scanner.identifySafeJunk(result.files);
  const totalBytes = junk.reduce((acc, f) => acc + f.size, 0);

  return {
    scannedPath: targetPath,
    candidateCount: junk.length,
    totalBytes,
    totalFormatted: scanner.formatBytes(totalBytes),
    candidates: junk
      .slice()
      .sort((a, b) => b.size - a.size)
      .slice(0, 100)
      .map((f) => ({
        path: f.path,
        name: f.name,
        size: f.size,
        sizeFormatted: scanner.formatBytes(f.size),
        reason: f.duplicateGroupId ? 'redundant_duplicate' : 'obsolete_installer_or_dump',
        lastWrite: scanner.formatDate(f.lastWriteMs)
      }))
  };
}

async function handleRecycleItems(args) {
  if (!Array.isArray(args.paths) || args.paths.length === 0) {
    throw new Error('Argument "paths" must be a non-empty array of absolute file/folder paths.');
  }
  for (const p of args.paths) {
    if (typeof p === 'string' && p.trim()) assertPathAllowed(p.trim());
  }

  const dryRun = Boolean(args.dryRun);
  if (dryRun) {
    const preview = await scanner.recycleItems(args.paths, true);
    const confirmToken = issueConfirmToken(args.paths);
    return {
      ...preview,
      requiresConfirmation: true,
      confirmToken,
      expiresInSeconds: Math.floor(CONFIRM_TOKEN_TTL_MS / 1000),
      nextStep: 'Present this preview to the user. After approval, re-call vacumify_recycle_items with the same paths, dryRun: false, and this confirmToken.'
    };
  }

  const check = consumeConfirmToken(args.confirmToken, args.paths);
  if (!check.valid) {
    const preview = await scanner.recycleItems(args.paths, true);
    const confirmToken = issueConfirmToken(args.paths);
    return {
      ...preview,
      requiresConfirmation: true,
      enforcedDryRun: true,
      reason: check.reason,
      confirmToken,
      expiresInSeconds: Math.floor(CONFIRM_TOKEN_TTL_MS / 1000),
      nextStep: 'Server-side safety guard prevented unconfirmed deletion. Show this preview to the user and re-call with confirmToken once approved.'
    };
  }

  const res = await scanner.recycleItems(args.paths, false);
  return {
    ...res,
    confirmedWithToken: true,
    undoHint: res.batchId
      ? `Items are in your OS Recycle Bin / Trash. Call vacumify_undo({ batchId: "${res.batchId}" }) to restore them.`
      : undefined
  };
}

async function handleUndo(args) {
  const batchId = typeof args.batchId === 'string' && args.batchId.trim() ? args.batchId.trim() : null;
  const dryRun = Boolean(args.dryRun);
  return await scanner.undoLastCleanup({ batchId, dryRun });
}

async function handleCleanTemp(args) {
  const olderThanHours =
    args.olderThanHours !== undefined && args.olderThanHours !== null
      ? Math.max(1, Number(args.olderThanHours))
      : 48;
  const dryRun = Boolean(args.dryRun);
  return await scanner.cleanTempFiles({ olderThanHours, dryRun });
}

function getPromptResponse(name, args = {}) {
  const target = args.path ? `"${args.path}"` : 'the target folder (ask the user if not specified)';
  switch (name) {
    case 'audit-storage':
      return {
        description: 'Executive storage audit with zero-risk recommendations and minimal noise.',
        messages: [
          {
            role: 'user',
            content: {
              type: 'text',
              text:
                `Run an executive storage audit on ${target} using \`vacumify_scan\`.\n\n` +
                'OUTPUT GUIDELINES (DO NOT OUTPUT MASSIVE 50+ ROW TABLES):\n' +
                '1. Topline Impact (1-2 sentences): State total files scanned, total directory size, and immediate zero-risk reclaimable space (from `zeroRiskSummary`).\n' +
                '2. Zero-Risk Safe Sweep (Top 3-5 items): Highlight the highest-impact zero-risk items (redundant duplicate copies with original preserved, obsolete installers/dumps >30d, and abandoned project caches) with size and why they are 100% safe to recycle.\n' +
                '3. Items Needing Review: Briefly mention the top 2-3 large files or forgotten files that the user might want to consider.\n' +
                '4. Actionable Next Step: Offer to recycle the Zero-Risk items directly to Recycle Bin/Trash using `vacumify_recycle_items`, and mention that the user can ask for full lists ("show all duplicates", "show forgotten") if desired.\n' +
                '5. Strict Safety: NEVER permanently delete. Always use `vacumify_recycle_items` after user confirms.'
            }
          }
        ]
      };
    case 'duplicates':
      return {
        description: 'Find duplicate file groups and safely recycle redundant copies.',
        messages: [
          {
            role: 'user',
            content: {
              type: 'text',
              text:
                `Scan ${target} for duplicate files using \`vacumify_scan\` (respecting \`minDuplicateBytes\`, default 100 KB).\n\n` +
                'OUTPUT GUIDELINES:\n' +
                '1. State total duplicate groups found and total reclaimable space.\n' +
                '2. Show only the top 3-5 duplicate groups by size. For each group, clearly indicate the original file to KEEP and the redundant copies safe to RECYCLE.\n' +
                '3. Do not list dozens of rows. Offer to move the redundant copies to Recycle Bin via `vacumify_recycle_items`, or let the user ask to see more groups.'
            }
          }
        ]
      };
    case 'forgotten-files': {
      const days = args.days || '90';
      return {
        description: 'Find untouched files exceeding a day threshold.',
        messages: [
          {
            role: 'user',
            content: {
              type: 'text',
              text:
                `Scan ${target} using \`vacumify_scan\` with \`forgottenDays: ${days}\`.\n\n` +
                'OUTPUT GUIDELINES:\n' +
                `1. State total files untouched for ${days}+ days and their total size.\n` +
                '2. Highlight only the top 3-5 largest forgotten files with their idle days and project activity status (ACTIVE / DORMANT / ABANDONED).\n' +
                '3. Ask the user if they want to recycle any of these via `vacumify_recycle_items` or inspect more.'
            }
          }
        ]
      };
    }
    case 'large-files': {
      const minMb = args.minSizeMb || '100';
      const minBytes = Math.max(1, Number(minMb) || 100) * 1024 * 1024;
      return {
        description: 'Find oversized files above a configurable MB threshold.',
        messages: [
          {
            role: 'user',
            content: {
              type: 'text',
              text:
                `Scan ${target} using \`vacumify_scan\` with \`minLargeFileBytes: ${minBytes}\` (${minMb} MB).\n\n` +
                'OUTPUT GUIDELINES:\n' +
                `1. State total large files >= ${minMb} MB and aggregate size.\n` +
                '2. Rank only the top 3-5 largest space hogs with file type, size, and last modified date.\n' +
                '3. Ask the user for confirmation before recycling any files via `vacumify_recycle_items`.'
            }
          }
        ]
      };
    }
    case 'dev-caches': {
      const olderClause = args.olderThanDays
        ? ` with \`olderThanDays: ${args.olderThanDays}\``
        : '';
      return {
        description: 'Find bloated developer caches, AI/LLM model stores, and package caches with rebuild hints.',
        messages: [
          {
            role: 'user',
            content: {
              type: 'text',
              text:
                `Scan ${target} using \`vacumify_get_dev_caches\`${olderClause}.\n\n` +
                'OUTPUT GUIDELINES:\n' +
                '1. Summarize total dev cache & AI model cache size found.\n' +
                '2. Group by risk tier: ABANDONED project caches (safe to sweep + show rebuildCommand), GLOBAL package stores (regeneratable), AI/ML models like Ollama/HuggingFace (CAUTION - slow to re-download, never auto-select), Docker/WSL2 VHDX (inspect/compact command only, NEVER recycle), and ACTIVE projects (keep intact).\n' +
                '3. Recommend recycling only SAFE/ABANDONED caches first and ask for user confirmation before calling `vacumify_recycle_items`.'
            }
          }
        ]
      };
    }
    case 'disk-usage': {
      return {
        description: 'Fast top-folder space breakdown.',
        messages: [
          {
            role: 'user',
            content: {
              type: 'text',
              text:
                `Run \`vacumify_disk_usage\` on ${target} to show where disk space is going.\n\n` +
                'OUTPUT GUIDELINES:\n' +
                '1. Show drive capacity (used/free) if available.\n' +
                '2. List the top heaviest folders with size and percentage share.\n' +
                '3. Suggest drilling into the heaviest user folder with `/audit-storage` or `/dev-caches`.'
            }
          }
        ]
      };
    }
    case 'undo': {
      const batchClause = args.batchId ? ` with \`batchId: "${args.batchId}"\`` : '';
      return {
        description: 'Restore the last Vacumify recycle batch from OS Recycle Bin / Trash.',
        messages: [
          {
            role: 'user',
            content: {
              type: 'text',
              text:
                `Preview restoring the last cleanup batch using \`vacumify_undo\` (${batchClause ? batchClause.trim() + ', ' : ''}\`dryRun: true\`). ` +
                'Show the user which paths will be restored, and once confirmed, call `vacumify_undo` with `dryRun: false`.'
            }
          }
        ]
      };
    }
    default:
      return null;
  }
}

async function handleRequest(msg) {
  const { id, method, params } = msg;
  const isNotification = id === undefined || id === null;

  try {
    switch (method) {
      case 'initialize': {
        sendResult(id, {
          protocolVersion: PROTOCOL_VERSION,
          capabilities: {
            tools: {},
            prompts: {}
          },
          serverInfo: {
            name: SERVER_NAME,
            version: SERVER_VERSION
          }
        });
        return;
      }
      case 'notifications/initialized':
      case 'initialized':
        return;
      case 'ping': {
        if (!isNotification) sendResult(id, {});
        return;
      }
      case 'tools/list': {
        sendResult(id, { tools: TOOLS });
        return;
      }
      case 'tools/call': {
        const toolName = params?.name;
        const args = params?.arguments || {};
        try {
          let data;
          if (toolName === 'vacumify_scan') {
            data = await handleVacumifyScan(args);
          } else if (toolName === 'vacumify_get_dev_caches') {
            data = await handleGetDevCaches(args);
          } else if (toolName === 'vacumify_disk_usage') {
            data = await handleDiskUsage(args);
          } else if (toolName === 'vacumify_history') {
            data = await handleHistory(args);
          } else if (toolName === 'vacumify_get_safe_junk') {
            data = await handleGetSafeJunk(args);
          } else if (toolName === 'vacumify_recycle_items') {
            data = await handleRecycleItems(args);
          } else if (toolName === 'vacumify_undo') {
            data = await handleUndo(args);
          } else if (toolName === 'vacumify_clean_temp') {
            data = await handleCleanTemp(args);
          } else {
            sendError(id, -32601, `Unknown tool: ${toolName}`);
            return;
          }
          sendResult(id, toolTextResult(data));
        } catch (toolErr) {
          sendResult(id, toolTextResult({ error: toolErr.message || String(toolErr) }, true));
        }
        return;
      }
      case 'prompts/list': {
        sendResult(id, { prompts: PROMPTS });
        return;
      }
      case 'prompts/get': {
        const promptName = params?.name;
        const promptRes = getPromptResponse(promptName, params?.arguments || {});
        if (!promptRes) {
          sendError(id, -32602, `Unknown prompt: ${promptName}`);
          return;
        }
        sendResult(id, promptRes);
        return;
      }
      default: {
        if (!isNotification) {
          sendError(id, -32601, `Method not found: ${method}`);
        }
      }
    }
  } catch (err) {
    if (!isNotification) {
      sendError(id, -32603, err?.message || 'Internal error');
    }
  }
}

const rl = readline.createInterface({
  input: process.stdin,
  crlfDelay: Infinity
});

let pending = Promise.resolve();
rl.on('line', (line) => {
  const trimmed = line.trim();
  if (!trimmed) return;
  let parsed;
  try {
    parsed = JSON.parse(trimmed);
  } catch (e) {
    sendError(null, -32700, 'Parse error');
    return;
  }
  pending = pending.then(() => handleRequest(parsed));
});
