using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vacumify;

public sealed class FileEntry : INotifyPropertyChanged
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public required long Size { get; init; }
    public required DateTime LastAccessUtc { get; init; }
    public required DateTime LastWriteUtc { get; init; }
    public string? Hash { get; set; }
    internal string? QuickSig { get; set; }
    public int DuplicateGroupId { get; set; }
    public int DuplicateGroupCount { get; set; }
    public string SafetyVerdict { get; set; } = "REVIEW";
    public string SafetyReason { get; set; } = "Review before moving to Recycle Bin.";
    public string ActivityStatus { get; set; } = "";

    public DateTime LastTouchUtc => LastAccessUtc > LastWriteUtc ? LastAccessUtc : LastWriteUtc;

    public string SafetyBadgeBg => SafetyVerdict switch
    {
        "SAFE" => "#ECFDF5",
        "KEEP" => "#EFF6FF",
        "CAUTION" => "#FEF2F2",
        _ => "#FFFBEB"
    };

    public string SafetyBadgeBorder => SafetyVerdict switch
    {
        "SAFE" => "#A7F3D0",
        "KEEP" => "#BFDBFE",
        "CAUTION" => "#FECACA",
        _ => "#FDE68A"
    };

    public string SafetyBadgeFg => SafetyVerdict switch
    {
        "SAFE" => "#047857",
        "KEEP" => "#1D4ED8",
        "CAUTION" => "#B91C1C",
        _ => "#B45309"
    };

    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string SizeText => FormatBytes(Size);
    public string AccessedText => LastAccessUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string ModifiedText => LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public string ExtensionText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Path)) return "FILE";
            var ext = System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
            return string.IsNullOrEmpty(ext) ? "FILE" : (ext.Length > 6 ? ext[..6] : ext);
        }
    }

    public string FileCategory => ExtensionText switch
    {
        "PDF" => "PDF",
        "XLS" or "XLSX" or "CSV" => "Excel",
        "DOC" or "DOCX" or "RTF" => "Word",
        "PPT" or "PPTX" => "PowerPoint",
        "CS" or "PY" or "JS" or "TS" or "JSON" or "HTML" or "CSS" or "XML" or "CPP" or "C" or "H" or "JAVA" or "GO" or "RS" or "PHP" or "SH" or "BAT" or "PS1" or "SQL" => "Code",
        "PNG" or "JPG" or "JPEG" or "GIF" or "WEBP" or "BMP" or "SVG" or "ICO" => "Image",
        "MP4" or "MKV" or "MOV" or "AVI" or "WEBM" or "FLV" => "Video",
        "MP3" or "WAV" or "FLAC" or "AAC" or "OGG" or "M4A" => "Audio",
        "ZIP" or "RAR" or "7Z" or "TAR" or "GZ" or "BZ2" or "ISO" => "Archive",
        "TXT" or "MD" or "LOG" => "Text",
        _ => "Other"
    };

    public string IconResourceKey => FileCategory switch
    {
        "PDF" => "FileIconPdf",
        "Excel" => "FileIconExcel",
        "Word" => "FileIconWord",
        "PowerPoint" => "FileIconPowerPoint",
        "Code" => "FileIconCode",
        "Image" => "FileIconImage",
        "Video" => "FileIconVideo",
        "Audio" => "FileIconAudio",
        "Archive" => "FileIconArchive",
        "Text" => "FileIconText",
        _ => "FileIconGeneric"
    };

    public System.Windows.Media.ImageSource? IconImage
    {
        get
        {
            if (System.Windows.Application.Current is not null && System.Windows.Application.Current.Resources.Contains(IconResourceKey))
            {
                return System.Windows.Application.Current.Resources[IconResourceKey] as System.Windows.Media.ImageSource;
            }
            return null;
        }
    }

    public string TypeBadgeBg => FileCategory switch
    {
        "PDF" => "#FEF2F2",
        "Excel" => "#F0FDF4",
        "Word" => "#EFF6FF",
        "PowerPoint" => "#FFF7ED",
        "Code" => "#FAF5FF",
        "Image" => "#FDF2F8",
        "Video" => "#FFF1F2",
        "Audio" => "#F0FDFA",
        "Archive" => "#FFFBEB",
        "Text" => "#F8FAFC",
        _ => "#F0F9FF"
    };

    public string TypeBadgeBorder => FileCategory switch
    {
        "PDF" => "#FECACA",
        "Excel" => "#BBF7D0",
        "Word" => "#BFDBFE",
        "PowerPoint" => "#FED7AA",
        "Code" => "#E9D5FF",
        "Image" => "#FBCFE8",
        "Video" => "#FECDD3",
        "Audio" => "#99F6E4",
        "Archive" => "#FDE68A",
        "Text" => "#E2E8F0",
        _ => "#BAE6FD"
    };

    public string TypeBadgeFg => FileCategory switch
    {
        "PDF" => "#DC2626",
        "Excel" => "#16A34A",
        "Word" => "#2563EB",
        "PowerPoint" => "#EA580C",
        "Code" => "#7C3AED",
        "Image" => "#DB2777",
        "Video" => "#E11D48",
        "Audio" => "#0D9488",
        "Archive" => "#D97706",
        "Text" => "#64748B",
        _ => "#0284C7"
    };

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double n = bytes;
        int i = 0;
        while (n >= 1024 && i < units.Length - 1)
        {
            n /= 1024;
            i++;
        }
        return $"{n:0.##} {units[i]}";
    }
}

public sealed record ScanOptions(
    bool IncludeHiddenCaches = false,
    long MinDuplicateBytes = 100L * 1024,
    bool FastLargeFileSampling = true
);

public sealed record ScanProgress(long Files, long Bytes, string CurrentPath, string Stage = "Scanning");

public sealed record ScanResult(
    IReadOnlyList<FileEntry> Files,
    IReadOnlyList<DevCacheEntry> DevCaches,
    IReadOnlyList<string> Errors,
    long BytesScanned,
    long ReclaimableDuplicateBytes
);

