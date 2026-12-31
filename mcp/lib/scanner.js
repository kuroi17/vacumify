const fs = require('fs');
const fsp = fs.promises;
const path = require('path');
const crypto = require('crypto');
const os = require('os');
const { spawnSync } = require('child_process');

const LARGE_FILE_THRESHOLD = 16 * 1024 * 1024; // 16 MB
const PREFIX_BYTES = 1024;
const SAMPLE_BLOCK_BYTES = 64 * 1024;
const HASH_CONCURRENCY = 16;

const ALWAYS_EXCLUDED_FOLDERS = new Set([
  '.git',
  'system volume information',
  '$recycle.bin',
  'windows',
  'program files',
  'program files (x86)',
  'programdata',
  'appdata',
  'application data'
]);

const HIDDEN_DEV_FOLDERS = new Set([
  '.cache',
  '.npm',
  '.yarn',
  '.pnpm-store',
  '.gradle',
  '.m2',
  '.nuget',
  '.cargo',
  '.rustup',
  '.docker',
  '.android',
  '.vscode',
  '.vs'
]);

function formatBytes(bytes) {
  if (!bytes || bytes <= 0) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let idx = 0;
  let val = bytes;
  while (val >= 1024 && idx < units.length - 1) {
    val /= 1024;
    idx++;
  }
  return idx === 0 ? `${Math.round(val)} B` : `${val.toFixed(2).replace(/\.?0+$/, '')} ${units[idx]}`;
}

