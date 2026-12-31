using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.VisualBasic.FileIO;

namespace Vacumify;

public static class McpServer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static List<string> _allowedRoots = [];
    private static readonly Dictionary<string, (string PathsKey, DateTime ExpiresUtc)> PendingConfirmations = new(StringComparer.Ordinal);

    public static void Run(string[]? cliArgs = null)
    {
        _allowedRoots = ParseAllowedRoots(cliArgs ?? []);
        SynchronizationContext.SetSynchronizationContext(null);
        Console.Error.WriteLine("[Vacumify MCP] Server started on stdio. Listening for JSON-RPC messages...");

        using var reader = new StreamReader(Console.OpenStandardInput(), System.Text.Encoding.UTF8);
        using var writer = new StreamWriter(Console.OpenStandardOutput(), System.Text.Encoding.UTF8) { AutoFlush = true };

        while (true)
        {
            string? line = reader.ReadLine();
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;

                JsonElement? id = root.TryGetProperty("id", out var idProp) ? idProp : null;
                string method = root.TryGetProperty("method", out var methodProp) ? methodProp.GetString() ?? "" : "";
                JsonElement? @params = root.TryGetProperty("params", out var paramsProp) ? paramsProp : null;

                if (string.IsNullOrEmpty(method)) continue;

                if (id is null)
                {
                    HandleNotification(method, @params);
                    continue;
                }

                var response = HandleRequest(id.Value, method, @params);
                if (response is not null)
                {
                    writer.WriteLine(response.ToJsonString(JsonOptions));
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Vacumify MCP] Parse error: {ex.Message}");
            }
        }

        Console.Error.WriteLine("[Vacumify MCP] Server exiting.");
    }

    private static void HandleNotification(string method, JsonElement? @params)
    {
        if (method == "notifications/initialized")
        {
            Console.Error.WriteLine("[Vacumify MCP] Client initialized successfully.");
        }
    }

    private static JsonObject? HandleRequest(JsonElement id, string method, JsonElement? @params)
    {
        return method switch
        {
            "initialize" => HandleInitialize(id),
            "ping" => HandlePing(id),
            "tools/list" => HandleToolsList(id),
            "tools/call" => HandleToolsCall(id, @params),
            "prompts/list" => HandlePromptsList(id),
            "prompts/get" => HandlePromptsGet(id, @params),
            _ => CreateErrorResponse(id, -32601, $"Method not found: {method}")
        };
    }

    private static JsonObject HandleInitialize(JsonElement id)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(id.GetRawText()),
            ["result"] = new JsonObject
            {
                ["protocolVersion"] = "2024-11-05",
                ["capabilities"] = new JsonObject
                {
                    ["tools"] = new JsonObject(),
                    ["prompts"] = new JsonObject()
                },
                ["serverInfo"] = new JsonObject
                {
                    ["name"] = "vacumify",
                    ["version"] = "1.4.0"
                }
            }
        };
    }

    private static JsonObject HandlePing(JsonElement id)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(id.GetRawText()),
            ["result"] = new JsonObject()
        };
    }

    private static JsonObject HandleToolsList(JsonElement id)
    {
        var tools = new JsonArray
        {
            new JsonObject
            {
                ["name"] = "vacumify_scan",
                ["description"] = "Scans directories using Vacumify's parallel multi-core engine. Identifies exact duplicates (SHA-256), large storage hogs, forgotten untouched files, and Active vs Abandoned project status.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Directory path to scan (e.g. workspace, C:\\Users\\...)"
                        },
                        ["forgottenDays"] = new JsonObject
                        {
                            ["type"] = "number",
                            ["description"] = "Days untouched threshold to classify a file as forgotten (e.g. 7, 15, 30, 60, 90; defaults to 90)"
                        },
                        ["minLargeFileBytes"] = new JsonObject
                        {
                            ["type"] = "number",
                            ["description"] = "Minimum file size in bytes to classify as a large file (e.g. 104857600 for 100MB, 524288000 for 500MB; defaults to 104857600)"
                        },
                        ["minDuplicateBytes"] = new JsonObject
                        {
                            ["type"] = "number",
                            ["description"] = "Minimum file size in bytes to check for duplicates (defaults to 102400 / 100 KB)"
                        },
                        ["includeHidden"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Whether to include hidden or dot folders (defaults to false)"
                        }
                    },
                    ["required"] = new JsonArray { "path" }
                }
            },
            new JsonObject
            {
                ["name"] = "vacumify_get_dev_caches",
                ["description"] = "Finds dormant developer artifact folders (node_modules, Python venv/.venv, Rust target, .NET bin/obj, Gradle) with sizes, age filter, and Active vs Abandoned project scoring.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Root project or workspace directory to scan for developer caches"
                        },
                        ["olderThanDays"] = new JsonObject
                        {
                            ["type"] = "number",
                            ["description"] = "Optional minimum days since last modified (e.g. 30, 60). Defaults to 0 (all caches)."
                        },
                        ["includeGlobalCaches"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Include machine-wide developer package caches (Gradle, NuGet, npm, pip, Cargo) (default: true)"
                        }
                    },
                    ["required"] = new JsonArray { "path" }
                }
            },
            new JsonObject
            {
                ["name"] = "vacumify_disk_usage",
                ["description"] = "Fast top-level folder space breakdown ('Where did my GB go?') with drive capacity stats.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Directory or drive root path to analyze"
                        },
                        ["limit"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["description"] = "Maximum number of heaviest folders to return (default: 15)"
                        }
                    },
                    ["required"] = new JsonArray { "path" }
                }
            },
            new JsonObject
            {
                ["name"] = "vacumify_history",
                ["description"] = "Inspect recent Vacumify cleanup batches and lifetime space reclaimed from ~/.vacumify/history.json.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["limit"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["description"] = "Maximum number of recent cleanup batches to return (default: 10)"
                        }
                    }
                }
            },
            new JsonObject
            {
                ["name"] = "vacumify_clean_temp",
                ["description"] = "Safely purges or previews stale temporary files older than a specified age (default: 48 hours) from Windows and AppData Temp directories without touching active/locked files or recent session scratchpads.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["olderThanHours"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["description"] = "Minimum age in hours for temporary files to be purged (default: 48)"
                        },
                        ["dryRun"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "If true, simulates the action without deleting files (default: false)"
                        }
                    }
                }
            },
            new JsonObject
            {
                ["name"] = "vacumify_get_safe_junk",
                ["description"] = "Identifies 100% zero-risk safe junk files: redundant duplicate copies (preserving copy #1 intact), obsolete installers in Downloads untouched for 30+ days, and dead crash dumps.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Directory path to analyze for safe junk"
                        }
                    },
                    ["required"] = new JsonArray { "path" }
                }
            },
            new JsonObject
            {
                ["name"] = "vacumify_recycle_items",
                ["description"] = "Safely moves specified files or folders to the Windows Recycle Bin with server-enforced 2-step confirmation (restorable, never permanently wiped, respects --allow-roots). First call returns a dry-run preview and a short-lived confirmToken; pass confirmToken with dryRun: false to execute.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["paths"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject { ["type"] = "string" },
                            ["description"] = "Array of absolute file or directory paths to send to the Windows Recycle Bin"
                        },
                        ["dryRun"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "If true, previews the action and returns a 5-minute confirmToken without moving anything (default: false; calling without a valid confirmToken automatically previews)."
                        },
                        ["confirmToken"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Single-use confirmation token returned by a dry-run preview for the exact same paths."
                        }
                    },
                    ["required"] = new JsonArray { "paths" }
                }
            },
            new JsonObject
            {
                ["name"] = "vacumify_undo",
                ["description"] = "Restores files or folders from the most recent (or specified) Vacumify recycle batch back out of the Windows Recycle Bin using ~/.vacumify/history.json.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["batchId"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Optional batchId from vacumify_recycle_items or vacumify_history (defaults to most recent un-restored batch)"
                        },
                        ["dryRun"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "If true, previews which items would be restored without moving anything (default: false)"
                        }
                    }
                }
            }
        };

        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(id.GetRawText()),
            ["result"] = new JsonObject
            {
                ["tools"] = tools
            }
        };
    }

    private static JsonObject HandlePromptsList(JsonElement id)
    {
        var prompts = new JsonArray
        {
            new JsonObject
            {
                ["name"] = "audit-storage",
                ["description"] = "Full disk audit across duplicates, large files, forgotten files, and dormant dev caches with Active vs Abandoned project scoring.",
                ["arguments"] = new JsonArray
                {
                    new JsonObject { ["name"] = "path", ["description"] = "Target directory path (defaults to current workspace)", ["required"] = false },
                    new JsonObject { ["name"] = "forgottenDays", ["description"] = "Untouched days threshold (default: 30)", ["required"] = false },
                    new JsonObject { ["name"] = "minLargeFileMB", ["description"] = "Large file threshold in MB (default: 100)", ["required"] = false },
                    new JsonObject { ["name"] = "minDuplicateKB", ["description"] = "Minimum duplicate size in KB (default: 100)", ["required"] = false }
                }
            },
            new JsonObject
            {
                ["name"] = "duplicates",
                ["description"] = "Find identical duplicate files with Keep Newest recommendation and Active/Abandoned project awareness.",
                ["arguments"] = new JsonArray
                {
                    new JsonObject { ["name"] = "path", ["description"] = "Target directory path", ["required"] = false },
                    new JsonObject { ["name"] = "minDuplicateKB", ["description"] = "Minimum duplicate size in KB (default: 100)", ["required"] = false }
                }
            },
            new JsonObject
            {
                ["name"] = "forgotten-files",
                ["description"] = "Find files untouched for N days (7, 15, 30, 60, 90+) with project activity status.",
                ["arguments"] = new JsonArray
                {
                    new JsonObject { ["name"] = "path", ["description"] = "Target directory path", ["required"] = false },
                    new JsonObject { ["name"] = "forgottenDays", ["description"] = "Days untouched threshold (default: 30)", ["required"] = false }
                }
            },
            new JsonObject
            {
                ["name"] = "large-files",
                ["description"] = "Find heavy storage hogs (100 MB+, 500 MB+, 1 GB+) and check if they live in active or abandoned projects.",
                ["arguments"] = new JsonArray
                {
                    new JsonObject { ["name"] = "path", ["description"] = "Target directory path", ["required"] = false },
                    new JsonObject { ["name"] = "minLargeFileMB", ["description"] = "Minimum size in MB (default: 100)", ["required"] = false }
                }
            },
            new JsonObject
            {
                ["name"] = "dev-caches",
                ["description"] = "Hunt dormant node_modules, Python venv, Rust target, and .NET bin/obj folders while protecting active projects.",
                ["arguments"] = new JsonArray
                {
                    new JsonObject { ["name"] = "path", ["description"] = "Root projects folder path", ["required"] = false },
                    new JsonObject { ["name"] = "olderThanDays", ["description"] = "Only show caches untouched for at least N days (default: 30)", ["required"] = false }
                }
            }
        };

        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(id.GetRawText()),
            ["result"] = new JsonObject
            {
                ["prompts"] = prompts
            }
        };
    }

    private static JsonObject HandlePromptsGet(JsonElement id, JsonElement? @params)
    {
        if (@params is null || !@params.Value.TryGetProperty("name", out var nameProp))
        {
            return CreateErrorResponse(id, -32602, "Invalid params: 'name' is required");
        }

        string name = nameProp.GetString() ?? "";
        JsonElement args = @params.Value.TryGetProperty("arguments", out var argsProp) ? argsProp : default;

        string GetArg(string key, string fallback) =>
            args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var v) && !string.IsNullOrWhiteSpace(v.GetString())
                ? v.GetString()!
                : fallback;

        string path = GetArg("path", ".");
        string forgottenDays = GetArg("forgottenDays", "30");
        string minLargeMB = GetArg("minLargeFileMB", "100");
        string minDupKB = GetArg("minDuplicateKB", "100");
        string olderThanDays = GetArg("olderThanDays", "30");

        string? instruction = name switch
        {
            "audit-storage" =>
                $"Run an executive storage audit on '{path}' by calling `vacumify_scan` (with forgottenDays={forgottenDays}, minLargeFileBytes={minLargeMB}*1024*1024, minDuplicateBytes={minDupKB}*1024) and `vacumify_get_dev_caches`. " +
                "Do NOT dump massive tables. State total scanned size and immediate zero-risk reclaimable space, present top 3-5 Zero-Risk wins (redundant duplicates, obsolete installers >30d, abandoned caches), briefly mention top 2-3 review candidates, and offer to recycle via `vacumify_recycle_items`.",

            "duplicates" =>
                $"Call `vacumify_scan` on '{path}' with minDuplicateBytes={minDupKB}*1024. " +
                "Show total reclaimable duplicate space and top 3-5 duplicate groups indicating which copy to KEEP and which to RECYCLE. Offer to recycle via `vacumify_recycle_items`.",

            "forgotten-files" =>
                $"Call `vacumify_scan` on '{path}' with forgottenDays={forgottenDays}. " +
                $"State total forgotten space and list only the top 3-5 files untouched for {forgottenDays}+ days with activityStatus. Ask user before recycling via `vacumify_recycle_items`.",

            "large-files" =>
                $"Call `vacumify_scan` on '{path}' with minLargeFileBytes={minLargeMB}*1024*1024. " +
                $"State total large files >= {minLargeMB} MB, show top 3-5 largest files, and ask before moving to Recycle Bin via `vacumify_recycle_items`.",

            "dev-caches" =>
                $"Call `vacumify_get_dev_caches` on '{path}' with olderThanDays={olderThanDays}. " +
                "Group results by activity: highlight ABANDONED caches as safe cleanup targets, warn against ACTIVE project caches, and confirm before calling `vacumify_recycle_items`.",

            _ => null
        };

        if (instruction is null)
        {
            return CreateErrorResponse(id, -32602, $"Unknown prompt: {name}");
        }

        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(id.GetRawText()),
            ["result"] = new JsonObject
            {
                ["description"] = $"Vacumify workflow for {name}",
                ["messages"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["role"] = "user",
                        ["content"] = new JsonObject
                        {
                            ["type"] = "text",
                            ["text"] = instruction
                        }
                    }
                }
            }
        };
    }

    private static JsonObject HandleToolsCall(JsonElement id, JsonElement? @params)
    {
        if (@params is null || !@params.Value.TryGetProperty("name", out var nameProp))
        {
            return CreateErrorResponse(id, -32602, "Invalid params: 'name' is required");
        }

        string toolName = nameProp.GetString() ?? "";
        JsonElement arguments = @params.Value.TryGetProperty("arguments", out var argsProp) ? argsProp : default;

        try
        {
            var content = toolName switch
            {
                "vacumify_scan" => ExecuteScan(arguments),
                "vacumify_get_dev_caches" => ExecuteGetDevCaches(arguments),
                "vacumify_disk_usage" => ExecuteDiskUsage(arguments),
                "vacumify_history" => ExecuteHistory(arguments),
                "vacumify_get_safe_junk" => ExecuteGetSafeJunk(arguments),
                "vacumify_recycle_items" => ExecuteRecycleItems(arguments),
                "vacumify_undo" => ExecuteUndo(arguments),
                "vacumify_clean_temp" => ExecuteCleanTemp(arguments),
                _ => throw new InvalidOperationException($"Unknown tool: {toolName}")
            };

            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = JsonNode.Parse(id.GetRawText()),
                ["result"] = new JsonObject
                {
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "text",
                            ["text"] = content
                        }
                    },
                    ["isError"] = false
                }
            };
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = JsonNode.Parse(id.GetRawText()),
                ["result"] = new JsonObject
                {
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "text",
                            ["text"] = $"Error executing {toolName}: {ex.Message}"
                        }
                    },
                    ["isError"] = true
                }
            };
        }
    }

    private static string ExecuteScan(JsonElement args)
    {
        string path = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return $"Directory does not exist: '{path}'";
        }
        AssertPathAllowed(path);

        int forgottenDays = args.TryGetProperty("forgottenDays", out var fd) && fd.TryGetInt32(out var fdv) ? Math.Max(1, fdv) : 90;
        long minLargeBytes = args.TryGetProperty("minLargeFileBytes", out var mlb) && mlb.TryGetInt64(out var mlbv) ? Math.Max(0, mlbv) : 100L * 1024 * 1024;
        long minDupSize = args.TryGetProperty("minDuplicateBytes", out var ms) && ms.TryGetInt64(out var msv) ? Math.Max(1, msv) : 100L * 1024;
        bool includeHidden = args.TryGetProperty("includeHidden", out var ih) && ih.GetBoolean();

        var options = new ScanOptions(
            IncludeHiddenCaches: includeHidden,
            MinDuplicateBytes: minDupSize,
            FastLargeFileSampling: true
        );

        var result = Task.Run(() => Scanner.ScanAsync([path], options, null, CancellationToken.None)).GetAwaiter().GetResult();

        DateTime forgottenCutoff = DateTime.UtcNow.AddDays(-forgottenDays);
        var forgottenFiles = result.Files.Where(f => f.Size > 0 && f.LastTouchUtc <= forgottenCutoff).OrderByDescending(f => f.Size).ToList();
        var largeFiles = result.Files.Where(f => f.Size >= minLargeBytes).OrderByDescending(f => f.Size).ToList();
        var dupGroups = result.Files.Where(f => f.DuplicateGroupCount > 1).GroupBy(f => f.DuplicateGroupId).ToList();

        var safeJunk = Scanner.IdentifySafeJunk(result.Files);
        var abandonedCaches = result.DevCaches.Where(c => c.ActivityStatus == "ABANDONED").ToList();
        long zeroRiskBytes = safeJunk.Sum(f => f.Size) + abandonedCaches.Sum(c => c.Size);

        var zeroRiskTop = safeJunk
            .Select(f => (Name: f.Name, Path: f.Path, Size: f.Size, Reason: f.SafetyReason, Category: f.DuplicateGroupCount > 1 ? "duplicate" : "obsolete_installer"))
            .Concat(abandonedCaches.Select(c => (Name: $"{c.ProjectName} ({c.CacheType})", Path: c.Path, Size: c.Size, Reason: $"Dead dev cache in abandoned project ({c.DaysUntouched}d idle)", Category: "abandoned_cache")))
            .OrderByDescending(x => x.Size)
            .Take(5)
            .ToList();

        var report = new JsonObject
        {
            ["scannedPath"] = path,
            ["conditions"] = new JsonObject
            {
                ["forgottenDays"] = forgottenDays,
                ["minLargeFileFormatted"] = FileEntry.FormatBytes(minLargeBytes),
                ["minDuplicateFormatted"] = FileEntry.FormatBytes(minDupSize),
                ["includeHidden"] = includeHidden
            },
            ["totalFiles"] = result.Files.Count,
            ["totalScannedBytes"] = result.BytesScanned,
            ["totalScannedFormatted"] = FileEntry.FormatBytes(result.BytesScanned),
            ["zeroRiskSummary"] = new JsonObject
            {
                ["totalItems"] = safeJunk.Count + abandonedCaches.Count,
                ["reclaimableBytes"] = zeroRiskBytes,
                ["reclaimableFormatted"] = FileEntry.FormatBytes(zeroRiskBytes),
                ["topRecommendations"] = new JsonArray(zeroRiskTop.Select(x => (JsonNode)new JsonObject
                {
                    ["name"] = x.Name,
                    ["path"] = x.Path,
                    ["sizeFormatted"] = FileEntry.FormatBytes(x.Size),
                    ["reason"] = x.Reason,
                    ["category"] = x.Category
                }).ToArray())
            },
            ["reviewNeededSummary"] = new JsonObject
            {
                ["largeFilesCount"] = largeFiles.Count,
                ["forgottenFilesCount"] = forgottenFiles.Count,
                ["activeOrDormantCachesCount"] = result.DevCaches.Count - abandonedCaches.Count
            },
            ["duplicateGroupsCount"] = dupGroups.Count,
            ["reclaimableDuplicateBytes"] = result.ReclaimableDuplicateBytes,
            ["reclaimableDuplicateFormatted"] = FileEntry.FormatBytes(result.ReclaimableDuplicateBytes),
            ["largeFilesCount"] = largeFiles.Count,
            ["largeFilesTotalFormatted"] = FileEntry.FormatBytes(largeFiles.Sum(f => f.Size)),
            ["forgottenFilesCount"] = forgottenFiles.Count,
            ["forgottenFilesTotalFormatted"] = FileEntry.FormatBytes(forgottenFiles.Sum(f => f.Size)),
            ["devCachesCount"] = result.DevCaches.Count,
            ["devCachesTotalFormatted"] = FileEntry.FormatBytes(result.DevCaches.Sum(c => c.Size)),
            ["topLargeFiles"] = new JsonArray(largeFiles.Take(10).Select(f =>
            {
                var activity = Scanner.GetProjectActivity(f.Path, f.LastWriteUtc);
                return (JsonNode)new JsonObject
                {
                    ["name"] = f.Name,
                    ["size"] = f.SizeText,
                    ["path"] = f.Path,
                    ["activityStatus"] = activity.Status,
                    ["daysUntouched"] = activity.DaysUntouched
                };
            }).ToArray()),
            ["topForgottenFiles"] = new JsonArray(forgottenFiles.Take(10).Select(f =>
            {
                var activity = Scanner.GetProjectActivity(f.Path, f.LastWriteUtc);
                return (JsonNode)new JsonObject
                {
                    ["name"] = f.Name,
                    ["size"] = f.SizeText,
                    ["lastAccessed"] = f.AccessedText,
                    ["path"] = f.Path,
                    ["activityStatus"] = activity.Status,
                    ["daysUntouched"] = activity.DaysUntouched
                };
            }).ToArray()),
            ["topDuplicateGroups"] = new JsonArray(dupGroups.Take(8).Select(g =>
            {
                var copies = g.OrderByDescending(f => f.LastWriteUtc).ToList();
                return (JsonNode)new JsonObject
                {
                    ["groupId"] = g.Key,
                    ["fileName"] = copies[0].Name,
                    ["copiesCount"] = copies.Count,
                    ["individualSize"] = copies[0].SizeText,
                    ["reclaimableBytes"] = (copies.Count - 1) * copies[0].Size,
                    ["copies"] = new JsonArray(copies.Select(c =>
                    {
                        var activity = Scanner.GetProjectActivity(c.Path, c.LastWriteUtc);
                        return (JsonNode)new JsonObject
                        {
                            ["path"] = c.Path,
                            ["modified"] = c.ModifiedText,
                            ["activityStatus"] = activity.Status
                        };
                    }).ToArray())
                };
            }).ToArray())
        };

        return report.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string ExecuteGetDevCaches(JsonElement args)
    {
        string path = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return $"Directory does not exist: '{path}'";
        }
        AssertPathAllowed(path);

        int olderThanDays = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("olderThanDays", out var otd) && otd.TryGetInt32(out var otdv) ? Math.Max(0, otdv) : 0;

        var options = new ScanOptions(
            IncludeHiddenCaches: true,
            MinDuplicateBytes: 100L * 1024,
            FastLargeFileSampling: true
        );

        var result = Task.Run(() => Scanner.ScanAsync([path], options, null, CancellationToken.None)).GetAwaiter().GetResult();

        var filtered = result.DevCaches.AsEnumerable();
        if (olderThanDays > 0)
        {
            DateTime cutoff = DateTime.UtcNow.AddDays(-olderThanDays);
            filtered = filtered.Where(c => c.LastModifiedUtc <= cutoff);
        }

        var cacheList = filtered.ToList();
        bool includeGlobal = !args.TryGetProperty("includeGlobalCaches", out var ig) || ig.GetBoolean();
        if (includeGlobal)
        {
            var globals = Scanner.GetGlobalDevCaches();
            cacheList.AddRange(globals);
        }

        var cachesJson = cacheList.Select(c =>
        {
            bool isGlobalOrSpecial = c.ActivityStatus is "GLOBAL_STORE" or "AI_MODEL_STORE" or "VIRTUAL_DISK";
            string status = isGlobalOrSpecial ? c.ActivityStatus : Scanner.GetProjectActivity(c.Path, c.LastModifiedUtc).Status;
            int days = isGlobalOrSpecial ? c.DaysUntouched : Scanner.GetProjectActivity(c.Path, c.LastModifiedUtc).DaysUntouched;
            return new JsonObject
            {
                ["project"] = c.ProjectName,
                ["cacheType"] = c.CacheType,
                ["path"] = c.Path,
                ["sizeBytes"] = c.Size,
                ["sizeFormatted"] = c.SizeText,
                ["lastModified"] = c.ModifiedText,
                ["activityStatus"] = status,
                ["daysUntouched"] = days,
                ["riskTier"] = c.RiskTier,
                ["rebuildCommand"] = c.RebuildCommand
            };
        }).ToArray();

        var response = new JsonObject
        {
            ["olderThanDaysFilter"] = olderThanDays,
            ["totalCachesFound"] = cachesJson.Length,
            ["totalReclaimableBytes"] = cacheList.Sum(c => c.Size),
            ["totalReclaimableFormatted"] = FileEntry.FormatBytes(cacheList.Sum(c => c.Size)),
            ["caches"] = new JsonArray(cachesJson)
        };

        return response.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string ExecuteGetSafeJunk(JsonElement args)
    {
        string path = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return $"Directory does not exist: '{path}'";
        }
        AssertPathAllowed(path);

        var options = new ScanOptions(
            IncludeHiddenCaches: false,
            MinDuplicateBytes: 100L * 1024,
            FastLargeFileSampling: true
        );

        var result = Task.Run(() => Scanner.ScanAsync([path], options, null, CancellationToken.None)).GetAwaiter().GetResult();
        var safeJunk = Scanner.IdentifySafeJunk(result.Files);

        var dupFiles = safeJunk.Where(f => f.DuplicateGroupCount > 1).ToList();
        var installerFiles = safeJunk.Where(f => f.DuplicateGroupCount <= 1 && (f.ExtensionText is "MSI" or "EXE")).ToList();
        var dumpFiles = safeJunk.Where(f => f.DuplicateGroupCount <= 1 && (f.ExtensionText is "DMP" or "LOG")).ToList();

        var response = new JsonObject
        {
            ["safeJunkFilesCount"] = safeJunk.Count,
            ["totalReclaimableBytes"] = safeJunk.Sum(f => f.Size),
            ["totalReclaimableFormatted"] = FileEntry.FormatBytes(safeJunk.Sum(f => f.Size)),
            ["redundantDuplicates"] = new JsonObject
            {
                ["count"] = dupFiles.Count,
                ["sizeFormatted"] = FileEntry.FormatBytes(dupFiles.Sum(f => f.Size)),
                ["items"] = new JsonArray(dupFiles.Take(30).Select(f => (JsonNode)new JsonObject
                {
                    ["name"] = f.Name,
                    ["size"] = f.SizeText,
                    ["path"] = f.Path
                }).ToArray())
            },
            ["obsoleteInstallers"] = new JsonObject
            {
                ["count"] = installerFiles.Count,
                ["sizeFormatted"] = FileEntry.FormatBytes(installerFiles.Sum(f => f.Size)),
                ["items"] = new JsonArray(installerFiles.Select(f => (JsonNode)new JsonObject
                {
                    ["name"] = f.Name,
                    ["size"] = f.SizeText,
                    ["path"] = f.Path
                }).ToArray())
            },
            ["crashDumpsAndLogs"] = new JsonObject
            {
                ["count"] = dumpFiles.Count,
                ["sizeFormatted"] = FileEntry.FormatBytes(dumpFiles.Sum(f => f.Size)),
                ["items"] = new JsonArray(dumpFiles.Select(f => (JsonNode)new JsonObject
                {
                    ["name"] = f.Name,
                    ["size"] = f.SizeText,
                    ["path"] = f.Path
                }).ToArray())
            }
        };

        return response.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static List<string> ParseAllowedRoots(string[] cliArgs)
    {
        var raw = new List<string>();
        for (int i = 0; i < cliArgs.Length; i++)
        {
            if (string.Equals(cliArgs[i], "--allow-roots", StringComparison.OrdinalIgnoreCase) && i + 1 < cliArgs.Length)
            {
                raw.AddRange(cliArgs[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            else if (cliArgs[i].StartsWith("--allow-roots=", StringComparison.OrdinalIgnoreCase))
            {
                raw.AddRange(cliArgs[i]["--allow-roots=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }
        string? envRoots = Environment.GetEnvironmentVariable("VACUMIFY_ALLOW_ROOTS");
        if (!string.IsNullOrWhiteSpace(envRoots))
        {
            raw.AddRange(envRoots.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        return raw
            .Select(r => Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AssertPathAllowed(string targetPath)
    {
        if (_allowedRoots.Count == 0) return;
        string full = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar);
        bool ok = _allowedRoots.Any(root =>
            string.Equals(full, root, StringComparison.OrdinalIgnoreCase) ||
            full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (!ok)
        {
            throw new InvalidOperationException($"Path '{targetPath}' is outside configured --allow-roots ({string.Join(", ", _allowedRoots)}).");
        }
    }

    private static string MakePathsKey(IEnumerable<string> paths) =>
        string.Join("\n", paths.Select(p => Path.GetFullPath(p).ToLowerInvariant()).OrderBy(p => p, StringComparer.Ordinal));

    private static string IssueConfirmToken(IEnumerable<string> paths)
    {
        DateTime now = DateTime.UtcNow;
        foreach (var expired in PendingConfirmations.Where(kv => kv.Value.ExpiresUtc <= now).Select(kv => kv.Key).ToList())
        {
            PendingConfirmations.Remove(expired);
        }
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        PendingConfirmations[token] = (MakePathsKey(paths), now.AddMinutes(5));
        return token;
    }

    private static (bool Valid, string? Reason) ConsumeConfirmToken(string? token, IEnumerable<string> paths)
    {
        if (string.IsNullOrWhiteSpace(token))
            return (false, "Missing confirmToken. Review the preview below and re-call with confirmToken once approved.");
        string key = token.Trim();
        if (!PendingConfirmations.TryGetValue(key, out var rec))
            return (false, "Invalid or already used confirmToken. Review the fresh preview below and confirm with the new confirmToken.");
        if (rec.ExpiresUtc <= DateTime.UtcNow)
        {
            PendingConfirmations.Remove(key);
            return (false, "confirmToken expired (>5 min). Review the fresh preview below and confirm with the new confirmToken.");
        }
        if (!string.Equals(rec.PathsKey, MakePathsKey(paths), StringComparison.Ordinal))
            return (false, "confirmToken does not match the requested paths. Review the fresh preview below.");
        PendingConfirmations.Remove(key);
        return (true, null);
    }

    private static string ExecuteRecycleItems(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("paths", out var pathsProp) || pathsProp.ValueKind != JsonValueKind.Array)
        {
            return "Missing required parameter 'paths' (must be an array of strings)";
        }

        bool dryRun = args.TryGetProperty("dryRun", out var dr) && dr.GetBoolean();
        string? confirmToken = args.TryGetProperty("confirmToken", out var ct) ? ct.GetString() : null;
        var paths = pathsProp.EnumerateArray().Select(p => p.GetString()).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!).ToList();

        foreach (var p in paths) AssertPathAllowed(p);

        bool enforcedDryRun = false;
        string? enforceReason = null;
        if (!dryRun)
        {
            var check = ConsumeConfirmToken(confirmToken, paths);
            if (!check.Valid)
            {
                dryRun = true;
                enforcedDryRun = true;
                enforceReason = check.Reason;
            }
        }

        int recycled = 0, failed = 0, protectedSkipped = 0;
        long recycledBytes = 0;
        var recycledList = new List<string>();

        foreach (var p in paths)
        {
            if (Scanner.IsProtectedPath(p) || Scanner.IsProtectedRoot(p))
            {
                protectedSkipped++;
                continue;
            }

            if (File.Exists(p))
            {
                try
                {
                    var fi = new FileInfo(p);
                    long sz = fi.Length;
                    if (!dryRun)
                    {
                        FileSystem.DeleteFile(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                    recycled++;
                    recycledBytes += sz;
                    recycledList.Add(p);
                }
                catch
                {
                    failed++;
                }
            }
            else if (Directory.Exists(p))
            {
                try
                {
                    long sz = Scanner.FastGetDirectorySize(p);
                    if (!dryRun)
                    {
                        FileSystem.DeleteDirectory(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                    recycled++;
                    recycledBytes += sz;
                    recycledList.Add(p);
                }
                catch
                {
                    failed++;
                }
            }
            else
            {
                failed++;
            }
        }

        string? batchId = null;
        if (!dryRun && recycled > 0)
        {
            batchId = Scanner.RecordCleanupHistory("recycle", recycled, recycledBytes, recycledList);
        }

        var res = new JsonObject
        {
            ["dryRun"] = dryRun,
            ["recycledCount"] = recycled,
            ["recycledBytes"] = recycledBytes,
            ["recycledFormatted"] = FileEntry.FormatBytes(recycledBytes),
            ["failedCount"] = failed,
            ["protectedSkipped"] = protectedSkipped,
            ["recycledPaths"] = new JsonArray(recycledList.Take(50).Select(p => (JsonNode)p).ToArray())
        };

        if (dryRun)
        {
            res["requiresConfirmation"] = true;
            if (enforcedDryRun)
            {
                res["enforcedDryRun"] = true;
                res["reason"] = enforceReason;
            }
            res["confirmToken"] = IssueConfirmToken(paths);
            res["expiresInSeconds"] = 300;
        }
        else
        {
            res["confirmedWithToken"] = true;
            if (batchId is not null) res["batchId"] = batchId;
        }

        return res.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string ExecuteUndo(JsonElement args)
    {
        string? batchId = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("batchId", out var b) ? b.GetString() : null;
        bool dryRun = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("dryRun", out var dr) && dr.GetBoolean();

        var res = Scanner.UndoLastCleanup(batchId, dryRun);
        var json = new JsonObject
        {
            ["ok"] = res.Ok,
            ["dryRun"] = res.DryRun,
            ["batchId"] = res.BatchId,
            ["restoredCount"] = res.RestoredCount,
            ["alreadyExistsCount"] = res.AlreadyExistsCount,
            ["failedCount"] = res.FailedCount,
            ["restoredPaths"] = new JsonArray(res.RestoredPaths.Take(50).Select(p => (JsonNode)p).ToArray()),
            ["failedPaths"] = new JsonArray(res.FailedPaths.Take(20).Select(p => (JsonNode)p).ToArray())
        };
        if (!string.IsNullOrWhiteSpace(res.Error)) json["error"] = res.Error;
        return json.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string ExecuteCleanTemp(JsonElement args)
    {
        int olderThanHours = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("olderThanHours", out var oth) && oth.TryGetInt32(out var othv) ? Math.Max(1, othv) : 48;
        bool dryRun = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("dryRun", out var dr) && dr.GetBoolean();

        var (deletedFiles, deletedFolders, reclaimedBytes, skippedCount, samples) = Scanner.CleanTempFiles(olderThanHours, dryRun);

        var response = new JsonObject
        {
            ["dryRun"] = dryRun,
            ["olderThanHours"] = olderThanHours,
            ["deletedFiles"] = deletedFiles,
            ["deletedFolders"] = deletedFolders,
            ["reclaimedBytes"] = reclaimedBytes,
            ["reclaimedFormatted"] = FileEntry.FormatBytes(reclaimedBytes),
            ["skippedCount"] = skippedCount
        };

        if (dryRun && samples.Count > 0)
        {
            var sampleArray = samples.Select(s => new JsonObject
            {
                ["path"] = s.Path,
                ["name"] = s.Name,
                ["size"] = s.Size,
                ["sizeFormatted"] = s.SizeText,
                ["lastWrite"] = s.ModifiedText
            }).ToArray();
            response["sampleCandidates"] = new JsonArray(sampleArray);
        }

        return response.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string ExecuteDiskUsage(JsonElement args)
    {
        string path = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return $"Directory does not exist: '{path}'";
        }
        AssertPathAllowed(path);
        int limit = args.TryGetProperty("limit", out var lm) && lm.TryGetInt32(out var lmv) ? Math.Clamp(lmv, 1, 50) : 15;
        var folders = Scanner.GetDiskUsage(path, limit);
        long totalBytes = folders.Sum(f => f.Size);

        var response = new JsonObject
        {
            ["scannedPath"] = path,
            ["totalMeasuredBytes"] = totalBytes,
            ["totalMeasuredFormatted"] = FileEntry.FormatBytes(totalBytes),
            ["topFolders"] = new JsonArray(folders.Select(f => (JsonNode)new JsonObject
            {
                ["name"] = f.Name,
                ["path"] = f.Path,
                ["size"] = f.Size,
                ["sizeFormatted"] = FileEntry.FormatBytes(f.Size),
                ["lastModified"] = f.LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            }).ToArray())
        };
        return response.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string ExecuteHistory(JsonElement args)
    {
        int limit = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("limit", out var lm) && lm.TryGetInt32(out var lmv) ? Math.Clamp(lmv, 1, 50) : 10;
        string historyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vacumify", "history.json");
        if (!File.Exists(historyPath))
        {
            return new JsonObject
            {
                ["historyPath"] = historyPath,
                ["totalLifetimeBytes"] = 0,
                ["totalLifetimeFormatted"] = "0 B",
                ["totalLifetimeItems"] = 0,
                ["recentBatches"] = new JsonArray()
            }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(historyPath))?.AsObject();
            if (node is not null && node["entries"] is JsonArray arr)
            {
                long totalBytes = node["totalLifetimeBytes"]?.GetValue<long>() ?? 0;
                int totalItems = node["totalLifetimeItems"]?.GetValue<int>() ?? 0;
                var recent = new JsonArray();
                foreach (var item in arr.Take(limit))
                {
                    if (item is not null) recent.Add(item.DeepClone());
                }
                return new JsonObject
                {
                    ["historyPath"] = historyPath,
                    ["totalLifetimeBytes"] = totalBytes,
                    ["totalLifetimeFormatted"] = FileEntry.FormatBytes(totalBytes),
                    ["totalLifetimeItems"] = totalItems,
                    ["recentBatches"] = recent
                }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            }
        }
        catch { }

        return new JsonObject { ["historyPath"] = historyPath, ["recentBatches"] = new JsonArray() }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonObject CreateErrorResponse(JsonElement id, int code, string message)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(id.GetRawText()),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
    }
}