public sealed class DevCacheEntry : INotifyPropertyChanged
{
    public required string Path { get; init; }
    public required string ProjectName { get; init; }
    public required string CacheType { get; init; }
    public required long Size { get; set; }
    public required DateTime LastModifiedUtc { get; init; }
    public string ActivityStatus { get; init; } = "DORMANT";
    public int DaysUntouched { get; init; }
    public string RiskTier { get; init; } = "SAFE_REGENERATABLE";
    public string RebuildCommand { get; init; } = "Re-created automatically on next build";

    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string SizeText => FileEntry.FormatBytes(Size);
    public string ModifiedText => LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string ActivityLabel => ActivityStatus == "ABANDONED"
        ? $"SAFE ({DaysUntouched}d)"
        : (ActivityStatus == "ACTIVE" ? $"ACTIVE ({DaysUntouched}d)" : $"DORMANT ({DaysUntouched}d)");

    public string ActivityBadgeBg => ActivityStatus switch
    {
        "ABANDONED" => "#ECFDF5",
        "ACTIVE" => "#FEF2F2",
        _ => "#FFFBEB"
    };

    public string ActivityBadgeBorder => ActivityStatus switch
    {
        "ABANDONED" => "#A7F3D0",
        "ACTIVE" => "#FECACA",
        _ => "#FDE68A"
    };

    public string ActivityBadgeFg => ActivityStatus switch
    {
        "ABANDONED" => "#047857",
        "ACTIVE" => "#B91C1C",
        _ => "#B45309"
    };

    public string TypeBadgeBg => CacheType switch
    {
        "node_modules" => "#DCFCE7",
        "Python venv" => "#DBEAFE",
        ".NET bin/obj" => "#F3E8FF",
        "Rust target" => "#FFEDD5",
        ".next" => "#E0F2FE",
        _ => "#F1F5F9"
    };

    public string TypeBadgeBorder => CacheType switch
    {
        "node_modules" => "#86EFAC",
        "Python venv" => "#93C5FD",
        ".NET bin/obj" => "#D8B4FE",
        "Rust target" => "#FDBA74",
        ".next" => "#7DD3FC",
        _ => "#CBD5E1"
    };

    public string TypeBadgeFg => CacheType switch
    {
        "node_modules" => "#15803D",
        "Python venv" => "#1D4ED8",
        ".NET bin/obj" => "#7E22CE",
        "Rust target" => "#C2410C",
        ".next" => "#0369A1",
        _ => "#475569"
    };
}

public static class Scanner
{
    private const long LargeFileFullHashThreshold = 16L * 1024 * 1024;