function formatDate(ms) {
  const d = new Date(ms);
  const pad = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

function getProtectedRoots() {
  if (process.platform === 'win32') {
    const winDir = process.env.WINDIR || 'C:\\Windows';
    const progFiles = process.env.ProgramFiles || 'C:\\Program Files';
    const progFilesX86 = process.env['ProgramFiles(x86)'] || 'C:\\Program Files (x86)';
    const progData = process.env.ProgramData || 'C:\\ProgramData';
    const appData = process.env.APPDATA || '';
    const localAppData = process.env.LOCALAPPDATA || '';
    return [winDir, progFiles, progFilesX86, progData, appData, localAppData]
      .filter(Boolean)
      .map((p) => path.resolve(p).toLowerCase());
  }
  return ['/system', '/library', '/bin', '/sbin', '/usr', '/etc', '/var', '/dev', '/proc', '/sys']
    .map((p) => path.resolve(p).toLowerCase());
}

const PROTECTED_ROOTS = getProtectedRoots();

function isProtectedRoot(targetPath) {
  try {
    const norm = path.resolve(targetPath).toLowerCase();
    return PROTECTED_ROOTS.includes(norm);
  } catch {
    return true;
  }
}

function isProtectedPath(targetPath) {
  try {
    const norm = path.resolve(targetPath).toLowerCase();
    return PROTECTED_ROOTS.some((root) => norm === root || norm.startsWith(root + path.sep));
  } catch {
    return true;
  }
}

async function parentHasAnyFile(parentDir, patterns) {
  if (!parentDir) return false;
  try {
    const entries = await fsp.readdir(parentDir);
    for (const name of entries) {
      const lower = name.toLowerCase();
      for (const pat of patterns) {
        if (pat.startsWith('*.')) {
          if (lower.endsWith(pat.slice(1))) return true;
        } else if (lower === pat.toLowerCase()) {
          return true;
        }
      }
    }
  } catch {}
  return false;
}

function isSystemNoiseFile(fileName) {
  if (!fileName) return true;
  const lower = fileName.toLowerCase();
  return (
    lower.startsWith('ntuser.dat') ||
    lower.startsWith('usrclass.dat') ||
    lower === 'desktop.ini' ||
    lower === 'thumbs.db' ||
    lower === '.ds_store'
  );
}

async function isDevCacheFolder(folderName, parentDir) {
  const lower = folderName.toLowerCase();
  if (lower === 'node_modules') return 'node_modules';
  if (lower === '.next' && (await parentHasAnyFile(parentDir, ['package.json']))) return '.next';
  if ((lower === '.nuxt' || lower === '.turbo' || lower === '.svelte-kit' || lower === '.parcel-cache') && (await parentHasAnyFile(parentDir, ['package.json']))) {
    return lower;
  }
  if (lower === 'venv' || lower === '.venv' || lower === '__pycache__') return 'Python venv';
  if (lower === '.gradle') return 'Gradle';

  if (lower === 'target' && (await parentHasAnyFile(parentDir, ['Cargo.toml', 'pom.xml']))) {
    return 'Rust target';
  }
  if ((lower === 'bin' || lower === 'obj') && (await parentHasAnyFile(parentDir, ['*.csproj', '*.fsproj', '*.vbproj', '*.sln']))) {
    return '.NET bin/obj';
  }
  return null;
}

function getRebuildCommand(cachePath, cacheType) {
  try {
    const parentDir = path.dirname(cachePath);
    const lowerType = (cacheType || '').toLowerCase();
    if (lowerType === 'node_modules' || lowerType === '.next' || lowerType === '.nuxt' || lowerType === '.turbo' || lowerType === '.svelte-kit' || lowerType === '.parcel-cache') {
      if (fs.existsSync(path.join(parentDir, 'pnpm-lock.yaml'))) return lowerType === 'node_modules' ? 'pnpm install' : 'pnpm build';
      if (fs.existsSync(path.join(parentDir, 'bun.lock')) || fs.existsSync(path.join(parentDir, 'bun.lockb'))) return lowerType === 'node_modules' ? 'bun install' : 'bun run build';
      if (fs.existsSync(path.join(parentDir, 'yarn.lock'))) return lowerType === 'node_modules' ? 'yarn install' : 'yarn build';
      return lowerType === 'node_modules' ? 'npm install' : 'npm run build';
    }
    if (lowerType === 'python venv') {
      if (fs.existsSync(path.join(parentDir, 'uv.lock'))) return 'uv sync';
      if (fs.existsSync(path.join(parentDir, 'poetry.lock'))) return 'poetry install';
      if (fs.existsSync(path.join(parentDir, 'requirements.txt'))) return 'pip install -r requirements.txt';
      return 'python -m venv .venv';
    }
    if (lowerType === 'rust target') {
      return fs.existsSync(path.join(parentDir, 'pom.xml')) ? 'mvn compile' : 'cargo build';
    }
    if (lowerType === '.net bin/obj') return 'dotnet restore && dotnet build';
    if (lowerType === 'gradle') return './gradlew build';
  } catch {}
  return 'Re-created automatically on next build';
}

async function fastGetDirectorySize(dirPath) {
  let total = 0;
  const queue = [dirPath];
  while (queue.length > 0) {
    const batch = queue.splice(0, 16);
    await Promise.all(batch.map(async (current) => {
      let entries;
      try {
        entries = await fsp.readdir(current, { withFileTypes: true });
      } catch {
        return;
      }
      const filePaths = [];
      for (const entry of entries) {
        if (entry.isSymbolicLink()) continue;
        const full = path.join(current, entry.name);
        if (entry.isDirectory()) {
          queue.push(full);
        } else if (entry.isFile()) {
          filePaths.push(full);
        }
      }
      if (filePaths.length > 0) {
        await Promise.all(filePaths.map(async (fp) => {
          try {
            const st = await fsp.stat(fp);
            total += st.size;
          } catch {}
        }));
      }
    }));
  }
  return total;
}

function getExtension(fileName) {
  const ext = path.extname(fileName);
  return ext ? ext.slice(1).toUpperCase() : '';
}

async function computePrefixHash(filePath, size) {
  const len = Math.min(PREFIX_BYTES, size);
  const fh = await fsp.open(filePath, 'r');
  try {
    const buf = Buffer.allocUnsafe(len);
    const { bytesRead } = await fh.read(buf, 0, len, 0);
    return crypto.createHash('sha256').update(buf.subarray(0, bytesRead)).digest('hex');
  } finally {
    await fh.close();
  }
}

async function computeContentHash(filePath, size, fastLargeSampling = true) {
  if (!fastLargeSampling || size <= LARGE_FILE_THRESHOLD) {
    return new Promise((resolve, reject) => {
      const hash = crypto.createHash('sha256');
      const stream = fs.createReadStream(filePath, { highWaterMark: 128 * 1024 });
      stream.on('data', (chunk) => hash.update(chunk));
      stream.on('end', () => resolve(hash.digest('hex')));
      stream.on('error', reject);
    });
  }

  // 8-point distributed sampling for files > 16 MB
  const fh = await fsp.open(filePath, 'r');
  try {
    const hash = crypto.createHash('sha256');
    const sizeBuf = Buffer.allocUnsafe(8);
    sizeBuf.writeBigInt64LE(BigInt(size));
    hash.update(sizeBuf);

    const blocks = 8;
    const buf = Buffer.allocUnsafe(SAMPLE_BLOCK_BYTES);
    for (let i = 0; i < blocks; i++) {
      const offset = i === blocks - 1
        ? Math.max(0, size - SAMPLE_BLOCK_BYTES)
        : Math.floor((i * (size - SAMPLE_BLOCK_BYTES)) / (blocks - 1));
      const { bytesRead } = await fh.read(buf, 0, SAMPLE_BLOCK_BYTES, offset);
      if (bytesRead > 0) {
        hash.update(buf.subarray(0, bytesRead));
      }
    }
    return `SAMPLE:${hash.digest('hex')}`;
  } finally {
    await fh.close();
  }
}

async function mapConcurrent(items, limit, fn) {
  const results = new Array(items.length);
  let idx = 0;
  async function worker() {
    while (idx < items.length) {
      const i = idx++;
      results[i] = await fn(items[i], i);
    }
  }
  const workers = Array.from({ length: Math.min(limit, items.length) }, () => worker());
  await Promise.all(workers);
  return results;
}

function isDriveRoot(targetPath) {
  try {
    const resolved = path.resolve(targetPath);
    const parsed = path.parse(resolved);
    return resolved.toLowerCase() === parsed.root.toLowerCase();
  } catch {
    return false;
  }
}

function getDriveRootTriageDirs(rootPath) {
  const triage = [];
  const home = os.homedir();
  if (home.toLowerCase().startsWith(rootPath.toLowerCase())) {
    const standardHubs = ['Downloads', 'Desktop', 'Documents', 'Videos', 'Pictures', 'Projects', 'source'];
    for (const hub of standardHubs) {
      const full = path.join(home, hub);
      if (fs.existsSync(full)) triage.push(full);
    }
  }
  return triage;
}

async function scanDirectory(rootPath, options = {}) {
  const {
    includeHidden = false,
    minDuplicateBytes = 100 * 1024,
    fastLargeSampling = true
  } = options;

  const resolvedRoot = path.resolve(rootPath);
  if (!fs.existsSync(resolvedRoot)) {
    throw new Error(`Directory does not exist: ${rootPath}`);
  }

  const files = [];
  const devCaches = [];
  const errors = [];
  let bytesScanned = 0;

  let queue;
  let seen;
  if (isDriveRoot(resolvedRoot)) {
    const triage = getDriveRootTriageDirs(resolvedRoot);
    queue = triage.filter((d) => fs.existsSync(d));
    seen = new Set(queue.map((d) => d.toLowerCase()));
  } else {
    queue = [resolvedRoot];
    seen = new Set([resolvedRoot.toLowerCase()]);
  }

  while (queue.length > 0) {
    // Process batch concurrently
    const batch = queue.splice(0, 16);
    await Promise.all(batch.map(async (dir) => {
      let entries;
      try {
        entries = await fsp.readdir(dir, { withFileTypes: true });
      } catch (err) {
        errors.push(`${dir}: ${err.message}`);
        return;
      }

      for (const entry of entries) {
        if (entry.isSymbolicLink()) continue;
        const fullPath = path.join(dir, entry.name);

        if (entry.isDirectory()) {
          if (isProtectedPath(fullPath)) continue;

          const cacheType = await isDevCacheFolder(entry.name, dir);
          if (cacheType) {
            try {
              const st = await fsp.stat(fullPath);
              const cacheSize = await fastGetDirectorySize(fullPath);
              const projName = path.basename(dir) || entry.name;
              devCaches.push({
                path: fullPath,
                projectName: projName,
                cacheType,
                size: cacheSize,
                lastModifiedMs: st.mtimeMs
              });
            } catch {}
            continue;
          }

          const lowerName = entry.name.toLowerCase();
          if (ALWAYS_EXCLUDED_FOLDERS.has(lowerName)) continue;
          if (!includeHidden && (entry.name.startsWith('.') || HIDDEN_DEV_FOLDERS.has(lowerName))) continue;

          const key = fullPath.toLowerCase();
          if (!seen.has(key)) {
            seen.add(key);
            queue.push(fullPath);
          }
        } else if (entry.isFile()) {
          if (isSystemNoiseFile(entry.name)) continue;
          try {
            const st = await fsp.stat(fullPath);
            bytesScanned += st.size;
            files.push({
              path: fullPath,
              name: entry.name,
              extension: getExtension(entry.name),
              size: st.size,
              lastAccessMs: st.atimeMs || st.mtimeMs,
              lastWriteMs: st.mtimeMs,
              duplicateGroupId: 0,
              duplicateGroupCount: 0
            });
          } catch (err) {
            errors.push(`${fullPath}: ${err.message}`);
          }
        }
      }
    }));
  }

  // Duplicate detection (3-stage pipeline)
  const reclaimableDuplicateBytes = await assignDuplicateGroups(files, minDuplicateBytes, fastLargeSampling);
  devCaches.sort((a, b) => b.size - a.size);

  return {
    files,
    devCaches,
    errors,
    bytesScanned,
    reclaimableDuplicateBytes
  };
}

async function assignDuplicateGroups(files, minDuplicateBytes, fastLargeSampling) {
  const bySize = new Map();
  for (const f of files) {
    if (f.size < minDuplicateBytes) continue;
    let list = bySize.get(f.size);
    if (!list) {
      list = [];
      bySize.set(f.size, list);
    }
    list.push(f);
  }

  const sizeCandidates = [];
  for (const grp of bySize.values()) {
    if (grp.length > 1) sizeCandidates.push(...grp);
  }
  if (sizeCandidates.length === 0) return 0;

  // Stage 2: 1 KB prefix hash
  const byPrefix = new Map();
  await mapConcurrent(sizeCandidates, HASH_CONCURRENCY, async (f) => {
    try {
      const pHash = await computePrefixHash(f.path, f.size);
      const key = `${f.size}:${pHash}`;
      let list = byPrefix.get(key);
      if (!list) {
        list = [];
        byPrefix.set(key, list);
      }
      list.push(f);
    } catch {}
  });

  const prefixCandidates = [];
  for (const grp of byPrefix.values()) {
    if (grp.length > 1) prefixCandidates.push(...grp);
  }
  if (prefixCandidates.length === 0) return 0;

  // Stage 3: Full / 8-point distributed SHA-256
  const byContent = new Map();
  await mapConcurrent(prefixCandidates, HASH_CONCURRENCY, async (f) => {
    try {
      const cHash = await computeContentHash(f.path, f.size, fastLargeSampling);
      const key = `${f.size}:${cHash}`;
      let list = byContent.get(key);
      if (!list) {
        list = [];
        byContent.set(key, list);
      }
      list.push(f);
    } catch {}
  });

  let groupId = 1;
  let reclaimable = 0;
  for (const grp of byContent.values()) {
    if (grp.length < 2) continue;
    const count = grp.length;
    reclaimable += (count - 1) * grp[0].size;
    for (const copy of grp) {
      copy.duplicateGroupId = groupId;
      copy.duplicateGroupCount = count;
    }
    groupId++;
  }

  return reclaimable;
}

function identifySafeJunk(files) {
  const safeList = [];
  const dirActiveCache = new Map();

  function isInActiveProject(filePath, fallbackMs) {
    const dir = path.dirname(filePath);
    if (dirActiveCache.has(dir)) return dirActiveCache.get(dir);
    const act = getProjectActivity(filePath, fallbackMs);
    const active = act.inProject && act.status === 'ACTIVE';
    dirActiveCache.set(dir, active);
    return active;
  }

  // 1. Redundant duplicate copies (keep newest intact, never auto-flag files inside ACTIVE projects)
  const dupGroups = new Map();
  for (const f of files) {
    if (f.duplicateGroupCount > 1) {
      let arr = dupGroups.get(f.duplicateGroupId);
      if (!arr) {
        arr = [];
        dupGroups.set(f.duplicateGroupId, arr);
      }
      arr.push(f);
    }
  }
  for (const copies of dupGroups.values()) {
    copies.sort((a, b) => b.lastWriteMs - a.lastWriteMs);
    for (let i = 1; i < copies.length; i++) {
      if (!isInActiveProject(copies[i].path, copies[i].lastWriteMs)) {
        safeList.push(copies[i]);
      }
    }
  }

  // 2. Obsolete installers & crash dumps (> 30 days untouched, outside ACTIVE projects)
  const cutoffMs = Date.now() - 30 * 24 * 60 * 60 * 1000;
  for (const f of files) {
    if (f.duplicateGroupCount > 1) continue;
    const ext = f.extension;
    const lowerName = f.name.toLowerCase();
    const isInstaller = ext === 'MSI' ||
      (ext === 'EXE' && (lowerName.includes('setup') || lowerName.includes('installer') || lowerName.includes('install')));
    const isCrashDump = ext === 'DMP' || (ext === 'LOG' && f.size > 20 * 1024 * 1024);

    const lastTouch = Math.max(f.lastAccessMs || 0, f.lastWriteMs || 0);
    if ((isInstaller || isCrashDump) && lastTouch <= cutoffMs && !isInActiveProject(f.path, f.lastWriteMs)) {
      safeList.push(f);
    }
  }

  return safeList;
}

function getProjectActivity(targetPath, fallbackLastWriteMs) {
  let current;
  try {
    const isDir = fs.existsSync(targetPath) && fs.statSync(targetPath).isDirectory();
    current = isDir ? path.dirname(path.resolve(targetPath)) : path.dirname(path.resolve(targetPath));
  } catch {
    current = path.dirname(targetPath);
  }

  let projectRoot = current;
  let lastTouchMs = fallbackLastWriteMs || Date.now();
  let inProject = false;

  try {
    for (let depth = 0; depth < 4 && current; depth++) {
      if (isProtectedRoot(current)) break;
      const gitDir = path.join(current, '.git');
      if (fs.existsSync(gitDir)) {
        inProject = true;
        projectRoot = current;
        const headLog = path.join(gitDir, 'logs', 'HEAD');
        const gitIndex = path.join(gitDir, 'index');
        if (fs.existsSync(headLog)) {
          lastTouchMs = fs.statSync(headLog).mtimeMs;
        } else if (fs.existsSync(gitIndex)) {
          lastTouchMs = fs.statSync(gitIndex).mtimeMs;
        } else {
          lastTouchMs = fs.statSync(current).mtimeMs;
        }
        break;
      }

      const hasMarker =
        fs.existsSync(path.join(current, 'package.json')) ||
        fs.existsSync(path.join(current, 'Cargo.toml')) ||
        fs.existsSync(path.join(current, 'pyproject.toml'));

      if (hasMarker) {
        inProject = true;
        projectRoot = current;
        lastTouchMs = fs.statSync(current).mtimeMs;
        break;
      }

      const parent = path.dirname(current);
      if (parent === current) break;
      current = parent;
    }
  } catch {}

  const daysUntouched = Math.max(0, Math.floor((Date.now() - lastTouchMs) / (24 * 60 * 60 * 1000)));
  let status = 'ABANDONED';
  if (daysUntouched <= 14) status = 'ACTIVE';
  else if (daysUntouched <= 90) status = 'DORMANT';

  return { status, daysUntouched, projectRoot, inProject };
}

async function recycleItems(paths, dryRun = false) {
  let recycled = 0;
  let failed = 0;
  let protectedSkipped = 0;
  let recycledBytes = 0;
  const recycledPaths = [];
  const validTargets = [];

  for (const p of paths) {
    if (!p || isProtectedPath(p) || isProtectedRoot(p)) {
      protectedSkipped++;
      continue;
    }
    if (!fs.existsSync(p)) {
      failed++;
      continue;
    }
    try {
      const st = fs.statSync(p);
      const size = st.isDirectory() ? await fastGetDirectorySize(p) : st.size;
      validTargets.push({ path: p, isDir: st.isDirectory(), size });
    } catch {
      failed++;
    }
  }

  if (dryRun) {
    for (const t of validTargets) {
      recycled++;
      recycledBytes += t.size;
      recycledPaths.push(t.path);
    }
    return { dryRun: true, recycledCount: recycled, recycledBytes, recycledFormatted: formatBytes(recycledBytes), failedCount: failed, protectedSkipped, recycledPaths };
  }

  if (validTargets.length > 0) {
    if (process.platform === 'win32') {
      // Safe Windows Recycle Bin via Microsoft.VisualBasic.FileIO
      const psScript = `
Add-Type -AssemblyName Microsoft.VisualBasic
$items = $env:VACUMIFY_RECYCLE_JSON | ConvertFrom-Json
foreach ($item in $items) {
  try {
    if ($item.isDir) {
      [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($item.path, 'OnlyErrorDialogs', 'SendToRecycleBin')
    } else {
      [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($item.path, 'OnlyErrorDialogs', 'SendToRecycleBin')
    }
    Write-Output "OK:$($item.path)"
  } catch {
    Write-Output "ERR:$($item.path)"
  }
}
`;
      const encoded = Buffer.from(psScript, 'utf16le').toString('base64');
      const res = spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-EncodedCommand', encoded], {
        env: { ...process.env, VACUMIFY_RECYCLE_JSON: JSON.stringify(validTargets) },
        encoding: 'utf8'
      });

      const okSet = new Set();
      if (res.stdout) {
        for (const line of res.stdout.split(/\r?\n/)) {
          if (line.startsWith('OK:')) okSet.add(line.slice(3).trim());
        }
      }
      for (const t of validTargets) {
        if (okSet.has(t.path) || !fs.existsSync(t.path)) {
          recycled++;
          recycledBytes += t.size;
          recycledPaths.push(t.path);
        } else {
          failed++;
        }
      }
    } else if (process.platform === 'darwin') {
      for (const t of validTargets) {
        const res = spawnSync('osascript', ['-e', `tell application "Finder" to delete POSIX file "${t.path.replace(/"/g, '\\"')}"`]);
        if (res.status === 0 && !fs.existsSync(t.path)) {
          recycled++;
          recycledBytes += t.size;
          recycledPaths.push(t.path);
        } else {
          failed++;
        }
      }
    } else {
      for (const t of validTargets) {
        const res = spawnSync('gio', ['trash', t.path]);
        if (res.status === 0 && !fs.existsSync(t.path)) {
          recycled++;
          recycledBytes += t.size;
          recycledPaths.push(t.path);
        } else {
          failed++;
        }
      }
    }
  }

  let batchId = null;
  if (recycled > 0) {
    batchId = recordCleanupHistory({
      action: 'recycle',
      itemCount: recycled,
      bytesReclaimed: recycledBytes,
      paths: recycledPaths.slice(0, 100)
    });
  }

  return {
    dryRun: false,
    batchId,
    recycledCount: recycled,
    recycledBytes,
    recycledFormatted: formatBytes(recycledBytes),
    failedCount: failed,
    protectedSkipped,
    recycledPaths: recycledPaths.slice(0, 50)
  };
}

async function cleanTempFiles(options = {}) {
  const {
    olderThanHours = 48,
    dryRun = false,
    targetDir = null
  } = options;

  const tempDirs = targetDir
    ? [path.resolve(targetDir)]
    : [
        process.env.TEMP || os.tmpdir(),
        process.env.TMP,
        process.platform === 'win32' ? 'C:\\Windows\\Temp' : null
      ].filter(Boolean).map((p) => path.resolve(p));

  const uniqueDirs = Array.from(new Set(tempDirs.map((d) => d.toLowerCase()))).map((lower) =>
    tempDirs.find((d) => d.toLowerCase() === lower)
  );

  const cutoff = Date.now() - (Number(olderThanHours) * 60 * 60 * 1000);

  let deletedFiles = 0;
  let deletedFolders = 0;
  let reclaimedBytes = 0;
  let skippedCount = 0;
  const sampleCandidates = [];

  for (const dir of uniqueDirs) {
    if (!fs.existsSync(dir)) continue;

    function processDir(currentDir) {
      let entries;
      try {
        entries = fs.readdirSync(currentDir, { withFileTypes: true });
      } catch {
        skippedCount++;
        return;
      }

      for (const entry of entries) {
        if (entry.isSymbolicLink()) continue;
        const fullPath = path.join(currentDir, entry.name);

        try {
          if (entry.isDirectory()) {
            processDir(fullPath);
            try {
              const st = fs.statSync(fullPath);
              if (st.mtimeMs < cutoff) {
                if (!dryRun) {
                  fs.rmdirSync(fullPath);
                }
                deletedFolders++;
              }
            } catch {
              // Directory not empty or locked
            }
          } else if (entry.isFile()) {
            const st = fs.statSync(fullPath);
            if (st.mtimeMs < cutoff) {
              if (dryRun) {
                if (sampleCandidates.length < 50) {
                  sampleCandidates.push({
                    path: fullPath,
                    name: entry.name,
                    size: st.size,
                    sizeFormatted: formatBytes(st.size),
                    lastWrite: formatDate(st.mtimeMs)
                  });
                }
              } else {
                fs.unlinkSync(fullPath);
              }
              deletedFiles++;
              reclaimedBytes += st.size;
            } else {
              skippedCount++;
            }
          }
        } catch {
          skippedCount++;
        }
      }
    }

    processDir(dir);
  }

  const tempResult = {
    dryRun,
    olderThanHours,
    targetPaths: uniqueDirs,
    deletedFiles,
    deletedFolders,
    reclaimedBytes,
    reclaimedFormatted: formatBytes(reclaimedBytes),
    skippedCount,
    sampleCandidates: dryRun ? sampleCandidates : undefined
  };

  if (!dryRun && deletedFiles > 0) {
    recordCleanupHistory({
      action: 'clean_temp',
      itemCount: deletedFiles,
      bytesReclaimed: reclaimedBytes,
      paths: uniqueDirs
    });
  }

  return tempResult;
}