    private static readonly string[] ProtectedRoots =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
    ];

    private static readonly HashSet<string> AlwaysExcludedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppData",
        "$Recycle.Bin",
        "System Volume Information",
        "node_modules",
        ".git",
        ".vs"
    };

    private static readonly HashSet<string> HiddenDevFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "venv",
        "__pycache__"
    };

    public static async Task<ScanResult> ScanAsync(
        IEnumerable<string> roots,
        ScanOptions options,
        IProgress<ScanProgress>? progress,
        CancellationToken token)
    {
        await Task.Yield();

        var errors = new ConcurrentQueue<string>();
        var seenDirectories = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var dirQueue = new ConcurrentQueue<string>();

        var canonicalRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawRoot in roots)
        {
            try
            {
                string full = Path.GetFullPath(rawRoot).TrimEnd(Path.DirectorySeparatorChar);
                if (IsDriveRoot(full))
                {
                    var triageDirs = GetDriveRootTriageDirs(full);
                    foreach (var td in triageDirs)
                    {
                        if (seenDirectories.TryAdd(td, 0))
                        {
                            canonicalRoots.Add(td);
                            dirQueue.Enqueue(td);
                        }
                    }
                }
                else if (!IsProtectedRoot(full) && seenDirectories.TryAdd(full, 0))
                {
                    canonicalRoots.Add(full);
                    dirQueue.Enqueue(full);
                }
            }
            catch (Exception ex)
            {
                errors.Enqueue($"{rawRoot}: {ex.Message}");
            }
        }

        if (dirQueue.IsEmpty)
        {
            return new ScanResult([], [], [.. errors], 0, 0);
        }

        // 1. Parallel Batched Directory Traversal
        var fileBags = new ConcurrentBag<List<FileEntry>>();
        var devCachesBag = new ConcurrentBag<DevCacheEntry>();
        int pendingDirs = dirQueue.Count;
        using var semaphore = new SemaphoreSlim(pendingDirs);
        int workerCount = Math.Clamp(Environment.ProcessorCount, 4, 8);

        long totalFiles = 0;
        long totalBytes = 0;
        long lastReportTick = Environment.TickCount64;

        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        var workers = Enumerable.Range(0, workerCount).Select(_ => Task.Run(async () =>
        {
            var localFiles = new List<FileEntry>(4096);
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await semaphore.WaitAsync(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (!dirQueue.TryDequeue(out string? canonical))
                {
                    break;
                }

                long dirFiles = 0;
                long dirBytes = 0;
                string? samplePath = null;

                try
                {
                    var dirInfo = new DirectoryInfo(canonical);
                    if (dirInfo.Exists)
                    {
                        foreach (var fsi in dirInfo.EnumerateFileSystemInfos("*", enumerationOptions))
                        {
                            token.ThrowIfCancellationRequested();
                            try
                            {
                                if (fsi.Attributes.HasFlag(FileAttributes.Directory))
                                {
                                    string childPath = fsi.FullName.TrimEnd(Path.DirectorySeparatorChar);

                                    // Intercept dev caches & project packages (node_modules, venvs, target, bin/obj)
                                    string parentDir = Path.GetDirectoryName(childPath) ?? "";
                                    if (!IsProtectedRoot(childPath) && IsDevCacheFolder(fsi.Name, parentDir, out string cacheType))
                                    {
                                        long cacheBytes = FastGetDirectorySize(childPath);
                                        string projName = Path.GetFileName(parentDir);
                                        if (string.IsNullOrWhiteSpace(projName)) projName = fsi.Name;
                                        var activity = GetProjectActivity(childPath, fsi.LastWriteTimeUtc);

                                        devCachesBag.Add(new DevCacheEntry
                                        {
                                            Path = childPath,
                                            ProjectName = projName,
                                            CacheType = cacheType,
                                            Size = cacheBytes,
                                            LastModifiedUtc = fsi.LastWriteTimeUtc,
                                            ActivityStatus = activity.Status,
                                            DaysUntouched = activity.DaysUntouched,
                                            RiskTier = "SAFE_REGENERATABLE",
                                            RebuildCommand = GetRebuildCommand(childPath, cacheType)
                                        });
                                        continue;
                                    }

                                    if (!ShouldSkipDirectory(childPath, fsi.Name, canonicalRoots, options.IncludeHiddenCaches)
                                        && seenDirectories.TryAdd(childPath, 0))
                                    {
                                        Interlocked.Increment(ref pendingDirs);
                                        dirQueue.Enqueue(childPath);
                                        semaphore.Release();
                                    }
                                }
                                else if (fsi is FileInfo fileInfo)
                                {
                                    if (IsSystemNoiseFile(fileInfo.Name)) continue;
                                    long size = fileInfo.Length;
                                    localFiles.Add(new FileEntry
                                    {
                                        Path = fileInfo.FullName,
                                        Name = fileInfo.Name,
                                        Size = size,
                                        LastAccessUtc = fileInfo.LastAccessTimeUtc,
                                        LastWriteUtc = fileInfo.LastWriteTimeUtc
                                    });
                                    dirFiles++;
                                    dirBytes += size;
                                    samplePath = fileInfo.FullName;
                                }
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
                            {
                                errors.Enqueue($"{fsi.FullName}: {ex.Message}");
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    errors.Enqueue($"{canonical}: {ex.Message}");
                }
                finally
                {
                    if (dirFiles > 0)
                    {
                        long countSnap = Interlocked.Add(ref totalFiles, dirFiles);
                        long bytesSnap = Interlocked.Add(ref totalBytes, dirBytes);
                        long now = Environment.TickCount64;
                        long prev = Volatile.Read(ref lastReportTick);
                        if (now - prev >= 80 && Interlocked.CompareExchange(ref lastReportTick, now, prev) == prev)
                        {
                            progress?.Report(new ScanProgress(countSnap, bytesSnap, samplePath ?? canonical, "Discovering files"));
                        }
                    }

                    if (Interlocked.Decrement(ref pendingDirs) == 0)
                    {
                        semaphore.Release(workerCount);
                    }
                }
            }

            if (localFiles.Count > 0)
            {
                fileBags.Add(localFiles);
            }
        })).ToArray();

        await Task.WhenAll(workers);
        token.ThrowIfCancellationRequested();

        var files = new List<FileEntry>((int)Math.Min(totalFiles, int.MaxValue));
        foreach (var bag in fileBags)
        {
            files.AddRange(bag);
        }

        // 2. High-Speed Hybrid Duplicate Detection
        progress?.Report(new ScanProgress(totalFiles, totalBytes, "Grouping identical file sizes…", "Analyzing candidates"));

        long minDupSize = Math.Max(1L, options.MinDuplicateBytes);
        var candidates = files.Where(f => f.Size >= minDupSize)
                              .GroupBy(f => f.Size)
                              .Where(g => g.Count() > 1)
                              .SelectMany(g => g)
                              .ToList();

        int totalCandidates = candidates.Count;
        if (totalCandidates > 0)
        {
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount,
                CancellationToken = token
            };

            // Stage A: Fast 1 KB Prefix Check (Sequential sector read, zero seek)
            long prefixProcessed = 0;
            await Parallel.ForEachAsync(candidates, parallelOptions, async (file, ct) =>
            {
                try
                {
                    byte[] buf = new byte[1024];
                    await using var fs = new FileStream(file.Path, new FileStreamOptions
                    {
                        Mode = FileMode.Open,
                        Access = FileAccess.Read,
                        Share = FileShare.ReadWrite | FileShare.Delete,
                        BufferSize = 1024,
                        Options = FileOptions.SequentialScan
                    });

                    if (fs.Length != file.Size) return;
                    int read = await fs.ReadAtLeastAsync(buf, 1024, throwOnEndOfStream: false, ct);
                    file.QuickSig = Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, read)));
                    if (file.Size <= 1024)
                    {
                        file.Hash = file.QuickSig;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    errors.Enqueue($"Prefix check skipped: {file.Path}: {ex.Message}");
                }

                long processed = Interlocked.Increment(ref prefixProcessed);
                long now = Environment.TickCount64;
                long prev = Volatile.Read(ref lastReportTick);
                if (now - prev >= 80 && Interlocked.CompareExchange(ref lastReportTick, now, prev) == prev)
                {
                    progress?.Report(new ScanProgress(totalFiles, totalBytes, $"Quick signature check ({processed:N0}/{totalCandidates:N0})", "Signature check"));
                }
            });

            // Stage B: Full SHA-256 (<= 16 MB or Strict Mode) or 8-Point Distributed SHA-256 (> 16 MB in Fast Mode)
            var needsVerify = candidates.Where(f => f.QuickSig is not null && f.Size > 1024)
                                        .GroupBy(f => (f.Size, f.QuickSig!))
                                        .Where(g => g.Count() > 1)
                                        .SelectMany(g => g)
                                        .ToList();

            if (needsVerify.Count > 0)
            {
                long verifyProcessed = 0;
                int totalVerify = needsVerify.Count;

                await Parallel.ForEachAsync(needsVerify, parallelOptions, async (file, ct) =>
                {
                    try
                    {
                        bool useSampledHash = options.FastLargeFileSampling && file.Size > LargeFileFullHashThreshold;
                        await using var fs = new FileStream(file.Path, new FileStreamOptions
                        {
                            Mode = FileMode.Open,
                            Access = FileAccess.Read,
                            Share = FileShare.ReadWrite | FileShare.Delete,
                            BufferSize = useSampledHash ? 64 * 1024 : 128 * 1024,
                            Options = useSampledHash ? FileOptions.RandomAccess : FileOptions.SequentialScan
                        });

                        if (fs.Length != file.Size) return;
                        if (!useSampledHash)
                        {
                            file.Hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
                        }
                        else
                        {
                            const int chunk = 64 * 1024;
                            const int samples = 8;
                            byte[] buf = new byte[chunk * samples];
                            long step = (file.Size - chunk) / (samples - 1);
                            int offset = 0;

                            for (int k = 0; k < samples; k++)
                            {
                                fs.Seek(k == samples - 1 ? file.Size - chunk : k * step, SeekOrigin.Begin);
                                int read = await fs.ReadAtLeastAsync(buf.AsMemory(offset, chunk), chunk, throwOnEndOfStream: false, ct);
                                offset += read;
                            }

                            file.Hash = Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, offset)));
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        errors.Enqueue($"Verification skipped: {file.Path}: {ex.Message}");
                    }

                    long processed = Interlocked.Increment(ref verifyProcessed);
                    long now = Environment.TickCount64;
                    long prev = Volatile.Read(ref lastReportTick);
                    if (now - prev >= 80 && Interlocked.CompareExchange(ref lastReportTick, now, prev) == prev)
                    {
                        progress?.Report(new ScanProgress(totalFiles, totalBytes, $"Verifying duplicates: {file.Name} ({processed:N0}/{totalVerify:N0})", "Verifying duplicates"));
                    }
                });
            }
        }

        // 3. Duplicate Grouping, Safety Scoring & Reclaimable Space Calculation
        long reclaimableBytes = AssignDuplicateGroups(files);
        EvaluateFileSafety(files);

        var sortedCaches = devCachesBag
            .OrderBy(c => c.ActivityStatus == "ABANDONED" ? 0 : (c.ActivityStatus == "DORMANT" ? 1 : 2))
            .ThenByDescending(c => c.Size)
            .ToList();

        progress?.Report(new ScanProgress(totalFiles, totalBytes, "Ready", "Complete"));
        return new ScanResult(files, sortedCaches, [.. errors], totalBytes, reclaimableBytes);
    }

    public static bool IsSystemNoiseFile(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return true;
        return fileName.StartsWith("ntuser.dat", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("usrclass.dat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "desktop.ini", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "thumbs.db", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, ".DS_Store", StringComparison.OrdinalIgnoreCase);
    }

    public static void EvaluateFileSafety(IReadOnlyList<FileEntry> files)
    {
        var dirCache = new Dictionary<string, (string Status, int Days, bool InProject)>(StringComparer.OrdinalIgnoreCase);

        (string Status, int Days, bool InProject) GetDirContext(string filePath, DateTime fallbackUtc)
        {
            string dir = Path.GetDirectoryName(filePath) ?? "";
            if (!string.IsNullOrEmpty(dir) && dirCache.TryGetValue(dir, out var cached))
            {
                return cached;
            }
            var info = GetProjectActivityInternal(filePath, fallbackUtc);
            var val = (info.Status, info.DaysUntouched, info.InProject);
            if (!string.IsNullOrEmpty(dir)) dirCache[dir] = val;
            return val;
        }

        // Identify newest kept copy per duplicate group
        var keptDuplicatePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var grp in files.Where(f => f.DuplicateGroupCount > 1).GroupBy(f => f.DuplicateGroupId))
        {
            var newest = grp.OrderByDescending(f => f.LastWriteUtc).FirstOrDefault();
            if (newest is not null) keptDuplicatePaths.Add(newest.Path);
        }

        var nowUtc = DateTime.UtcNow;
        var installerCutoff = nowUtc.AddDays(-30);

        foreach (var f in files)
        {
            var ctx = GetDirContext(f.Path, f.LastWriteUtc);
            bool inActiveProject = ctx.InProject && ctx.Status == "ACTIVE";
            f.ActivityStatus = ctx.InProject ? ctx.Status : "";

            int idleDays = Math.Max(0, (int)(nowUtc - f.LastTouchUtc).TotalDays);

            if (f.DuplicateGroupCount > 1)
            {
                if (keptDuplicatePaths.Contains(f.Path))
                {
                    f.SafetyVerdict = "KEEP";
                    f.SafetyReason = "Newest copy in duplicate group — recommended to keep.";
                }
                else if (inActiveProject)
                {
                    f.SafetyVerdict = "CAUTION";
                    f.SafetyReason = $"Duplicate inside an ACTIVE project (edited {ctx.Days}d ago). Review before recycling.";
                }
                else
                {
                    f.SafetyVerdict = "SAFE";
                    f.SafetyReason = "Redundant duplicate copy — newest original is preserved.";
                }
                continue;
            }

            if (inActiveProject)
            {
                f.SafetyVerdict = "CAUTION";
                f.SafetyReason = $"Inside an ACTIVE project (edited {ctx.Days}d ago). Keep unless unused.";
                continue;
            }

            string ext = f.ExtensionText;
            bool isInstaller = ext == "MSI" ||
                (ext == "EXE" && (f.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                                  f.Name.Contains("installer", StringComparison.OrdinalIgnoreCase) ||
                                  f.Name.Contains("install", StringComparison.OrdinalIgnoreCase)));
            bool isCrashDump = ext == "DMP" || (ext == "LOG" && f.Size > 20 * 1024 * 1024);

            if ((isInstaller || isCrashDump) && f.LastTouchUtc <= installerCutoff)
            {
                f.SafetyVerdict = "SAFE";
                f.SafetyReason = isInstaller
                    ? $"Obsolete installer untouched for {idleDays:N0} days — safe to recycle."
                    : $"Old crash dump or large log untouched for {idleDays:N0} days.";
                continue;
            }

            f.SafetyVerdict = "REVIEW";
            if (ctx.InProject && ctx.Status == "ABANDONED")
            {
                f.SafetyReason = $"Inside an ABANDONED project ({ctx.Days:N0}d idle). Review before recycling.";
            }
            else if (idleDays >= 90)
            {
                f.SafetyReason = $"Untouched for {idleDays:N0} days. Verify you no longer need it.";
            }
            else if (f.Size >= 100L * 1024 * 1024)
            {
                f.SafetyReason = $"Large file ({f.SizeText}). Confirm before moving to Recycle Bin.";
            }
            else
            {
                f.SafetyReason = "Personal or general file. Review before moving to Recycle Bin.";
            }
        }
    }

    public static List<FileEntry> IdentifySafeJunk(IReadOnlyList<FileEntry> files)
    {
        if (files.Count > 0 && files.All(f => f.SafetyVerdict == "REVIEW" && f.SafetyReason == "Review before moving to Recycle Bin."))
        {
            EvaluateFileSafety(files);
        }
        return files.Where(f => f.SafetyVerdict == "SAFE").ToList();
    }

    public static bool IsDevCacheFolder(string folderName, string parentDir, out string cacheType)
    {
        if (string.Equals(folderName, "node_modules", StringComparison.OrdinalIgnoreCase))
        {
            cacheType = "node_modules";
            return true;
        }
        if ((string.Equals(folderName, ".next", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(folderName, ".nuxt", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(folderName, ".turbo", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(folderName, ".svelte-kit", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(folderName, ".parcel-cache", StringComparison.OrdinalIgnoreCase)) &&
            ParentHasAnyFile(parentDir, "package.json", "next.config.*"))
        {
            cacheType = folderName.ToLowerInvariant();
            return true;
        }
        if (string.Equals(folderName, "venv", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(folderName, ".venv", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(folderName, "__pycache__", StringComparison.OrdinalIgnoreCase))
        {
            cacheType = "Python venv";
            return true;
        }
        if (string.Equals(folderName, "target", StringComparison.OrdinalIgnoreCase) &&
            ParentHasAnyFile(parentDir, "Cargo.toml", "pom.xml"))
        {
            cacheType = "Rust target";
            return true;
        }
        if ((string.Equals(folderName, "bin", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(folderName, "obj", StringComparison.OrdinalIgnoreCase)) &&
            ParentHasAnyFile(parentDir, "*.csproj", "*.fsproj", "*.vbproj", "*.sln"))
        {
            cacheType = ".NET bin/obj";
            return true;
        }
        if (string.Equals(folderName, ".gradle", StringComparison.OrdinalIgnoreCase))
        {
            cacheType = "Gradle";
            return true;
        }

        cacheType = "";
        return false;
    }

    private static bool ParentHasAnyFile(string parentDir, params string[] patterns)
    {
        if (string.IsNullOrWhiteSpace(parentDir) || !Directory.Exists(parentDir)) return false;
        try
        {
            foreach (var pattern in patterns)
            {
                if (Directory.EnumerateFiles(parentDir, pattern, SearchOption.TopDirectoryOnly).Any())
                    return true;
            }
        }
        catch { }
        return false;
    }

    public static long FastGetDirectorySize(string path)
    {
        long size = 0;
        try
        {
            var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var fi in new DirectoryInfo(path).EnumerateFiles("*", opt))
            {
                size += fi.Length;
            }
        }
        catch { }
        return size;
    }

    public static long AssignDuplicateGroups(IEnumerable<FileEntry> files)
    {
        int groupId = 1;
        long reclaimableBytes = 0;
        var all = files as IList<FileEntry> ?? files.ToList();

        foreach (var f in all)
        {
            f.DuplicateGroupId = 0;
            f.DuplicateGroupCount = 0;
        }

        foreach (var group in all.Where(f => f.Hash is not null).GroupBy(f => (f.Size, f.Hash!)).Where(g => g.Count() > 1))
        {
            int groupCount = group.Count();
            reclaimableBytes += (groupCount - 1) * group.Key.Size;

            foreach (var copy in group)
            {
                copy.DuplicateGroupId = groupId;
                copy.DuplicateGroupCount = groupCount;
            }
            groupId++;
        }

        return reclaimableBytes;
    }

    private static bool ShouldSkipDirectory(string canonicalPath, string folderName, ISet<string> canonicalRoots, bool includeHiddenCaches)
    {
        if (IsProtectedRoot(canonicalPath)) return true;
        if (canonicalRoots.Contains(canonicalPath)) return false;
        if (AlwaysExcludedFolders.Contains(folderName)) return true;
        if (!includeHiddenCaches && (folderName.StartsWith('.') || HiddenDevFolders.Contains(folderName))) return true;
        return false;
    }

    public static bool IsProtectedPath(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        }
        catch
        {
            return true;
        }

        return ProtectedRoots.Where(p => !string.IsNullOrWhiteSpace(p)).Any(root =>
        {
            string protectedPath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(protectedPath, StringComparison.OrdinalIgnoreCase);
        });
    }

    public static bool IsProtectedRoot(string path)
    {
        return ProtectedRoots.Where(p => !string.IsNullOrWhiteSpace(p)).Any(root =>
            string.Equals(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), path, StringComparison.OrdinalIgnoreCase));
    }

    public static (string Status, int DaysUntouched, string ProjectRoot) GetProjectActivity(string targetPath, DateTime fallbackLastWriteUtc)
    {
        var info = GetProjectActivityInternal(targetPath, fallbackLastWriteUtc);
        return (info.Status, info.DaysUntouched, info.ProjectRoot);
    }

    private static (string Status, int DaysUntouched, string ProjectRoot, bool InProject) GetProjectActivityInternal(string targetPath, DateTime fallbackLastWriteUtc)
    {
        string? dir = Directory.Exists(targetPath)
            ? Path.GetDirectoryName(targetPath.TrimEnd(Path.DirectorySeparatorChar)) ?? targetPath
            : Path.GetDirectoryName(targetPath);

        string projectRoot = dir ?? "";
        DateTime lastTouchUtc = fallbackLastWriteUtc;
        bool inProject = false;

        try
        {
            string? current = dir;
            for (int depth = 0; depth < 4 && !string.IsNullOrWhiteSpace(current); depth++)
            {
                if (IsProtectedRoot(current)) break;

                string gitDir = Path.Combine(current, ".git");
                if (Directory.Exists(gitDir))
                {
                    inProject = true;
                    projectRoot = current;
                    string gitHeadLog = Path.Combine(gitDir, "logs", "HEAD");
                    string gitIndex = Path.Combine(gitDir, "index");
                    if (File.Exists(gitHeadLog))
                        lastTouchUtc = File.GetLastWriteTimeUtc(gitHeadLog);
                    else if (File.Exists(gitIndex))
                        lastTouchUtc = File.GetLastWriteTimeUtc(gitIndex);
                    else
                        lastTouchUtc = Directory.GetLastWriteTimeUtc(current);
                    break;
                }

                bool hasProjectMarker = File.Exists(Path.Combine(current, "package.json"))
                    || File.Exists(Path.Combine(current, "Cargo.toml"))
                    || File.Exists(Path.Combine(current, "pyproject.toml"))
                    || Directory.EnumerateFiles(current, "*.csproj", SearchOption.TopDirectoryOnly).Any();
                if (hasProjectMarker)
                {
                    inProject = true;
                    projectRoot = current;
                    lastTouchUtc = Directory.GetLastWriteTimeUtc(current);
                    break;
                }

                current = Path.GetDirectoryName(current);
            }
        }
        catch { }

        int daysUntouched = Math.Max(0, (int)(DateTime.UtcNow - lastTouchUtc).TotalDays);
        string status = daysUntouched switch
        {
            <= 14 => "ACTIVE",
            <= 90 => "DORMANT",
            _ => "ABANDONED"
        };

        return (status, daysUntouched, projectRoot, inProject);
    }

    public static bool IsDriveRoot(string path)
    {
        try
        {
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            string root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar) ?? "";
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static List<string> GetDriveRootTriageDirs(string driveRoot)
    {
        var dirs = new List<string>();
        string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (userHome.StartsWith(driveRoot, StringComparison.OrdinalIgnoreCase))
        {
            string[] hubs = ["Downloads", "Desktop", "Documents", "Videos", "Pictures", "Projects", "source"];
            foreach (var h in hubs)
            {
                string p = Path.Combine(userHome, h);
                if (Directory.Exists(p)) dirs.Add(p);
            }
        }
        return dirs;
    }

    public static (int DeletedFiles, int DeletedFolders, long ReclaimedBytes, int SkippedCount, List<FileEntry> Samples) CleanTempFiles(
        int olderThanHours = 48,
        bool dryRun = false)
    {
        string tempDir = Path.GetTempPath();
        DateTime cutoffUtc = DateTime.UtcNow.AddHours(-Math.Max(1, olderThanHours));
        int deletedFiles = 0;
        int deletedDirs = 0;
        long reclaimedBytes = 0;
        int skippedCount = 0;
        var samples = new List<FileEntry>();

        if (!Directory.Exists(tempDir))
        {
            return (0, 0, 0, 0, samples);
        }

        void ProcessDir(string dir)
        {
            try
            {
                var dirInfo = new DirectoryInfo(dir);
                foreach (var file in dirInfo.EnumerateFiles())
                {
                    try
                    {
                        if (file.LastWriteTimeUtc < cutoffUtc)
                        {
                            long sz = file.Length;
                            if (dryRun)
                            {
                                if (samples.Count < 50)
                                {
                                    samples.Add(new FileEntry
                                    {
                                        Path = file.FullName,
                                        Name = file.Name,
                                        Size = sz,
                                        LastAccessUtc = file.LastAccessTimeUtc,
                                        LastWriteUtc = file.LastWriteTimeUtc,
                                        SafetyVerdict = "SAFE",
                                        SafetyReason = "Stale temporary scratchpad (>48h old)"
                                    });
                                }
                            }
                            else
                            {
                                file.Delete();
                            }
                            deletedFiles++;
                            reclaimedBytes += sz;
                        }
                        else
                        {
                            skippedCount++;
                        }
                    }
                    catch
                    {
                        skippedCount++;
                    }
                }

                foreach (var sub in dirInfo.EnumerateDirectories())
                {
                    try
                    {
                        ProcessDir(sub.FullName);
                        if (sub.LastWriteTimeUtc < cutoffUtc)
                        {
                            if (!dryRun)
                            {
                                sub.Delete(false);
                            }
                            deletedDirs++;
                        }
                    }
                    catch
                    {
                        // Subdirectory not empty or locked
                    }
                }
            }
            catch
            {
                skippedCount++;
            }
        }

        ProcessDir(tempDir);
        return (deletedFiles, deletedDirs, reclaimedBytes, skippedCount, samples);
    }

    public static string GetRebuildCommand(string cachePath, string cacheType)
    {
        try
        {
            string? parentDir = Path.GetDirectoryName(cachePath);
            if (string.IsNullOrWhiteSpace(parentDir)) return "Re-created automatically on next build";

            string lower = (cacheType ?? "").ToLowerInvariant();
            if (lower is "node_modules" or ".next" or ".nuxt" or ".turbo" or ".svelte-kit" or ".parcel-cache")
            {
                if (File.Exists(Path.Combine(parentDir, "pnpm-lock.yaml"))) return lower == "node_modules" ? "pnpm install" : "pnpm build";
                if (File.Exists(Path.Combine(parentDir, "bun.lock")) || File.Exists(Path.Combine(parentDir, "bun.lockb"))) return lower == "node_modules" ? "bun install" : "bun run build";
                if (File.Exists(Path.Combine(parentDir, "yarn.lock"))) return lower == "node_modules" ? "yarn install" : "yarn build";
                return lower == "node_modules" ? "npm install" : "npm run build";
            }
            if (lower == "python venv")
            {
                if (File.Exists(Path.Combine(parentDir, "uv.lock"))) return "uv sync";
                if (File.Exists(Path.Combine(parentDir, "poetry.lock"))) return "poetry install";
                if (File.Exists(Path.Combine(parentDir, "requirements.txt"))) return "pip install -r requirements.txt";
                return "python -m venv .venv";
            }
            if (lower == "rust target")
                return File.Exists(Path.Combine(parentDir, "pom.xml")) ? "mvn compile" : "cargo build";
            if (lower == ".net bin/obj") return "dotnet restore && dotnet build";
            if (lower == "gradle") return "./gradlew build";
        }
        catch { }
        return "Re-created automatically on next build";
    }

    public static List<(string Name, string Path, long Size, DateTime LastModifiedUtc)> GetDiskUsage(string rootPath, int limit = 15)
    {
        var results = new List<(string Name, string Path, long Size, DateTime LastModifiedUtc)>();
        if (!Directory.Exists(rootPath)) return results;

        var dirs = new List<DirectoryInfo>();
        try
        {
            foreach (var di in new DirectoryInfo(rootPath).EnumerateDirectories())
            {
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (IsProtectedRoot(di.FullName) || AlwaysExcludedFolders.Contains(di.Name)) continue;
                dirs.Add(di);
            }
        }
        catch { }

        var bag = new ConcurrentBag<(string Name, string Path, long Size, DateTime LastModifiedUtc)>();
        Parallel.ForEach(dirs, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8) }, di =>
        {
            long sz = FastGetDirectorySize(di.FullName);
            bag.Add((di.Name, di.FullName, sz, di.LastWriteTimeUtc));
        });

        return bag.OrderByDescending(x => x.Size).Take(Math.Clamp(limit, 1, 50)).ToList();
    }

    public static List<DevCacheEntry> GetGlobalDevCaches()
    {
        var results = new List<DevCacheEntry>();
        string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var globalTargets = new (string Type, string Path, string Status, string RiskTier, string RebuildCmd)[]
        {
            // Package manager stores
            ("Gradle Cache", Path.Combine(userHome, ".gradle", "caches"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "Re-downloaded automatically by Gradle"),
            ("NuGet Packages", Path.Combine(userHome, ".nuget", "packages"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "dotnet restore"),
            ("npm Cache", Path.Combine(localAppData, "npm-cache"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "npm cache clean --force"),
            ("pnpm Store", Path.Combine(localAppData, "pnpm", "store"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "pnpm store prune"),
            ("Bun Cache", Path.Combine(userHome, ".bun", "install", "cache"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "bun pm cache rm"),
            ("Yarn Cache", Path.Combine(localAppData, "Yarn", "Cache"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "yarn cache clean"),
            ("pip Cache", Path.Combine(localAppData, "pip", "cache"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "pip cache purge"),
            ("uv Cache", Path.Combine(localAppData, "uv", "cache"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "uv cache clean"),
            ("Cargo Cache", Path.Combine(userHome, ".cargo", "registry", "cache"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "Re-downloaded on cargo build"),
            ("Go Module Cache", Path.Combine(userHome, "go", "pkg", "mod", "cache"), "GLOBAL_STORE", "SAFE_REGENERATABLE", "go clean -modcache"),

            // Local AI / LLM & ML model stores (slow to re-download)
            ("Ollama Local Models", Path.Combine(userHome, ".ollama", "models"), "AI_MODEL_STORE", "CAUTION_SLOW_REDOWNLOAD", "ollama rm <model>"),
            ("Hugging Face Cache", Path.Combine(userHome, ".cache", "huggingface"), "AI_MODEL_STORE", "CAUTION_SLOW_REDOWNLOAD", "Re-downloaded on next model run"),
            ("LM Studio Models", Path.Combine(userHome, ".lmstudio", "models"), "AI_MODEL_STORE", "CAUTION_SLOW_REDOWNLOAD", "Remove unused GGUF models in LM Studio"),
            ("PyTorch Hub Cache", Path.Combine(userHome, ".cache", "torch"), "AI_MODEL_STORE", "CAUTION_SLOW_REDOWNLOAD", "Re-downloaded on next PyTorch run"),
            ("Keras Model Cache", Path.Combine(userHome, ".keras", "models"), "AI_MODEL_STORE", "CAUTION_SLOW_REDOWNLOAD", "Re-downloaded on next Keras run")
        };

        foreach (var (type, p, status, riskTier, rebuildCmd) in globalTargets)
        {
            if (Directory.Exists(p))
            {
                try
                {
                    long sz = FastGetDirectorySize(p);
                    if (sz > 10L * 1024 * 1024)
                    {
                        var di = new DirectoryInfo(p);
                        int daysUntouched = Math.Max(0, (int)(DateTime.UtcNow - di.LastWriteTimeUtc).TotalDays);
                        results.Add(new DevCacheEntry
                        {
                            Path = p,
                            ProjectName = status == "AI_MODEL_STORE" ? "Local AI / ML Models" : "Global Environment",
                            CacheType = type,
                            Size = sz,
                            LastModifiedUtc = di.LastWriteTimeUtc,
                            ActivityStatus = status,
                            DaysUntouched = daysUntouched,
                            RiskTier = riskTier,
                            RebuildCommand = rebuildCmd
                        });
                    }
                }
                catch { }
            }
        }

        // Docker / WSL2 VHDX detection (inspect-only, never auto-recycle)
        var vhdxTargets = new (string Type, string Path)[]
        {
            ("Docker Desktop VHDX", Path.Combine(localAppData, "Docker", "wsl", "disk", "docker_data.vhdx")),
            ("Docker WSL Data VHDX", Path.Combine(localAppData, "Docker", "wsl", "data", "ext4.vhdx"))
        };
        foreach (var (type, p) in vhdxTargets)
        {
            if (File.Exists(p))
            {
                try
                {
                    var fi = new FileInfo(p);
                    if (fi.Length > 100L * 1024 * 1024)
                    {
                        results.Add(new DevCacheEntry
                        {
                            Path = p,
                            ProjectName = "Docker / WSL2 Virtual Disk",
                            CacheType = type,
                            Size = fi.Length,
                            LastModifiedUtc = fi.LastWriteTimeUtc,
                            ActivityStatus = "VIRTUAL_DISK",
                            DaysUntouched = Math.Max(0, (int)(DateTime.UtcNow - fi.LastWriteTimeUtc).TotalDays),
                            RiskTier = "CAUTION_VIRTUAL_DISK",
                            RebuildCommand = "docker system prune -a && wsl --shutdown"
                        });
                    }
                }
                catch { }
            }
        }

        return results;
    }

    public static string GetHistoryFilePath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vacumify", "history.json");

    public static string? RecordCleanupHistory(string action, int itemCount, long bytesReclaimed, IReadOnlyList<string> paths)
    {
        try
        {
            string historyFile = GetHistoryFilePath();
            Directory.CreateDirectory(Path.GetDirectoryName(historyFile)!);

            JsonObject data = new()
            {
                ["totalLifetimeBytes"] = 0L,
                ["totalLifetimeItems"] = 0,
                ["entries"] = new JsonArray()
            };

            if (File.Exists(historyFile))
            {
                try
                {
                    var parsed = JsonNode.Parse(File.ReadAllText(historyFile))?.AsObject();
                    if (parsed is not null && parsed["entries"] is JsonArray) data = parsed;
                }
                catch { }
            }

            string batchId = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            var entry = new JsonObject
            {
                ["batchId"] = batchId,
                ["timestamp"] = DateTime.UtcNow.ToString("O"),
                ["action"] = action,
                ["itemCount"] = itemCount,
                ["bytesReclaimed"] = bytesReclaimed,
                ["bytesFormatted"] = FileEntry.FormatBytes(bytesReclaimed),
                ["restored"] = false,
                ["paths"] = new JsonArray(paths.Take(100).Select(p => (JsonNode)p).ToArray())
            };

            long prevBytes = data["totalLifetimeBytes"]?.GetValue<long>() ?? 0L;
            int prevItems = data["totalLifetimeItems"]?.GetValue<int>() ?? 0;
            data["totalLifetimeBytes"] = prevBytes + bytesReclaimed;
            data["totalLifetimeItems"] = prevItems + itemCount;

            var entries = data["entries"]!.AsArray();
            entries.Insert(0, entry);
            while (entries.Count > 50) entries.RemoveAt(entries.Count - 1);

            File.WriteAllText(historyFile, data.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return batchId;
        }
        catch
        {
            return null;
        }
    }

    public static (string BatchId, int ItemCount, string BytesFormatted, List<string> Paths)? GetLastRestorableBatch()
    {
        try
        {
            string historyFile = GetHistoryFilePath();
            if (!File.Exists(historyFile)) return null;
            var node = JsonNode.Parse(File.ReadAllText(historyFile))?.AsObject();
            if (node?["entries"] is not JsonArray entries) return null;

            foreach (var item in entries)
            {
                if (item is not JsonObject obj) continue;
                string action = obj["action"]?.GetValue<string>() ?? "";
                bool restored = obj["restored"]?.GetValue<bool>() ?? false;
                if (!string.Equals(action, "recycle", StringComparison.OrdinalIgnoreCase) || restored) continue;
                var paths = obj["paths"]?.AsArray().Select(n => n?.GetValue<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList() ?? [];
                if (paths.Count == 0) continue;

                string batchId = obj["batchId"]?.GetValue<string>() ?? "";
                int count = obj["itemCount"]?.GetValue<int>() ?? paths.Count;
                string bytesFmt = obj["bytesFormatted"]?.GetValue<string>() ?? FileEntry.FormatBytes(obj["bytesReclaimed"]?.GetValue<long>() ?? 0);
                return (batchId, count, bytesFmt, paths);
            }
        }
        catch { }
        return null;
    }

    public sealed record UndoResult(
        bool Ok,
        bool DryRun,
        string? BatchId,
        int RestoredCount,
        int AlreadyExistsCount,
        int FailedCount,
        List<string> RestoredPaths,
        List<string> FailedPaths,
        string? Error = null
    );

    public static UndoResult UndoLastCleanup(string? batchId = null, bool dryRun = false)
    {
        string historyFile = GetHistoryFilePath();
        if (!File.Exists(historyFile))
            return new UndoResult(false, dryRun, null, 0, 0, 0, [], [], "No cleanup history found yet.");

        JsonObject? data;
        try
        {
            data = JsonNode.Parse(File.ReadAllText(historyFile))?.AsObject();
        }
        catch
        {
            return new UndoResult(false, dryRun, null, 0, 0, 0, [], [], "Could not read cleanup history file.");
        }

        if (data?["entries"] is not JsonArray entries)
            return new UndoResult(false, dryRun, null, 0, 0, 0, [], [], "No recycle batches found.");

        JsonObject? target = null;
        foreach (var node in entries)
        {
            if (node is not JsonObject obj) continue;
            string action = obj["action"]?.GetValue<string>() ?? "";
            if (!string.Equals(action, "recycle", StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(batchId))
            {
                if (string.Equals(obj["batchId"]?.GetValue<string>(), batchId, StringComparison.OrdinalIgnoreCase))
                {
                    target = obj;
                    break;
                }
            }
            else if (!(obj["restored"]?.GetValue<bool>() ?? false))
            {
                target = obj;
                break;
            }
        }

        if (target is null)
            return new UndoResult(false, dryRun, batchId, 0, 0, 0, [], [], "No un-restored recycle batch found in cleanup history.");

        string? resolvedBatchId = target["batchId"]?.GetValue<string>();
        var targetPaths = target["paths"]?.AsArray()
            .Select(n => n?.GetValue<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .ToList() ?? [];

        if (dryRun)
            return new UndoResult(true, true, resolvedBatchId, targetPaths.Count, 0, 0, targetPaths, []);

        const string psScript = """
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
    if ($leaf -match '^\$R') {
      $iPath = Join-Path (Split-Path -Path $rPath -Parent) ($leaf -replace '^\$R', '$I')
      if (Test-Path -LiteralPath $iPath) {
        Remove-Item -LiteralPath $iPath -Force -ErrorAction SilentlyContinue
      }
    }
    Write-Output "OK:$orig"
  } catch {
    Write-Output "ERR:$orig"
  }
}
""";

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
        var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -EncodedCommand {encoded}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.Environment["VACUMIFY_UNDO_JSON"] = JsonSerializer.Serialize(targetPaths);

        var okSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existsSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var proc = Process.Start(psi);
            if (proc is not null)
            {
                string stdout = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(30000);
                foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.StartsWith("OK:", StringComparison.Ordinal)) okSet.Add(line[3..].Trim());
                    else if (line.StartsWith("EXISTS:", StringComparison.Ordinal)) existsSet.Add(line[7..].Trim());
                }
            }
        }
        catch { }

        var restored = new List<string>();
        var exists = new List<string>();
        var failed = new List<string>();
        foreach (var p in targetPaths)
        {
            if (okSet.Contains(p)) restored.Add(p);
            else if (existsSet.Contains(p)) exists.Add(p);
            else failed.Add(p);
        }

        if (restored.Count > 0 && failed.Count == 0)
        {
            target["restored"] = true;
            target["restoredAt"] = DateTime.UtcNow.ToString("O");
            try
            {
                File.WriteAllText(historyFile, data.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        return new UndoResult(
            Ok: restored.Count > 0 || (exists.Count > 0 && failed.Count == 0),
            DryRun: false,
            BatchId: resolvedBatchId,
            RestoredCount: restored.Count,
            AlreadyExistsCount: exists.Count,
            FailedCount: failed.Count,
            RestoredPaths: restored,
            FailedPaths: failed
        );
    }
}