function getHistoryFilePath() {
  return path.join(os.homedir(), '.vacumify', 'history.json');
}

function recordCleanupHistory(entry) {
  try {
    const historyFile = getHistoryFilePath();
    fs.mkdirSync(path.dirname(historyFile), { recursive: true });
    let data = { totalLifetimeBytes: 0, totalLifetimeItems: 0, entries: [] };
    if (fs.existsSync(historyFile)) {
      try {
        const parsed = JSON.parse(fs.readFileSync(historyFile, 'utf8'));
        if (parsed && Array.isArray(parsed.entries)) {
          data = parsed;
        }
      } catch {}
    }
    const batchId = crypto.randomBytes(6).toString('hex');
    const item = {
      batchId,
      timestamp: new Date().toISOString(),
      action: entry.action || 'recycle',
      itemCount: Number(entry.itemCount) || 0,
      bytesReclaimed: Number(entry.bytesReclaimed) || 0,
      bytesFormatted: formatBytes(Number(entry.bytesReclaimed) || 0),
      restored: false,
      paths: Array.isArray(entry.paths) ? entry.paths.slice(0, 100) : []
    };
    data.totalLifetimeBytes = (Number(data.totalLifetimeBytes) || 0) + item.bytesReclaimed;
    data.totalLifetimeItems = (Number(data.totalLifetimeItems) || 0) + item.itemCount;
    data.entries.unshift(item);
    data.entries = data.entries.slice(0, 50);
    fs.writeFileSync(historyFile, JSON.stringify(data, null, 2), 'utf8');
    return batchId;
  } catch {
    return null;
  }
}

async function undoLastCleanup(options = {}) {
  const { batchId = null, dryRun = false } = options;
  const historyFile = getHistoryFilePath();
  if (!fs.existsSync(historyFile)) {
    return { ok: false, error: 'No cleanup history found yet.' };
  }

  let data;
  try {
    data = JSON.parse(fs.readFileSync(historyFile, 'utf8'));
  } catch {
    return { ok: false, error: 'Could not read cleanup history file.' };
  }

  const entries = Array.isArray(data?.entries) ? data.entries : [];
  const target = batchId
    ? entries.find((e) => e.batchId === batchId && e.action === 'recycle')
    : entries.find((e) => e.action === 'recycle' && !e.restored && Array.isArray(e.paths) && e.paths.length > 0);

  if (!target) {
    return {
      ok: false,
      error: batchId
        ? `No recycle batch found with batchId "${batchId}".`
        : 'No un-restored recycle batch found in cleanup history.'
    };
  }

  const targetPaths = Array.isArray(target.paths) ? target.paths : [];
  if (dryRun) {
    return {
      ok: true,
      dryRun: true,
      batchId: target.batchId || null,
      timestamp: target.timestamp,
      itemCount: targetPaths.length,
      bytesFormatted: target.bytesFormatted || formatBytes(target.bytesReclaimed || 0),
      paths: targetPaths.slice(0, 50)
    };
  }

  const restoredPaths = [];
  const alreadyExistsPaths = [];
  const failedPaths = [];

  if (process.platform === 'win32') {
    const psScript = `
$ErrorActionPreference = 'Stop'
$paths = $env:VACUMIFY_UNDO_JSON | ConvertFrom-Json
$shell = New-Object -ComObject Shell.Application
$bin = $shell.Namespace(10)
$binItems = @($bin.Items())

foreach ($orig in $paths) {
  try {
    if (Test-Path -LiteralPath $orig) {
      Write-Output "EXISTS:$orig"
      continue
    }
    $origDir = Split-Path -Path $orig -Parent
    $origName = Split-Path -Path $orig -Leaf
    $origBase = [System.IO.Path]::GetFileNameWithoutExtension($orig)
    if ($origDir -and (Test-Path -LiteralPath $origDir)) {
      try { $origDir = (Get-Item -LiteralPath $origDir).FullName } catch {}
    }

    $matched = $null
    foreach ($it in $binItems) {
      $d1 = $bin.GetDetailsOf($it, 1)
      $d0 = $bin.GetDetailsOf($it, 0)
      if ($d1 -ieq $origDir -and ($it.Name -ieq $origName -or $d0 -ieq $origName -or $it.Name -ieq $origBase)) {
        $matched = $it
        break
      }
    }

    if ($null -eq $matched) {
      Write-Output "MISS:$orig"
      continue
    }

    if ($origDir -and -not (Test-Path -LiteralPath $origDir)) {
      New-Item -ItemType Directory -Path $origDir -Force | Out-Null
    }
    $rPath = $matched.Path
    Move-Item -LiteralPath $rPath -Destination $orig -Force
    $leaf = Split-Path -Path $rPath -Leaf
    if ($leaf -match '^\\$R') {
      $iPath = Join-Path (Split-Path -Path $rPath -Parent) ($leaf -replace '^\\$R', '$I')
      if (Test-Path -LiteralPath $iPath) {
        Remove-Item -LiteralPath $iPath -Force -ErrorAction SilentlyContinue
      }
    }
    Write-Output "OK:$orig"
  } catch {
    Write-Output "ERR:$orig"
  }
}
`;
    const encoded = Buffer.from(psScript, 'utf16le').toString('base64');
    const res = spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-EncodedCommand', encoded], {
      env: { ...process.env, VACUMIFY_UNDO_JSON: JSON.stringify(targetPaths) },
      encoding: 'utf8'
    });

    const outLines = (res.stdout || '').split(/\r?\n/);
    const okSet = new Set();
    const existsSet = new Set();
    for (const line of outLines) {
      if (line.startsWith('OK:')) okSet.add(line.slice(3).trim());
      else if (line.startsWith('EXISTS:')) existsSet.add(line.slice(7).trim());
    }
    for (const p of targetPaths) {
      if (okSet.has(p)) restoredPaths.push(p);
      else if (existsSet.has(p)) alreadyExistsPaths.push(p);
      else failedPaths.push(p);
    }
  } else if (process.platform === 'darwin') {
    const trashDir = path.join(os.homedir(), '.Trash');
    for (const orig of targetPaths) {
      if (fs.existsSync(orig)) {
        alreadyExistsPaths.push(orig);
        continue;
      }
      const candidate = path.join(trashDir, path.basename(orig));
      try {
        if (fs.existsSync(candidate)) {
          fs.mkdirSync(path.dirname(orig), { recursive: true });
          fs.renameSync(candidate, orig);
          restoredPaths.push(orig);
        } else {
          failedPaths.push(orig);
        }
      } catch {
        failedPaths.push(orig);
      }
    }
  } else {
    const xdgData = process.env.XDG_DATA_HOME || path.join(os.homedir(), '.local', 'share');
    const infoDir = path.join(xdgData, 'Trash', 'info');
    const filesDir = path.join(xdgData, 'Trash', 'files');
    const trashMap = new Map();
    try {
      if (fs.existsSync(infoDir)) {
        for (const f of fs.readdirSync(infoDir)) {
          if (!f.endsWith('.trashinfo')) continue;
          const raw = fs.readFileSync(path.join(infoDir, f), 'utf8');
          const m = raw.match(/^Path=(.+)$/m);
          if (m) {
            const decoded = decodeURIComponent(m[1].trim());
            const base = f.slice(0, -'.trashinfo'.length);
            trashMap.set(decoded, { file: path.join(filesDir, base), info: path.join(infoDir, f) });
          }
        }
      }
    } catch {}

    for (const orig of targetPaths) {
      if (fs.existsSync(orig)) {
        alreadyExistsPaths.push(orig);
        continue;
      }
      const hit = trashMap.get(orig);
      try {
        if (hit && fs.existsSync(hit.file)) {
          fs.mkdirSync(path.dirname(orig), { recursive: true });
          fs.renameSync(hit.file, orig);
          try { fs.unlinkSync(hit.info); } catch {}
          restoredPaths.push(orig);
        } else {
          failedPaths.push(orig);
        }
      } catch {
        failedPaths.push(orig);
      }
    }
  }

  if (restoredPaths.length > 0 && failedPaths.length === 0) {
    target.restored = true;
    target.restoredAt = new Date().toISOString();
    try {
      fs.writeFileSync(historyFile, JSON.stringify(data, null, 2), 'utf8');
    } catch {}
  }

  return {
    ok: restoredPaths.length > 0 || (alreadyExistsPaths.length > 0 && failedPaths.length === 0),
    dryRun: false,
    batchId: target.batchId || null,
    restoredCount: restoredPaths.length,
    alreadyExistsCount: alreadyExistsPaths.length,
    failedCount: failedPaths.length,
    restoredPaths: restoredPaths.slice(0, 50),
    failedPaths: failedPaths.slice(0, 20)
  };
}

function getCleanupHistory(limit = 10) {
  const historyFile = getHistoryFilePath();
  if (!fs.existsSync(historyFile)) {
    return {
      historyPath: historyFile,
      totalLifetimeBytes: 0,
      totalLifetimeFormatted: '0 B',
      totalLifetimeItems: 0,
      recentBatches: []
    };
  }
  try {
    const data = JSON.parse(fs.readFileSync(historyFile, 'utf8'));
    const maxItems = Math.max(1, Math.min(50, Number(limit) || 10));
    return {
      historyPath: historyFile,
      totalLifetimeBytes: Number(data.totalLifetimeBytes) || 0,
      totalLifetimeFormatted: formatBytes(Number(data.totalLifetimeBytes) || 0),
      totalLifetimeItems: Number(data.totalLifetimeItems) || 0,
      recentBatches: Array.isArray(data.entries) ? data.entries.slice(0, maxItems) : []
    };
  } catch {
    return {
      historyPath: historyFile,
      totalLifetimeBytes: 0,
      totalLifetimeFormatted: '0 B',
      totalLifetimeItems: 0,
      recentBatches: []
    };
  }
}

async function getDiskUsage(rootPath, options = {}) {
  const limit = Math.max(1, Math.min(50, Number(options.limit) || 15));
  const resolvedRoot = path.resolve(rootPath);
  if (!fs.existsSync(resolvedRoot)) {
    throw new Error(`Directory does not exist: ${rootPath}`);
  }

  let driveInfo = null;
  if (typeof fs.statfsSync === 'function') {
    try {
      const sfs = fs.statfsSync(resolvedRoot);
      const totalBytes = Number(sfs.blocks) * Number(sfs.bsize);
      const freeBytes = Number(sfs.bavail) * Number(sfs.bsize);
      const usedBytes = Math.max(0, totalBytes - freeBytes);
      driveInfo = {
        totalBytes,
        totalFormatted: formatBytes(totalBytes),
        usedBytes,
        usedFormatted: formatBytes(usedBytes),
        freeBytes,
        freeFormatted: formatBytes(freeBytes),
        usedPercent: totalBytes > 0 ? Number(((usedBytes / totalBytes) * 100).toFixed(1)) : 0
      };
    } catch {}
  }

  let entries;
  try {
    entries = await fsp.readdir(resolvedRoot, { withFileTypes: true });
  } catch (err) {
    throw new Error(`Cannot read directory ${resolvedRoot}: ${err.message}`);
  }

  const dirsToMeasure = [];
  let directFilesBytes = 0;
  let directFilesCount = 0;
  let skippedProtected = 0;

  for (const entry of entries) {
    if (entry.isSymbolicLink()) continue;
    const fullPath = path.join(resolvedRoot, entry.name);
    if (entry.isDirectory()) {
      const lower = entry.name.toLowerCase();
      if (isProtectedRoot(fullPath) || lower === '$recycle.bin' || lower === 'system volume information') {
        skippedProtected++;
        continue;
      }
      dirsToMeasure.push({ name: entry.name, path: fullPath });
    } else if (entry.isFile()) {
      try {
        const st = await fsp.stat(fullPath);
        directFilesBytes += st.size;
        directFilesCount++;
      } catch {}
    }
  }

  const measured = await mapConcurrent(dirsToMeasure, 8, async (d) => {
    const size = await fastGetDirectorySize(d.path);
    let lastModified = '';
    try {
      const st = await fsp.stat(d.path);
      lastModified = formatDate(st.mtimeMs);
    } catch {}
    return {
      name: d.name,
      path: d.path,
      size,
      sizeFormatted: formatBytes(size),
      lastModified
    };
  });

  measured.sort((a, b) => b.size - a.size);
  const totalMeasuredBytes = directFilesBytes + measured.reduce((acc, d) => acc + d.size, 0);

  const topFolders = measured.slice(0, limit).map((d) => ({
    ...d,
    percentOfFolder: totalMeasuredBytes > 0 ? Number(((d.size / totalMeasuredBytes) * 100).toFixed(1)) : 0
  }));

  return {
    scannedPath: resolvedRoot,
    driveInfo,
    totalMeasuredBytes,
    totalMeasuredFormatted: formatBytes(totalMeasuredBytes),
    directFilesCount,
    directFilesBytes,
    directFilesFormatted: formatBytes(directFilesBytes),
    totalSubfolders: measured.length,
    skippedProtected,
    topFolders
  };
}

async function getGlobalDevCaches() {
  const home = os.homedir();
  const isWin = process.platform === 'win32';
  const localAppData = process.env.LOCALAPPDATA || path.join(home, 'AppData', 'Local');

  const globalTargets = [
    // Package manager stores (Safe to regenerate)
    { type: 'Gradle Cache', path: path.join(home, '.gradle', 'caches'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'Re-downloaded automatically by Gradle' },
    { type: 'NuGet Packages', path: path.join(home, '.nuget', 'packages'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'dotnet restore' },
    { type: 'npm Cache', path: isWin ? path.join(localAppData, 'npm-cache') : path.join(home, '.npm'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'npm cache clean --force' },
    { type: 'pnpm Store', path: isWin ? path.join(localAppData, 'pnpm', 'store') : path.join(home, '.local', 'share', 'pnpm', 'store'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'pnpm store prune' },
    { type: 'Bun Cache', path: path.join(home, '.bun', 'install', 'cache'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'bun pm cache rm' },
    { type: 'Yarn Cache', path: isWin ? path.join(localAppData, 'Yarn', 'Cache') : path.join(home, '.cache', 'yarn'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'yarn cache clean' },
    { type: 'pip Cache', path: isWin ? path.join(localAppData, 'pip', 'cache') : path.join(home, '.cache', 'pip'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'pip cache purge' },
    { type: 'uv Cache', path: isWin ? path.join(localAppData, 'uv', 'cache') : path.join(home, '.cache', 'uv'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'uv cache clean' },
    { type: 'Cargo Cache', path: path.join(home, '.cargo', 'registry', 'cache'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'Re-downloaded on cargo build' },
    { type: 'Go Module Cache', path: path.join(home, 'go', 'pkg', 'mod', 'cache'), category: 'package_cache', riskTier: 'SAFE_REGENERATABLE', rebuildCommand: 'go clean -modcache' },

    // Local AI / LLM & ML Model Bloat (Caution: slow to re-download, never auto-selected)
    { type: 'Ollama Local Models', path: path.join(home, '.ollama', 'models'), category: 'ai_ml_models', riskTier: 'CAUTION_SLOW_REDOWNLOAD', rebuildCommand: 'ollama rm <model> (re-pull with ollama pull)' },
    { type: 'Hugging Face Cache', path: path.join(home, '.cache', 'huggingface'), category: 'ai_ml_models', riskTier: 'CAUTION_SLOW_REDOWNLOAD', rebuildCommand: 'Re-downloaded on next model run' },
    { type: 'LM Studio Models', path: path.join(home, '.lmstudio', 'models'), category: 'ai_ml_models', riskTier: 'CAUTION_SLOW_REDOWNLOAD', rebuildCommand: 'Manage or remove unused GGUF models in LM Studio' },
    { type: 'LM Studio Legacy Cache', path: path.join(home, '.cache', 'lm-studio', 'models'), category: 'ai_ml_models', riskTier: 'CAUTION_SLOW_REDOWNLOAD', rebuildCommand: 'Manage or remove unused GGUF models in LM Studio' },
    { type: 'PyTorch Hub Cache', path: path.join(home, '.cache', 'torch'), category: 'ai_ml_models', riskTier: 'CAUTION_SLOW_REDOWNLOAD', rebuildCommand: 'Re-downloaded on next PyTorch run' },
    { type: 'Keras Model Cache', path: path.join(home, '.keras', 'models'), category: 'ai_ml_models', riskTier: 'CAUTION_SLOW_REDOWNLOAD', rebuildCommand: 'Re-downloaded on next Keras run' }
  ];

  const existingTargets = globalTargets.filter((t) => fs.existsSync(t.path));
  const results = [];
  await mapConcurrent(existingTargets, 6, async (t) => {
    try {
      const size = await fastGetDirectorySize(t.path);
      if (size > 10 * 1024 * 1024) { // > 10 MB
        const st = fs.statSync(t.path);
        results.push({
          path: t.path,
          projectName: t.category === 'ai_ml_models' ? 'Local AI / ML Models' : 'Global Environment',
          cacheType: t.type,
          category: t.category,
          riskTier: t.riskTier,
          rebuildCommand: t.rebuildCommand,
          size,
          sizeFormatted: formatBytes(size),
          lastModified: formatDate(st.mtimeMs),
          activityStatus: t.category === 'ai_ml_models' ? 'AI_MODEL_STORE' : 'GLOBAL_STORE',
          daysUntouched: Math.max(0, Math.floor((Date.now() - st.mtimeMs) / (24 * 60 * 60 * 1000))),
          projectRoot: t.path
        });
      }
    } catch {}
  });

  // Docker & WSL2 Virtual Disk bloat detection (Windows) — inspect only, never auto-recycle
  if (isWin) {
    const vhdxCandidates = [
      { type: 'Docker Desktop VHDX', path: path.join(localAppData, 'Docker', 'wsl', 'disk', 'docker_data.vhdx'), rebuildCommand: 'docker system prune -a && wsl --shutdown' },
      { type: 'Docker WSL Data VHDX', path: path.join(localAppData, 'Docker', 'wsl', 'data', 'ext4.vhdx'), rebuildCommand: 'docker system prune -a && wsl --shutdown' }
    ];
    for (const v of vhdxCandidates) {
      if (fs.existsSync(v.path)) {
        try {
          const st = fs.statSync(v.path);
          if (st.size > 100 * 1024 * 1024) {
            results.push({
              path: v.path,
              projectName: 'Docker / WSL2 Virtual Disk',
              cacheType: v.type,
              category: 'container_vm',
              riskTier: 'CAUTION_VIRTUAL_DISK',
              rebuildCommand: v.rebuildCommand,
              size: st.size,
              sizeFormatted: formatBytes(st.size),
              lastModified: formatDate(st.mtimeMs),
              activityStatus: 'VIRTUAL_DISK',
              daysUntouched: Math.max(0, Math.floor((Date.now() - st.mtimeMs) / (24 * 60 * 60 * 1000))),
              projectRoot: path.dirname(v.path)
            });
          }
        } catch {}
      }
    }
  }

  return results;
}

module.exports = {
  scanDirectory,
  identifySafeJunk,
  getProjectActivity,
  getRebuildCommand,
  recycleItems,
  cleanTempFiles,
  getGlobalDevCaches,
  getDiskUsage,
  recordCleanupHistory,
  getCleanupHistory,
  undoLastCleanup,
  formatBytes,
  formatDate
};

