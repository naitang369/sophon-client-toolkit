using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZstdSharp;

namespace ClientDiffDemo;

internal static class DiffEngine
{
    public enum GameRegion
    {
        CN,
        OS,
    }

    private sealed record RegionEndpoints(
        string BranchApi, string GetBuild, string LauncherId, string PlatApp, string GameId);

    private static readonly RegionEndpoints CnEndpoints = new(
        "https://hyp-api.mihoyo.com/hyp/hyp-connect/api/getGameBranches",
        "https://api-takumi.mihoyo.com/downloader/sophon_chunk/api/getBuild",
        "jGHBHlcOq1",
        "ddxf5qt290cg",
        "1Z8W5NHUQb");

    private static readonly RegionEndpoints OsEndpoints = new(
        "https://sg-hyp-api.hoyoverse.com/hyp/hyp-connect/api/getGameBranches",
        "https://sg-public-api.hoyoverse.com/downloader/sophon_chunk/api/getBuild",
        "VYTpXlbWo8",
        "ddxf6vlr1reo",
        "gopR6Cufr3");

    private const string CnDataFolder = "YuanShen_Data";
    private const string OsDataFolder = "GenshinImpact_Data";
    private const string CnExe = "YuanShen.exe";
    private const string OsExe = "GenshinImpact.exe";

    // 转服时需要替换的区服关键文件（exe / Data 元数据等）。
    private static readonly string[] SwitchDataFiles =
    [
        "app.info",
        "globalgamemanagers",
        "globalgamemanagers.assets",
        "globalgamemanagers.assets.resS",
        "upload_crash.exe",
        "Managed/Metadata/global-metadata.dat",
        "Native/Data/Metadata/global-metadata.dat",
        "Native/Data/Metadata/startup-metadata.dat",
        "Plugins/cri_mana_vpx.dll",
        "Plugins/cri_ware_unity.dll",
        "Plugins/d3dcompiler_47.dll",
        "Plugins/hpatchz.dll",
        "Plugins/Mmoron.dll",
        "Plugins/MTBenchmark_Windows.dll",
        "Plugins/NamedPipeClient.dll",
        "Plugins/UnityNativeChromaSDK.dll",
        "Plugins/UnityNativeChromaSDK3.dll",
        "StreamingAssets/20527480.blk",
        "StreamingAssets/APMConfig.json",
    ];

    private static readonly string[] SwitchRootFiles =
    [
        "Audio_Chinese_pkg_version",
        "mhypbase.dll",
        "pkg_version",
    ];

    public const string BackupRootName = ".client-diff-backup";
    private const int MaxConcurrency = 8;

    private static RegionEndpoints EndpointsFor(GameRegion region) =>
        region == GameRegion.OS ? OsEndpoints : CnEndpoints;

    private static string DataFolderFor(GameRegion region) =>
        region == GameRegion.OS ? OsDataFolder : CnDataFolder;

    private static string ExeFor(GameRegion region) =>
        region == GameRegion.OS ? OsExe : CnExe;

    public sealed class Options
    {
        public string FromTag { get; set; } = "7.3.0";
        public string ToTag { get; set; } = "7.2.0";
        public string Categories { get; set; } = "game";
        public string GameDir { get; set; } = "";
        public string WorkDir { get; set; } = "";
        public bool ApplyToGame { get; set; }
        public Action<string>? Log { get; set; }
        public Action<ProgressInfo>? Progress { get; set; }
        public CancellationToken CancellationToken { get; set; }
    }

    public sealed class ProgressInfo
    {
        public string Phase { get; set; } = "";
        public int FilesDone { get; set; }
        public int FilesTotal { get; set; }
        public long BytesDone { get; set; }
        public long BytesTotal { get; set; }
        public double SpeedBytesPerSec { get; set; }
        /// <summary>预计还要多久（秒），&lt;=0 表示暂时算不准。</summary>
        public double EtaSeconds { get; set; }
        /// <summary>预计完成的本地时刻；null 表示暂时算不准。</summary>
        public DateTime? EtaFinishAt { get; set; }
        public string? CurrentFile { get; set; }
    }

    public sealed class Result
    {
        public long SameCount { get; set; }
        public long ReplaceCount { get; set; }
        public long AddCount { get; set; }
        public long DeleteCount { get; set; }
        public long SameBytes { get; set; }
        public long ReplaceBytes { get; set; }
        public long AddBytes { get; set; }
        public long DeleteBytes { get; set; }
        public long DownloadCompressedBytes { get; set; }
        /// <summary>目标版整包在 CDN 上的压缩体积（分类合计）。</summary>
        public long FullCompressedBytes { get; set; }
        public string ReportPath { get; set; } = "";
        public string? BackupDir { get; set; }
        public List<PlanItem> Plan { get; set; } = new();
        /// <summary>目标版全部清单文件，供下载后终检（含未改动的关键资源）。</summary>
        public Dictionary<string, FileEntry> TargetFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>白屏高发文件：即使规划阶段判为「已对齐」，完成前也必须再验一次 MD5。</summary>
    private static readonly string[] CriticalFileSuffixes =
    [
        "/sharedassets0.assets",
        "/level0",
        "/globalgamemanagers",
        "/globalgamemanagers.assets",
        "/globalgamemanagers.assets.resS",
    ];

    public sealed class BackupManifest
    {
        public string FromTag { get; set; } = "";
        public string ToTag { get; set; } = "";
        public string GameDir { get; set; } = "";
        public string CreatedAt { get; set; } = "";
        public string OriginalGameVersion { get; set; } = "";
        public bool Completed { get; set; }
        public long DownloadTotalBytes { get; set; }
        public List<BackupEntry> Entries { get; set; } = new();
    }

    public sealed class BackupEntry
    {
        public string Action { get; set; } = "";
        public string RelativePath { get; set; } = "";
        public string? QuarantineRelativePath { get; set; }
        public long ExpectedSize { get; set; }
        public string? ExpectedMd5 { get; set; }
    }

    /// <summary>比较两位游戏版本号：&lt;0 表示 a 低于 b（要升级），&gt;0 表示要降版本。</summary>
    public static int CompareGameVersion(string? a, string? b)
    {
        string? na = NormalizeTag(a);
        string? nb = NormalizeTag(b);
        if (na == null && nb == null) return 0;
        if (na == null) return -1;
        if (nb == null) return 1;
        var va = Version.Parse(na);
        var vb = Version.Parse(nb);
        return va.CompareTo(vb);
    }

    public static string DescribeVersionChange(string? from, string? to) =>
        CompareGameVersion(from, to) switch
        {
            < 0 => "更新",
            > 0 => "降版本",
            _ => "对齐",
        };

    /// <summary>
    /// 改版本：对照本地与目标官方清单。缺的/MD5 不对的下载（优先从备份区还原）。
    /// 降版本才把「目标没有」的多余文件挪进备份；升级不挪、不删多余（与官方更新一致）。
    /// </summary>
    public static async Task<Result> RunAsync(Options opt)
    {
        void Log(string msg) => opt.Log?.Invoke(msg);
        void Progress(ProgressInfo p) => opt.Progress?.Invoke(p);
        var ct = opt.CancellationToken;

        var categories = opt.Categories
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (categories.Count == 0) categories.Add("game");

        string workDir = string.IsNullOrWhiteSpace(opt.WorkDir)
            ? Path.Combine(AppContext.BaseDirectory, "diff-out")
            : opt.WorkDir.Trim();
        Directory.CreateDirectory(workDir);

        if (string.IsNullOrWhiteSpace(opt.GameDir))
            throw new InvalidOperationException("请先选择游戏客户端目录");
        string gameDir = EnsureGameDir(NormalizeGameDir(opt.GameDir.Trim()));

        using var http = CreateHttp();

        string? detected = ReadInstalledVersion(gameDir) ?? ReadGameVersion(gameDir);
        string rawFrom = string.IsNullOrWhiteSpace(opt.FromTag) ? (detected ?? "") : opt.FromTag.Trim();
        string rawTo = opt.ToTag.Trim();
        opt.FromTag = NormalizeTag(rawFrom)
            ?? throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(rawFrom)
                    ? "无法识别当前版本，请确认客户端完整"
                    : $"当前版本无效: {rawFrom}");
        opt.ToTag = NormalizeTag(rawTo)
            ?? throw new InvalidOperationException($"目标版本无效: {rawTo}");

        var region = DetectRegion(gameDir) ?? GameRegion.CN;
        string change = DescribeVersionChange(opt.FromTag, opt.ToTag);

        Log($"{change}：{opt.FromTag} → {opt.ToTag}（{RegionDisplayName(region)}）");
        Log($"分类={string.Join(",", categories)}");
        Log($"模式={(opt.ApplyToGame ? "比对后移除多余并下载差异（可断点续传）" : "仅比对，不改文件")}");
        Log($"游戏目录={gameDir}");
        Log("");

        Progress(new ProgressInfo { Phase = "拉取官方清单…" });

        var (packageId, password) = await GetBranchAsync(http, region, ct).ConfigureAwait(false);
        Log($"package_id={packageId}");

        var fromBuild = await GetBuildAsync(http, region, packageId, password, opt.FromTag, ct)
            .ConfigureAwait(false);
        var toBuild = await GetBuildAsync(http, region, packageId, password, opt.ToTag, ct)
            .ConfigureAwait(false);
        Log($"当前清单 tag={fromBuild.Data?.Tag}");
        Log($"目标清单 tag={toBuild.Data?.Tag}");
        Log("");

        var result = new Result();
        var plan = result.Plan;
        // 需要算 MD5 的候选（大小已对上、且两版清单 MD5 不同）——大包并行算，避免串行卡在 it.pak。
        var md5Jobs = new List<(string path, string local, string field, FileEntry toFile, string chunkPrefix, long compressed)>();

        foreach (var field in categories)
        {
            ct.ThrowIfCancellationRequested();
            var fromRes = FindResource(fromBuild, field);
            var toRes = FindResource(toBuild, field);
            if (toRes == null)
            {
                Log($"[跳过] 目标版本没有分类 {field}");
                continue;
            }

            Log($"=== 分类 {field} ===");
            var fromFiles = fromRes != null
                ? await LoadFileMapAsync(http, fromRes, ct).ConfigureAwait(false)
                : new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
            var toFiles = await LoadFileMapAsync(http, toRes, ct).ConfigureAwait(false);
            Log($"当前清单 {fromFiles.Count} 个 · 目标清单 {toFiles.Count} 个 · 快速对照（同 MD5 跳过哈希）…");

            string chunkPrefix = (toRes.ChunkDownload?.UrlPrefix ?? "").TrimEnd('/');
            if (string.IsNullOrEmpty(chunkPrefix))
                throw new InvalidOperationException($"分类 {field} 缺少 chunk_download.url_prefix");

            int scanned = 0;
            foreach (var (path, toFile) in toFiles)
            {
                ct.ThrowIfCancellationRequested();
                scanned++;
                if (scanned % 200 == 0 || scanned == toFiles.Count)
                    Progress(new ProgressInfo
                    {
                        Phase = $"快速比对 {scanned}/{toFiles.Count}",
                        FilesDone = scanned,
                        FilesTotal = toFiles.Count,
                        CurrentFile = path,
                    });

                long fileCompressed = toFile.Chunks.Sum(c => c.CompressedSize);
                result.FullCompressedBytes += fileCompressed;
                result.TargetFiles[path] = toFile;

                string local = Path.Combine(gameDir, path.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(local))
                {
                    result.DownloadCompressedBytes += fileCompressed;
                    result.AddCount++;
                    result.AddBytes += toFile.Size;
                    plan.Add(new PlanItem("add", field, path, toFile, chunkPrefix));
                    continue;
                }

                long localSize = new FileInfo(local).Length;
                if (localSize != toFile.Size)
                {
                    // 大小不同必换，不必算 MD5
                    result.DownloadCompressedBytes += fileCompressed;
                    result.ReplaceCount++;
                    result.ReplaceBytes += toFile.Size;
                    plan.Add(new PlanItem("replace", field, path, toFile, chunkPrefix));
                    continue;
                }

                bool unchangedBetweenBuilds = fromFiles.TryGetValue(path, out var fromFile)
                    && string.Equals(fromFile.Md5, toFile.Md5, StringComparison.OrdinalIgnoreCase);
                // 仅比对时可跳过「两版清单相同」的哈希以加速；真正改文件时必须验本地 MD5，
                // 否则同大小错内容（sharedassets0 / level0）会白屏。
                if (unchangedBetweenBuilds && !opt.ApplyToGame)
                {
                    result.SameCount++;
                    result.SameBytes += toFile.Size;
                    continue;
                }

                md5Jobs.Add((path, local, field, toFile, chunkPrefix, fileCompressed));
            }

            // 只有降版本才清多余；升级保留本地多出来的文件（官方更新也不删）。
            bool downgrade = CompareGameVersion(opt.FromTag, opt.ToTag) > 0;
            if (downgrade)
            {
                foreach (var (path, fromFile) in fromFiles)
                {
                    if (toFiles.ContainsKey(path)) continue;
                    string local = Path.Combine(gameDir, path.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(local)) continue;
                    result.DeleteCount++;
                    result.DeleteBytes += fromFile.Size;
                    plan.Add(new PlanItem("delete", field, path, fromFile, chunkPrefix));
                }
            }
            else
            {
                int kept = 0;
                long keptBytes = 0;
                foreach (var (path, fromFile) in fromFiles)
                {
                    if (toFiles.ContainsKey(path)) continue;
                    string local = Path.Combine(gameDir, path.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(local)) continue;
                    kept++;
                    keptBytes += fromFile.Size;
                }
                if (kept > 0)
                    Log($"升级保留多余文件 {kept} 个 {FormatBytes(keptBytes)}（不挪不删）");
            }

            Log("");
        }

        if (md5Jobs.Count > 0)
        {
            Log($"需校验 MD5 的文件 {md5Jobs.Count} 个（并行），其余已用大小/清单跳过…");
            int md5Done = 0;
            using var sem = new SemaphoreSlim(Math.Min(MaxConcurrency, 4));
            var md5Tasks = new List<Task>();
            object planLock = new();

            foreach (var job in md5Jobs)
            {
                await sem.WaitAsync(ct).ConfigureAwait(false);
                md5Tasks.Add(Task.Run(() =>
                {
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        bool ok = string.Equals(
                            ComputeFileMd5(job.local), job.toFile.Md5, StringComparison.OrdinalIgnoreCase);
                        lock (planLock)
                        {
                            if (ok)
                            {
                                result.SameCount++;
                                result.SameBytes += job.toFile.Size;
                            }
                            else
                            {
                                result.DownloadCompressedBytes += job.compressed;
                                result.ReplaceCount++;
                                result.ReplaceBytes += job.toFile.Size;
                                plan.Add(new PlanItem("replace", job.field, job.path, job.toFile, job.chunkPrefix));
                            }
                        }

                        int n = Interlocked.Increment(ref md5Done);
                        if (n % 10 == 0 || n == md5Jobs.Count)
                            Progress(new ProgressInfo
                            {
                                Phase = $"校验 MD5 {n}/{md5Jobs.Count}",
                                FilesDone = n,
                                FilesTotal = md5Jobs.Count,
                                CurrentFile = job.path,
                            });
                    }
                    finally
                    {
                        sem.Release();
                    }
                }, ct));
            }

            await Task.WhenAll(md5Tasks).ConfigureAwait(false);
            Log($"MD5 校验完成：{md5Jobs.Count} 个");
        }

        long needBytes = result.ReplaceBytes + result.AddBytes;
        long fullToBytes = result.SameBytes + needBytes;
        double savePct = fullToBytes <= 0 ? 0 : (1.0 - (double)needBytes / fullToBytes) * 100.0;

        Log("======== 比对结果 ========");
        Log($"动作:     {change}  {opt.FromTag} → {opt.ToTag}");
        Log($"已对齐:   {result.SameCount} 个文件  {FormatBytes(result.SameBytes)}");
        Log($"需下载替换: {result.ReplaceCount} 个  {FormatBytes(result.ReplaceBytes)}");
        Log($"需下载新增: {result.AddCount} 个  {FormatBytes(result.AddBytes)}");
        if (CompareGameVersion(opt.FromTag, opt.ToTag) > 0)
            Log($"需移除多余: {result.DeleteCount} 个  {FormatBytes(result.DeleteBytes)}  （挪进备份区，不是永久删除）");
        else
            Log($"需移除多余: 0（升级不清理多余文件）");
        Log($"预计下载: {FormatBytes(result.DownloadCompressedBytes)}（官方 CDN 压缩体积；备份区能还原的会跳过）");
        Log($"相对整包可省约: {savePct:F1}%");
        Log("");

        result.ReportPath = Path.Combine(workDir, $"diff-{opt.FromTag}-to-{opt.ToTag}.txt");
        await File.WriteAllLinesAsync(result.ReportPath, plan.Select(p =>
            $"{p.Action}\t{p.Category}\t{p.Path}\t{p.File.Size}\t{p.File.Md5}"), ct).ConfigureAwait(false);
        Log($"明细已写: {result.ReportPath}");

        Progress(new ProgressInfo
        {
            Phase = opt.ApplyToGame ? $"准备{change}…" : "比对完成",
            BytesTotal = result.DownloadCompressedBytes,
            FilesTotal = plan.Count(p => p.Action is "replace" or "add"),
        });

        if (!opt.ApplyToGame)
        {
            Log(CompareGameVersion(opt.FromTag, opt.ToTag) > 0
                ? "仅比对完成。确认后会先把多余挪进备份，再下载缺少的文件。"
                : "仅比对完成。确认后只下载缺少/不对的文件（升级不挪多余）；能从备份还原的优先还原。");
            return result;
        }

        if (plan.Count == 0)
        {
            WriteGameVersion(gameDir, opt.ToTag);
            Log($"本地已与 {opt.ToTag} 一致，已刷新版本标记。");
            Progress(new ProgressInfo { Phase = "完成" });
            return result;
        }

        await ApplyWithResumeAsync(http, gameDir, opt, result, plan, Log, Progress, ct)
            .ConfigureAwait(false);
        return result;
    }

    private static async Task ApplyWithResumeAsync(
        HttpClient http,
        string gameDir,
        Options opt,
        Result result,
        List<PlanItem> plan,
        Action<string> Log,
        Action<ProgressInfo> Progress,
        CancellationToken ct)
    {
        string backupDir = ResolveSessionDir(gameDir, opt.FromTag, opt.ToTag);
        Directory.CreateDirectory(Path.Combine(backupDir, "files"));
        result.BackupDir = backupDir;

        string manifestPath = Path.Combine(backupDir, "backup-manifest.json");
        string donePath = Path.Combine(backupDir, "download-done.txt");
        string statePath = Path.Combine(backupDir, "session-state.json");

        BackupManifest backup;
        var doneSet = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        bool resuming = File.Exists(manifestPath);

        if (resuming)
        {
            backup = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath, ct))
                     ?? new BackupManifest();
            if (File.Exists(donePath))
            {
                foreach (var line in await File.ReadAllLinesAsync(donePath, ct))
                {
                    var t = line.Trim();
                    if (t.Length > 0) doneSet[t] = 1;
                }
            }
            Log($"检测到未完成任务，继续：已完成下载 {doneSet.Count} 个文件");
            Log($"备份区: {backupDir}");
        }
        else
        {
            backup = new BackupManifest
            {
                FromTag = opt.FromTag,
                ToTag = opt.ToTag,
                GameDir = gameDir,
                CreatedAt = DateTime.Now.ToString("o"),
                OriginalGameVersion = ReadGameVersion(gameDir) ?? opt.FromTag,
                DownloadTotalBytes = result.DownloadCompressedBytes,
            };
            string configPath = Path.Combine(gameDir, "config.ini");
            if (File.Exists(configPath))
            {
                File.Copy(configPath, Path.Combine(backupDir, "config.ini"), overwrite: true);
                backup.Entries.Add(new BackupEntry
                {
                    Action = "config",
                    RelativePath = "config.ini",
                    QuarantineRelativePath = "config.ini",
                });
            }
            Log($"新建任务备份区: {backupDir}");
        }

        backup.DownloadTotalBytes = result.DownloadCompressedBytes;
        var quarantined = new HashSet<string>(
            backup.Entries.Where(e => e.Action is "replace" or "delete").Select(e => e.RelativePath),
            StringComparer.OrdinalIgnoreCase);

        // 1) quarantine：Move 进备份，不是永久删除。降版本挪多余+待替换；升级只挪待替换。
        var moveItems = plan.Where(p => p.Action is "delete" or "replace").ToList();
        int moveTotal = moveItems.Count;
        if (moveTotal == 0)
        {
            Log("1/4 无需挪进备份（升级通常只下载；本轮没有待替换/多余文件）");
            Progress(new ProgressInfo { Phase = "无需挪备份", FilesDone = 0, FilesTotal = 0 });
        }
        else
        {
            Progress(new ProgressInfo
            {
                Phase = "挪进备份区（不是删除）…",
                FilesDone = 0,
                FilesTotal = moveTotal,
            });
            Log("1/4 把文件挪进 .client-diff-backup（Move，不是永久删除；已挪过的跳过）…");
            Log($"  待处理约 {moveTotal} 个（多余仅降版本会挪；升级只挪即将被替换的）");
            int moved = await Task.Run(() =>
            {
                int count = 0;
                int processed = 0;
                long lastUi = 0;
                foreach (var item in moveItems)
                {
                    ct.ThrowIfCancellationRequested();
                    processed++;
                    if (quarantined.Contains(item.Path))
                    {
                        ReportMoveProgress();
                        continue;
                    }

                    string src = Path.Combine(gameDir, item.Path.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(src))
                    {
                        ReportMoveProgress();
                        continue;
                    }

                    string qRel = Path.Combine("files", item.Path.Replace('/', Path.DirectorySeparatorChar));
                    string qAbs = Path.Combine(backupDir, qRel);
                    Directory.CreateDirectory(Path.GetDirectoryName(qAbs)!);
                    if (File.Exists(qAbs)) File.Delete(qAbs);
                    File.Move(src, qAbs);
                    backup.Entries.Add(new BackupEntry
                    {
                        Action = item.Action,
                        RelativePath = item.Path,
                        QuarantineRelativePath = qRel.Replace('\\', '/'),
                        ExpectedSize = item.File.Size,
                        ExpectedMd5 = item.File.Md5,
                    });
                    quarantined.Add(item.Path);
                    count++;
                    if (count % 20 == 0) Log($"  已挪进备份 {count} 个…");
                    ReportMoveProgress();

                    void ReportMoveProgress()
                    {
                        long now = Stopwatch.GetTimestamp();
                        if (processed < moveTotal
                            && now - lastUi < Stopwatch.Frequency / 8
                            && processed % 5 != 0)
                            return;
                        lastUi = now;
                        Progress(new ProgressInfo
                        {
                            Phase = "挪进备份区（不是删除）…",
                            FilesDone = processed,
                            FilesTotal = moveTotal,
                            CurrentFile = item.Path,
                        });
                    }
                }

                Progress(new ProgressInfo
                {
                    Phase = "挪进备份区完成",
                    FilesDone = moveTotal,
                    FilesTotal = moveTotal,
                });
                return count;
            }, ct).ConfigureAwait(false);
            Log($"  本轮新挪进备份 {moved} 个（游戏目录里看不到了，但在备份区还在）");
            await SaveManifestAsync(manifestPath, backup, ct).ConfigureAwait(false);
        }

        // 2) download with resume
        var downloadItems = plan.Where(p => p.Action is "replace" or "add").ToList();
        long bytesTotal = downloadItems.Sum(i => i.File.Chunks.Sum(c => c.CompressedSize));
        long bytesDone = 0;
        int filesDone = 0;
        int filesTotal = downloadItems.Count;

        // 续传认定必须 MD5 对上；只比大小会把白屏混装文件当成「已完成」。
        foreach (var item in downloadItems)
        {
            if (!doneSet.ContainsKey(item.Path)) continue;
            string dest = Path.Combine(gameDir, item.Path.Replace('/', Path.DirectorySeparatorChar));
            if (LocalMatchesEntry(dest, item.File))
            {
                bytesDone += item.File.Chunks.Sum(c => c.CompressedSize);
                filesDone++;
            }
            else
            {
                doneSet.TryRemove(item.Path, out _);
            }
        }

        Log("2/4 补齐文件：先从 .client-diff-backup 还原 MD5 对得上的，其余再下官方 CDN；下完立刻验 MD5…");
        Log($"  总计 {FormatBytes(bytesTotal)}，已完成 {FormatBytes(bytesDone)}，剩余 {FormatBytes(Math.Max(0, bytesTotal - bytesDone))}");
        Log($"  文件 {filesDone}/{filesTotal}");

        // 速度采样必须统一用 GetTimestamp；之前混用 ElapsedTicks 会导致从不剪枝、速度暴涨、预计剩余变成 1s。
        var speedWindow = new ConcurrentQueue<(long ticks, long bytes)>();
        long bytesAtSpeedStart = bytesDone;
        long speedStartTicks = Stopwatch.GetTimestamp();
        long lastUiTicks = 0;
        double smoothedSpeed = 0;
        int restoredCount = 0;
        object doneFileLock = new();

        void Report(string? current = null, bool force = false)
        {
            long now = Stopwatch.GetTimestamp();
            if (!force && now - lastUiTicks < Stopwatch.Frequency / 4) return; // ~4 Hz
            lastUiTicks = now;

            // 近 5 秒窗口瞬时速度
            long cut = now - Stopwatch.Frequency * 5;
            while (speedWindow.TryPeek(out var head) && head.ticks < cut)
                speedWindow.TryDequeue(out _);

            long windowBytes = 0;
            long oldest = now;
            int samples = 0;
            foreach (var (t, b) in speedWindow)
            {
                windowBytes += b;
                if (t < oldest) oldest = t;
                samples++;
            }

            double instant = 0;
            if (samples > 0)
            {
                double winSecs = Math.Max(1.0, (now - oldest) / (double)Stopwatch.Frequency);
                instant = windowBytes / winSecs;
            }

            // 全程平均作兜底，避免窗口过短失真
            double elapsed = Math.Max(1.0, (now - speedStartTicks) / (double)Stopwatch.Frequency);
            long sessionBytes = Math.Max(0, Interlocked.Read(ref bytesDone) - bytesAtSpeedStart);
            double average = sessionBytes / elapsed;

            double speed = instant > 0 ? instant : average;
            if (smoothedSpeed <= 0) smoothedSpeed = speed;
            else smoothedSpeed = smoothedSpeed * 0.7 + speed * 0.3;

            // 前 3 秒样本太少时不报夸张速度
            if (elapsed < 3 && samples < 8)
                smoothedSpeed = average;

            Progress(new ProgressInfo
            {
                Phase = "下载并校验 MD5",
                FilesDone = Volatile.Read(ref filesDone),
                FilesTotal = filesTotal,
                BytesDone = Interlocked.Read(ref bytesDone),
                BytesTotal = bytesTotal,
                SpeedBytesPerSec = smoothedSpeed,
                CurrentFile = current,
            });
        }

        Report(force: true);

        using var sem = new SemaphoreSlim(MaxConcurrency);
        var tasks = new List<Task>();
        foreach (var item in downloadItems)
        {
            if (doneSet.ContainsKey(item.Path))
            {
                string existing = Path.Combine(gameDir, item.Path.Replace('/', Path.DirectorySeparatorChar));
                if (LocalMatchesEntry(existing, item.File))
                    continue;
            }

            await sem.WaitAsync(ct);
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    string dest = Path.Combine(gameDir, item.Path.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

                    long fileCompressed = item.File.Chunks.Sum(c => c.CompressedSize);
                    bool restored = TryRestoreFromBackup(gameDir, item.Path, item.File, out string? restoredFrom);
                    if (restored)
                    {
                        int restoredN = Interlocked.Increment(ref restoredCount);
                        Interlocked.Add(ref bytesDone, fileCompressed);
                        speedWindow.Enqueue((Stopwatch.GetTimestamp(), fileCompressed));
                        Report(item.Path, force: true);
                        if (restoredN == 1 || restoredN % 50 == 0)
                            Log($"  [还原] 已从备份还原 {restoredN} 个…  eg. {Path.GetFileName(item.Path)} ← {restoredFrom}");
                    }
                    else
                    {
                        await AssembleFileAsync(http, item, dest, bytes =>
                        {
                            Interlocked.Add(ref bytesDone, bytes);
                            speedWindow.Enqueue((Stopwatch.GetTimestamp(), bytes));
                            Report(item.Path);
                        }, ct);

                        if (!LocalMatchesEntry(dest, item.File))
                        {
                            try { File.Delete(dest); } catch { /* ignore */ }
                            throw new InvalidDataException("下载后 MD5 不匹配: " + item.Path);
                        }
                    }

                    // mark done
                    doneSet[item.Path] = 1;
                    lock (doneFileLock)
                    {
                        File.AppendAllText(donePath, item.Path + Environment.NewLine);
                        if (item.Action == "add" &&
                            backup.Entries.All(e => !(e.Action == "add" &&
                                string.Equals(e.RelativePath, item.Path, StringComparison.OrdinalIgnoreCase))))
                        {
                            backup.Entries.Add(new BackupEntry
                            {
                                Action = "add",
                                RelativePath = item.Path,
                                ExpectedSize = item.File.Size,
                                ExpectedMd5 = item.File.Md5,
                            });
                        }
                    }

                    int n = Interlocked.Increment(ref filesDone);
                    if (n % 10 == 0 || n == filesTotal)
                        Log($"  文件进度 {n}/{filesTotal}  |  {FormatBytes(Interlocked.Read(ref bytesDone))}/{FormatBytes(bytesTotal)}");
                    Report(item.Path, force: true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log($"  失败稍后可续传: {item.Path} — {ex.Message}");
                    throw;
                }
                finally
                {
                    sem.Release();
                }
            }, ct));
        }

        try
        {
            await Task.WhenAll(tasks);
        }
        catch
        {
            await SaveManifestAsync(manifestPath, backup, CancellationToken.None);
            await File.WriteAllTextAsync(statePath, JsonSerializer.Serialize(new
            {
                incomplete = true,
                filesDone,
                filesTotal,
                bytesDone,
                bytesTotal,
                restoredCount,
                updatedAt = DateTime.Now.ToString("o"),
            }, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None);
            Log("");
            if (restoredCount > 0)
                Log($"已从备份还原 {restoredCount} 个文件；其余进度已保存，可续传。");
            Log("下载被中断或出错。进度已保存，重新点「同步到目标版本」即可从断点接着下。");
            throw;
        }

        Report(force: true);
        await SaveManifestAsync(manifestPath, backup, ct);

        // 3) 终检：下载项 + 白屏高发关键文件；不过关绝不标 Completed
        await VerifyAfterDownloadAsync(
            gameDir, result, downloadItems, Log, Progress, ct).ConfigureAwait(false);

        // 4) version
        string changeDone = DescribeVersionChange(opt.FromTag, opt.ToTag);
        Log($"4/4 写入目标版本标记 {opt.ToTag}…");
        WriteGameVersion(gameDir, opt.ToTag);
        backup.Completed = true;
        await SaveManifestAsync(manifestPath, backup, ct);

        string latestPtr = Path.Combine(gameDir, BackupRootName, "LATEST.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(latestPtr)!);
        await File.WriteAllTextAsync(latestPtr, backupDir + Environment.NewLine, ct);
        if (File.Exists(statePath)) File.Delete(statePath);

        Progress(new ProgressInfo
        {
            Phase = "完成（已 MD5 终检）",
            FilesDone = filesTotal,
            FilesTotal = filesTotal,
            BytesDone = bytesTotal,
            BytesTotal = bytesTotal,
            SpeedBytesPerSec = 0,
        });

        Log("");
        Log($"{changeDone}完成：现在是 {opt.ToTag}（下载过程 + 终检均已验 MD5）");
        if (restoredCount > 0)
            Log($"其中从备份还原 {restoredCount} 个，其余从 CDN 下载。");
        if (plan.Any(p => p.Action == "delete"))
            Log($"降版本挪走的多余文件在: {backupDir}（未永久删除，升回去时可自动还原）");
        else
            Log("本轮未挪多余文件（升级只补缺/替换）。");
        Log("中途断了重开点「更新到目标版本」即可续传；备份区有同 MD5 文件会优先还原。");
    }

    /// <summary>
    /// 在 .client-diff-backup 各会话的 files/ 下找与目标 MD5 一致的文件，Move 回游戏目录。
    /// 用于 7.3→7.2 后再升回 7.3：以前挪走的文件直接还原，不必再下 CDN。
    /// </summary>
    private static bool TryRestoreFromBackup(
        string gameDir, string relativePath, FileEntry want, out string? restoredFrom)
    {
        restoredFrom = null;
        string root = Path.Combine(gameDir, BackupRootName);
        if (!Directory.Exists(root)) return false;

        string underFiles = Path.Combine("files", relativePath.Replace('/', Path.DirectorySeparatorChar));
        string dest = Path.Combine(gameDir, relativePath.Replace('/', Path.DirectorySeparatorChar));

        foreach (string session in Directory.EnumerateDirectories(root))
        {
            string candidate = Path.Combine(session, underFiles);
            if (!File.Exists(candidate)) continue;
            if (!LocalMatchesEntry(candidate, want)) continue;

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (File.Exists(dest))
            {
                try { File.Delete(dest); }
                catch { continue; }
            }

            try
            {
                File.Move(candidate, dest);
            }
            catch
            {
                try
                {
                    File.Copy(candidate, dest, overwrite: true);
                    File.Delete(candidate);
                }
                catch
                {
                    continue;
                }
            }

            if (!LocalMatchesEntry(dest, want))
            {
                try { File.Delete(dest); } catch { /* ignore */ }
                continue;
            }

            restoredFrom = Path.GetFileName(session);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 改版本收尾：本批下载文件 + sharedassets0/level0 等关键资源必须全部 MD5 通过，否则抛错且不标完成。
    /// </summary>
    private static async Task VerifyAfterDownloadAsync(
        string gameDir,
        Result result,
        List<PlanItem> downloadItems,
        Action<string> Log,
        Action<ProgressInfo> Progress,
        CancellationToken ct)
    {
        var check = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in downloadItems)
            check[item.Path] = item.File;

        foreach (var (path, file) in result.TargetFiles)
        {
            string norm = "/" + path.Replace('\\', '/').TrimStart('/');
            if (CriticalFileSuffixes.Any(s =>
                    norm.EndsWith(s, StringComparison.OrdinalIgnoreCase)))
                check[path] = file;
        }

        if (check.Count == 0) return;

        Log($"3/4 下载后终检 MD5（{check.Count} 个，含白屏高发文件）…");
        Progress(new ProgressInfo
        {
            Phase = "下载后终检 MD5…",
            FilesDone = 0,
            FilesTotal = check.Count,
        });

        var failures = new ConcurrentBag<(string path, string reason)>();
        int done = 0;
        await Task.Run(() =>
        {
            Parallel.ForEach(
                check,
                new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Min(MaxConcurrency, 4) },
                kv =>
                {
                    ct.ThrowIfCancellationRequested();
                    string local = Path.Combine(gameDir, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(local))
                        failures.Add((kv.Key, "文件不存在"));
                    else if (new FileInfo(local).Length != kv.Value.Size)
                        failures.Add((kv.Key, $"大小不对 {new FileInfo(local).Length}≠{kv.Value.Size}"));
                    else if (!string.Equals(ComputeFileMd5(local), kv.Value.Md5, StringComparison.OrdinalIgnoreCase))
                        failures.Add((kv.Key, "MD5 不匹配"));

                    int n = Interlocked.Increment(ref done);
                    if (n % 20 == 0 || n == check.Count)
                        Progress(new ProgressInfo
                        {
                            Phase = "下载后终检 MD5…",
                            FilesDone = n,
                            FilesTotal = check.Count,
                            CurrentFile = kv.Key,
                        });
                });
        }, ct).ConfigureAwait(false);

        if (failures.IsEmpty)
        {
            Log("  终检通过：本批下载与关键资源 MD5 全部正确。");
            Progress(new ProgressInfo
            {
                Phase = "终检通过",
                FilesDone = check.Count,
                FilesTotal = check.Count,
            });
            return;
        }

        foreach (var (path, reason) in failures.Take(20))
            Log($"  终检失败: {path} — {reason}");
        if (failures.Count > 20)
            Log($"  …其余 {failures.Count - 20} 个略");

        throw new InvalidDataException(
            $"下载后 MD5 终检失败 {failures.Count} 个文件，未标记完成。" +
            "请再点「更新到目标版本」或「校验修复（白屏用）」继续修，不必整包重下。");
    }

    private static async Task SaveManifestAsync(string path, BackupManifest backup, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true });
        string tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, json, ct);
        File.Copy(tmp, path, overwrite: true);
        File.Delete(tmp);
    }

    public static bool HasIncompleteSession(string gameDir, string fromTag, string toTag)
    {
        try
        {
            gameDir = EnsureGameDir(NormalizeGameDir(gameDir));
            string session = ResolveSessionDir(gameDir, fromTag, toTag, createIfMissing: false);
            if (string.IsNullOrEmpty(session)) return false;
            string manifest = Path.Combine(session, "backup-manifest.json");
            if (!File.Exists(manifest))
            {
                // 旧版只挪了文件、还没写清单：只要同版本备份目录存在也算可续
                return Directory.Exists(session);
            }
            var bak = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifest));
            return bak == null || !bak.Completed;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveSessionDir(string gameDir, string fromTag, string toTag, bool createIfMissing = true)
    {
        string root = Path.Combine(gameDir, BackupRootName);
        string preferred = Path.Combine(root, $"session_{Sanitize(fromTag)}_to_{Sanitize(toTag)}");

        if (File.Exists(Path.Combine(preferred, "backup-manifest.json")) ||
            File.Exists(Path.Combine(preferred, "download-done.txt")))
            return preferred;

        // 兼容旧版时间戳目录：7.3.0_to_7.2.0_yyyyMMdd-HHmmss
        if (Directory.Exists(root))
        {
            string prefix = $"{fromTag}_to_{toTag}";
            var legacy = Directory.GetDirectories(root)
                .Where(d =>
                {
                    string name = Path.GetFileName(d);
                    return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                           || name.Equals($"session_{Sanitize(fromTag)}_to_{Sanitize(toTag)}",
                               StringComparison.OrdinalIgnoreCase);
                })
                .OrderByDescending(d => Directory.GetLastWriteTimeUtc(d))
                .FirstOrDefault();
            if (legacy != null)
                return legacy;
        }

        if (!createIfMissing) return preferred;
        Directory.CreateDirectory(preferred);
        return preferred;
    }

    /// <summary>
    /// 按官方目标版清单校验本地文件（缺/大小/MD5 不对则重下），用于救回损坏或混装客户端。
    /// </summary>
    public static Task RepairToVersionAsync(Options opt) =>
        SyncToVersionAsync(opt, requireExistingClient: true, sessionKind: "repair");

    /// <summary>
    /// 下载官方完整客户端到指定目录（必须是尚未装好客户端的目录；支持断点续传）。
    /// </summary>
    public static Task DownloadClientAsync(Options opt) =>
        SyncToVersionAsync(opt, requireExistingClient: false, sessionKind: "download");

    public sealed class DownloadEstimate
    {
        public string Tag { get; init; } = "";
        public long CompressedBytes { get; init; }
        public long UncompressedBytes { get; init; }
        public int FileCount { get; init; }
        public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();
    }

    /// <summary>拉取官方清单，估算整包下载/占用体积（不含已装好客户端的校验）。</summary>
    public static async Task<DownloadEstimate> EstimateDownloadAsync(
        string toTag, string categories, CancellationToken ct = default)
    {
        toTag = NormalizeTag(toTag) ?? throw new InvalidOperationException($"目标版本无效: {toTag}");
        var cats = categories
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (cats.Count == 0) cats.Add("game");
        if (!cats.Contains("game")) cats.Add("game");

        using var http = CreateHttp();
        var (packageId, password) = await GetBranchAsync(http, GameRegion.CN, ct).ConfigureAwait(false);
        var build = await GetBuildAsync(http, GameRegion.CN, packageId, password, toTag, ct).ConfigureAwait(false);

        long compressed = 0;
        long uncompressed = 0;
        int files = 0;
        var used = new List<string>();
        foreach (var field in cats)
        {
            ct.ThrowIfCancellationRequested();
            var res = FindResource(build, field);
            if (res == null) continue;
            var map = await LoadFileMapAsync(http, res, ct).ConfigureAwait(false);
            files += map.Count;
            compressed += map.Values.Sum(f => f.Chunks.Sum(c => c.CompressedSize));
            uncompressed += map.Values.Sum(f => f.Size);
            used.Add(field);
        }

        return new DownloadEstimate
        {
            Tag = toTag,
            CompressedBytes = compressed,
            UncompressedBytes = uncompressed,
            FileCount = files,
            Categories = used,
        };
    }

    public static long GetDriveFreeBytes(string path)
    {
        string full = Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? "." : path);
        string root = Path.GetPathRoot(full)
                      ?? throw new InvalidOperationException("无法识别磁盘: " + path);
        var drive = new DriveInfo(root);
        if (!drive.IsReady)
            throw new InvalidOperationException("磁盘未就绪: " + root);
        return drive.AvailableFreeSpace;
    }

    /// <summary>
    /// 在基路径旁找一个还没有装好客户端的目录：GenshinImpact-7.2.0、GenshinImpact-7.2.0-2…
    /// 未装完的断点目录（没有完整客户端）可继续用。
    /// </summary>
    public static string AllocateFreeDownloadDir(string preferredDir)
    {
        preferredDir = Path.GetFullPath(preferredDir.Trim());
        if (FindGameRoot(preferredDir) == null)
            return preferredDir;

        string? parent = Path.GetDirectoryName(preferredDir);
        string name = Path.GetFileName(preferredDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(parent) || string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("无法为下载生成新目录: " + preferredDir);

        // 最后一段是纯数字时剥掉（GenshinImpact-7.2.0-2 → GenshinImpact-7.2.0）
        string baseName = name;
        int dash = name.LastIndexOf('-');
        if (dash > 0 && name[(dash + 1)..].All(char.IsDigit))
            baseName = name[..dash];

        for (int i = 2; i < 1000; i++)
        {
            string candidate = Path.Combine(parent, $"{baseName}-{i}");
            if (FindGameRoot(candidate) != null) continue;
            if (!Directory.Exists(candidate))
                return candidate;
            if (!Directory.EnumerateFileSystemEntries(candidate).Any())
                return candidate;
        }

        return Path.Combine(parent, $"{baseName}-{DateTime.Now:yyyyMMdd-HHmmss}");
    }

    private static async Task SyncToVersionAsync(Options opt, bool requireExistingClient, string sessionKind)
    {
        void Log(string msg) => opt.Log?.Invoke(msg);
        void Progress(ProgressInfo p) => opt.Progress?.Invoke(p);
        var ct = opt.CancellationToken;

        string toTag = NormalizeTag(opt.ToTag)
            ?? throw new InvalidOperationException($"目标版本无效: {opt.ToTag}");
        var categories = opt.Categories
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (categories.Count == 0) categories.Add("game");
        if (!categories.Contains("game"))
            categories.Add("game");

        string gameDir = NormalizeGameDir(opt.GameDir);
        if (requireExistingClient)
            gameDir = EnsureGameDir(gameDir);
        else
        {
            if (string.IsNullOrWhiteSpace(gameDir))
                throw new InvalidOperationException("请指定下载目录");
            Directory.CreateDirectory(gameDir);
            string? existing = FindGameRoot(gameDir);
            // 已装好客户端的目录禁止再「下载」；未装完（无 config.ini+exe）仍可续传。
            if (existing != null)
            {
                string? localVer = ReadGameVersion(existing) ?? "未知";
                throw new InvalidOperationException(
                    $"下载目录已有客户端（{localVer}），不能再往这里下载。" +
                    $"请换空文件夹，或使用程序自动生成的新目录。");
            }
        }

        using var http = CreateHttp();
        string modeLabel = requireExistingClient ? "修复" : "下载";
        Log($"{modeLabel}模式：对齐官方 {toTag}");
        Log($"游戏目录={gameDir}");
        Log($"分类={string.Join(",", categories)}");

        Progress(new ProgressInfo { Phase = "拉取官方清单…" });
        var (packageId, password) = await GetBranchAsync(http, GameRegion.CN, ct).ConfigureAwait(false);
        var build = await GetBuildAsync(http, GameRegion.CN, packageId, password, toTag, ct).ConfigureAwait(false);

        var plan = new List<PlanItem>();
        int okCount = 0;
        long needCompressed = 0;
        long fullCompressed = 0;

        foreach (var field in categories)
        {
            ct.ThrowIfCancellationRequested();
            var res = FindResource(build, field);
            if (res == null)
            {
                Log($"[跳过] 分类 {field} 不存在");
                continue;
            }

            string chunkPrefix = (res.ChunkDownload?.UrlPrefix ?? "").TrimEnd('/');
            if (string.IsNullOrEmpty(chunkPrefix))
                throw new InvalidOperationException($"分类 {field} 缺少 chunk_download.url_prefix");

            var files = await LoadFileMapAsync(http, res, ct).ConfigureAwait(false);
            long catCompressed = files.Values.Sum(f => f.Chunks.Sum(c => c.CompressedSize));
            fullCompressed += catCompressed;
            Log($"分类 {field}: 官方 {files.Count} 个文件，整包约 {FormatBytes(catCompressed)}，开始校验…");

            int checkedFiles = 0;
            foreach (var (path, file) in files)
            {
                ct.ThrowIfCancellationRequested();
                checkedFiles++;
                if (checkedFiles % 50 == 0 || checkedFiles == files.Count)
                    Progress(new ProgressInfo
                    {
                        Phase = $"校验中 {checkedFiles}/{files.Count}",
                        FilesDone = checkedFiles,
                        FilesTotal = files.Count,
                        CurrentFile = path,
                    });

                string local = Path.Combine(gameDir, path.Replace('/', Path.DirectorySeparatorChar));
                // 版本间常有「同大小不同 MD5」（Unity assets / Plugins）。只比大小会留下白屏混装。
                bool need = !File.Exists(local)
                    || new FileInfo(local).Length != file.Size
                    || !string.Equals(ComputeFileMd5(local), file.Md5, StringComparison.OrdinalIgnoreCase);

                if (need)
                {
                    plan.Add(new PlanItem(sessionKind, field, path, file, chunkPrefix));
                    needCompressed += file.Chunks.Sum(c => c.CompressedSize);
                }
                else okCount++;
            }
        }

        Log($"======== 校验结果 ========");
        Log($"完好: {okCount}  需{modeLabel}: {plan.Count}  约下载 {FormatBytes(needCompressed)}（清单合计 {FormatBytes(fullCompressed)}）");
        if (plan.Count == 0)
        {
            WriteGameVersion(gameDir, toTag);
            Log($"本地已与官方 {toTag} 一致，已刷新版本标记。");
            Progress(new ProgressInfo { Phase = "完成", FilesTotal = 0, FilesDone = 0 });
            return;
        }

        string sessionDir = Path.Combine(gameDir, BackupRootName, $"{sessionKind}_to_{Sanitize(toTag)}");
        Directory.CreateDirectory(sessionDir);
        string donePath = Path.Combine(sessionDir, "download-done.txt");
        var doneSet = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(donePath))
        {
            foreach (var line in await File.ReadAllLinesAsync(donePath, ct).ConfigureAwait(false))
            {
                var t = line.Trim();
                if (t.Length > 0) doneSet[t] = 1;
            }
            Log($"续传：已记录完成 {doneSet.Count} 个");
        }

        long bytesTotal = needCompressed;
        long bytesDone = 0;
        int filesDone = 0;
        int filesTotal = plan.Count;

        foreach (var item in plan)
        {
            if (!doneSet.ContainsKey(item.Path)) continue;
            string dest = Path.Combine(gameDir, item.Path.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(dest)
                && new FileInfo(dest).Length == item.File.Size
                && string.Equals(ComputeFileMd5(dest), item.File.Md5, StringComparison.OrdinalIgnoreCase))
            {
                bytesDone += item.File.Chunks.Sum(c => c.CompressedSize);
                filesDone++;
            }
            else doneSet.TryRemove(item.Path, out _);
        }

        Log($"开始{modeLabel}下载：{FormatBytes(bytesTotal)}，{filesDone}/{filesTotal} 已跳过");
        var speedWindow = new ConcurrentQueue<(long ticks, long bytes)>();
        long bytesAtSpeedStart = bytesDone;
        long speedStartTicks = Stopwatch.GetTimestamp();
        long lastUiTicks = 0;
        double smoothedSpeed = 0;
        object doneFileLock = new();

        void Report(string? current = null, bool force = false)
        {
            long now = Stopwatch.GetTimestamp();
            if (!force && now - lastUiTicks < Stopwatch.Frequency / 4) return;
            lastUiTicks = now;
            long cut = now - Stopwatch.Frequency * 5;
            while (speedWindow.TryPeek(out var head) && head.ticks < cut)
                speedWindow.TryDequeue(out _);
            long windowBytes = 0;
            long oldest = now;
            int samples = 0;
            foreach (var (t, b) in speedWindow)
            {
                windowBytes += b;
                if (t < oldest) oldest = t;
                samples++;
            }
            double instant = samples > 0
                ? windowBytes / Math.Max(1.0, (now - oldest) / (double)Stopwatch.Frequency)
                : 0;
            double elapsed = Math.Max(1.0, (now - speedStartTicks) / (double)Stopwatch.Frequency);
            double average = Math.Max(0, Interlocked.Read(ref bytesDone) - bytesAtSpeedStart) / elapsed;
            double speed = instant > 0 ? instant : average;
            if (smoothedSpeed <= 0) smoothedSpeed = speed;
            else smoothedSpeed = smoothedSpeed * 0.7 + speed * 0.3;
            if (elapsed < 3 && samples < 8) smoothedSpeed = average;
            Progress(new ProgressInfo
            {
                Phase = $"{modeLabel}下载中",
                FilesDone = Volatile.Read(ref filesDone),
                FilesTotal = filesTotal,
                BytesDone = Interlocked.Read(ref bytesDone),
                BytesTotal = bytesTotal,
                SpeedBytesPerSec = smoothedSpeed,
                CurrentFile = current,
            });
        }

        Report(force: true);
        using var sem = new SemaphoreSlim(MaxConcurrency);
        var tasks = new List<Task>();
        foreach (var item in plan)
        {
            if (doneSet.ContainsKey(item.Path)) continue;
            await sem.WaitAsync(ct).ConfigureAwait(false);
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    string dest = Path.Combine(gameDir, item.Path.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    await AssembleFileAsync(http, item, dest, bytes =>
                    {
                        Interlocked.Add(ref bytesDone, bytes);
                        speedWindow.Enqueue((Stopwatch.GetTimestamp(), bytes));
                        Report(item.Path);
                    }, ct).ConfigureAwait(false);

                    if (!LocalMatchesEntry(dest, item.File))
                    {
                        try { File.Delete(dest); } catch { /* ignore */ }
                        throw new InvalidDataException("下载后 MD5 不匹配: " + item.Path);
                    }

                    doneSet[item.Path] = 1;
                    lock (doneFileLock)
                        File.AppendAllText(donePath, item.Path + Environment.NewLine);

                    int n = Interlocked.Increment(ref filesDone);
                    if (n % 10 == 0 || n == filesTotal)
                        Log($"  {modeLabel}进度 {n}/{filesTotal}  |  {FormatBytes(Interlocked.Read(ref bytesDone))}/{FormatBytes(bytesTotal)}");
                    Report(item.Path, force: true);
                }
                finally
                {
                    sem.Release();
                }
            }, ct));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);

        Log($"{modeLabel}后终检本批 {plan.Count} 个文件 MD5…");
        Progress(new ProgressInfo
        {
            Phase = $"{modeLabel}后终检 MD5…",
            FilesDone = 0,
            FilesTotal = plan.Count,
        });
        var repairFails = new List<string>();
        int checkedN = 0;
        foreach (var item in plan)
        {
            ct.ThrowIfCancellationRequested();
            string dest = Path.Combine(gameDir, item.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!LocalMatchesEntry(dest, item.File))
                repairFails.Add(item.Path);
            checkedN++;
            if (checkedN % 20 == 0 || checkedN == plan.Count)
                Progress(new ProgressInfo
                {
                    Phase = $"{modeLabel}后终检 MD5…",
                    FilesDone = checkedN,
                    FilesTotal = plan.Count,
                    CurrentFile = item.Path,
                });
        }

        if (repairFails.Count > 0)
        {
            foreach (var p in repairFails.Take(15))
                Log($"  终检失败: {p}");
            throw new InvalidDataException(
                $"{modeLabel}后 MD5 终检失败 {repairFails.Count} 个文件。请再点「校验修复」继续，不必整包重下。");
        }

        WriteGameVersion(gameDir, toTag);
        Log($"{modeLabel}完成，已对齐官方 {toTag}（下载 + 终检 MD5 均通过）。");
        Progress(new ProgressInfo
        {
            Phase = "完成（已 MD5 终检）",
            FilesDone = filesTotal,
            FilesTotal = filesTotal,
            BytesDone = bytesTotal,
            BytesTotal = bytesTotal,
        });
    }


    public static string? FindGameRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            path = NormalizeGameDir(path);
        }
        catch (Exception)
        {
            return null;
        }

        if (IsGameDir(path)) return path;
        string child = Path.Combine(path, "Genshin Impact Game");
        if (IsGameDir(child)) return child;
        string parent = Directory.GetParent(path)?.FullName ?? "";
        if (!string.IsNullOrEmpty(parent) && IsGameDir(parent)) return parent;
        return null;
    }

    public static bool IsGameDir(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        bool cn = File.Exists(Path.Combine(path, CnExe))
                  && Directory.Exists(Path.Combine(path, CnDataFolder));
        bool os = File.Exists(Path.Combine(path, OsExe))
                  && Directory.Exists(Path.Combine(path, OsDataFolder));
        // config.ini 可缺，转服/识别时会按 APMConfig 自动补。
        return cn || os;
    }

    /// <summary>
    /// 缺少 config.ini 时按区服 + APMConfig 版本自动补一份；已存在则不动。
    /// 返回是否新建了文件。
    /// </summary>
    public static bool EnsureConfigIni(string gameDir, GameRegion? regionHint = null)
    {
        gameDir = NormalizeGameDir(gameDir);
        string config = Path.Combine(gameDir, "config.ini");
        if (File.Exists(config)) return false;

        var region = regionHint ?? DetectRegion(gameDir) ?? GameRegion.CN;
        string version = ReadInstalledVersion(gameDir) ?? "0.0.0";
        File.WriteAllText(config, BuildDefaultConfigIni(region, version), Encoding.UTF8);
        return true;
    }

    private static string BuildDefaultConfigIni(GameRegion region, string version)
    {
        version = NormalizeTag(version) ?? version.Trim();
        string cps = region == GameRegion.OS ? "hoyoverse" : "mihoyo";
        string uapc = region == GameRegion.OS
            ? "{\"hk4e_global\": {\"uapc\": \"\"}, \"hyp\": {\"ua\": \"pc\"}}"
            : "{\"hk4e_cn\": {\"uapc\": \"\"}, \"hyp\": {\"ua\": \"pc\"}}";
        return "[General]" + Environment.NewLine
               + "game_version=" + version + Environment.NewLine
               + "channel=1" + Environment.NewLine
               + "sub_channel=0" + Environment.NewLine
               + "cps=" + cps + Environment.NewLine
               + "uapc=" + uapc + Environment.NewLine
               + "downloading_mode=" + Environment.NewLine;
    }

    public static string? ReadGameVersion(string gameDir)
    {
        string config = Path.Combine(gameDir, "config.ini");
        if (!File.Exists(config)) return null;
        foreach (var line in File.ReadLines(config))
        {
            var t = line.Trim();
            if (t.StartsWith("game_version=", StringComparison.OrdinalIgnoreCase))
                return t["game_version=".Length..].Trim();
        }
        return null;
    }

    public static void WriteGameVersion(string gameDir, string version)
    {
        version = NormalizeTag(version) ?? version.Trim();
        string config = Path.Combine(gameDir, "config.ini");
        if (!File.Exists(config))
        {
            var region = DetectRegion(gameDir) ?? GameRegion.CN;
            File.WriteAllText(config, BuildDefaultConfigIni(region, version), Encoding.UTF8);
        }
        else
        {
            var lines = File.ReadAllLines(config).ToList();
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                if (!lines[i].TrimStart().StartsWith("game_version=", StringComparison.OrdinalIgnoreCase)) continue;
                lines[i] = $"game_version={version}";
                found = true;
                break;
            }
            if (!found) lines.Add($"game_version={version}");
            File.WriteAllLines(config, lines);
        }

        // Chiori / 官方启动器认的是 APMConfig.json 的 app_version，不是只看 config.ini。
        WriteApmConfigVersion(gameDir, version);
    }

    private static void WriteApmConfigVersion(string gameDir, string version)
    {
        version = NormalizeTag(version) ?? version.Trim();
        string prefix = DetectRegion(gameDir) == GameRegion.OS ? "OSRELWin" : "CNRELWin";
        foreach (string dataFolder in new[] { CnDataFolder, OsDataFolder })
        {
            string path = Path.Combine(gameDir, dataFolder, "StreamingAssets", "APMConfig.json");
            if (!File.Exists(path)) continue;

            string text = File.ReadAllText(path);
            string updated = System.Text.RegularExpressions.Regex.Replace(
                text,
                @"""app_version""\s*:\s*""[^""]*""",
                $"\"app_version\":\"{prefix}{version}\"");
            if (!string.Equals(text, updated, StringComparison.Ordinal))
                File.WriteAllText(path, updated);
            return;
        }
    }

    public static GameRegion? DetectRegion(string gameDir)
    {
        gameDir = NormalizeGameDir(gameDir);
        string? area = ReadApmArea(gameDir);
        if (string.Equals(area, "cn", StringComparison.OrdinalIgnoreCase))
            return GameRegion.CN;
        if (string.Equals(area, "os", StringComparison.OrdinalIgnoreCase)
            || string.Equals(area, "global", StringComparison.OrdinalIgnoreCase))
            return GameRegion.OS;

        bool cn = File.Exists(Path.Combine(gameDir, CnExe)) && Directory.Exists(Path.Combine(gameDir, CnDataFolder));
        bool os = File.Exists(Path.Combine(gameDir, OsExe)) && Directory.Exists(Path.Combine(gameDir, OsDataFolder));
        if (cn && !os) return GameRegion.CN;
        if (os && !cn) return GameRegion.OS;
        return null;
    }

    public static string RegionDisplayName(GameRegion region) =>
        region == GameRegion.OS ? "国际服" : "国服";

    public static string? ReadApmArea(string gameDir)
    {
        foreach (string dataFolder in new[] { CnDataFolder, OsDataFolder })
        {
            string path = Path.Combine(gameDir, dataFolder, "StreamingAssets", "APMConfig.json");
            if (!File.Exists(path)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("area", out var area))
                    return area.GetString();
            }
            catch
            {
                // ignore bad json
            }
        }
        return null;
    }

    public static string? ReadInstalledVersion(string gameDir)
    {
        foreach (string dataFolder in new[] { CnDataFolder, OsDataFolder })
        {
            string path = Path.Combine(gameDir, dataFolder, "StreamingAssets", "APMConfig.json");
            if (!File.Exists(path)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("app_version", out var ver))
                {
                    string? raw = ver.GetString();
                    string? tag = NormalizeTag(raw);
                    if (tag != null) return tag;
                }
            }
            catch
            {
                // ignore
            }
        }
        return NormalizeTag(ReadGameVersion(gameDir));
    }

    private static string Sanitize(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            s = s.Replace(c, '_');
        return s.Replace('.', '_');
    }

    /// <summary>
    /// 官方 getBuild 的 tag 必须是三位版本号（如 6.6.0）；6.6 / v6.6 / OSRELWin7.3.0 会归一成 7.3.0。
    /// </summary>
    internal static string? NormalizeTag(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        ReadOnlySpan<char> text = value.AsSpan().Trim();
        if (text.Length > 0 && (text[0] is 'v' or 'V'))
            text = text[1..];

        // APMConfig 常是 CNRELWin7.3.0 / OSRELWin7.3.0，先跳到第一位数字。
        int start = 0;
        while (start < text.Length && text[start] is not (>= '0' and <= '9'))
            start++;
        if (start >= text.Length)
            return null;
        text = text[start..];

        int length = 0;
        while (length < text.Length && (text[length] is >= '0' and <= '9' || text[length] == '.'))
            length++;
        if (length == 0)
            return null;

        if (!Version.TryParse(text[..length], out var version) || version.Major <= 0)
            return null;

        return new Version(version.Major, Math.Max(version.Minor, 0), Math.Max(version.Build, 0)).ToString(3);
    }

    private static string NormalizeGameDir(string path) =>
        Path.GetFullPath(path.Trim().TrimEnd('\\', '/'));

    private static string EnsureGameDir(string path)
    {
        string? root = FindGameRoot(path);
        if (root == null)
            throw new InvalidOperationException(
                "不是有效客户端目录（需要 YuanShen.exe/GenshinImpact.exe 及对应 Data 目录）: " + path);
        EnsureConfigIni(root);
        return root;
    }

    private static HttpClient CreateHttp()
    {
        // 系统代理常指向已挂的本地端口（如 127.0.0.1:6898），会直接打挂拉取。
        var handler = new HttpClientHandler { UseProxy = false };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ClientDiffDemo/1.2");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
        return http;
    }

    private static async Task<(string packageId, string password)> GetBranchAsync(
        HttpClient http, GameRegion region, CancellationToken ct)
    {
        var ep = EndpointsFor(region);
        string url = $"{ep.BranchApi}?game_ids[]={ep.GameId}&launcher_id={ep.LauncherId}";
        using var resp = await http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var doc = await JsonSerializer.DeserializeAsync<BranchResponse>(stream, cancellationToken: ct)
                  ?? throw new InvalidOperationException("分支响应为空");
        var main = doc.Data?.GameBranches?.FirstOrDefault()?.Main
                   ?? throw new InvalidOperationException("没有 main 分支");
        if (string.IsNullOrWhiteSpace(main.PackageId) || string.IsNullOrWhiteSpace(main.Password))
            throw new InvalidOperationException("package_id/password 为空");
        return (main.PackageId, main.Password);
    }

    private static async Task<BuildResponse> GetBuildAsync(
        HttpClient http, GameRegion region, string packageId, string password, string tag, CancellationToken ct)
    {
        var ep = EndpointsFor(region);
        string url = $"{ep.GetBuild}?branch=main" +
                     $"&package_id={Uri.EscapeDataString(packageId)}" +
                     $"&password={Uri.EscapeDataString(password)}" +
                     $"&plat_app={Uri.EscapeDataString(ep.PlatApp)}" +
                     $"&tag={Uri.EscapeDataString(tag)}";
        using var resp = await http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var build = await JsonSerializer.DeserializeAsync<BuildResponse>(stream, cancellationToken: ct)
                    ?? throw new InvalidOperationException("构建响应为空");
        if (build.RetCode != 0)
            throw new InvalidOperationException($"getBuild 失败 ret={build.RetCode} msg={build.Message}");
        if (!string.Equals(build.Data?.Tag, tag, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"请求 {tag} 但返回 {build.Data?.Tag}");
        return build;
    }

    /// <summary>
    /// 国服 ↔ 国际服：下载目标区一小批区服文件，替换后重命名 Data 目录与 exe。
    /// </summary>
    public static async Task SwitchRegionAsync(Options opt, GameRegion targetRegion)
    {
        void Log(string msg) => opt.Log?.Invoke(msg);
        void Progress(ProgressInfo p) => opt.Progress?.Invoke(p);
        var ct = opt.CancellationToken;

        string gameDir = EnsureGameDir(NormalizeGameDir(opt.GameDir));
        if (EnsureConfigIni(gameDir))
            Log("缺少 config.ini，已按 APMConfig / 区服自动补全");

        var current = DetectRegion(gameDir)
                      ?? throw new InvalidOperationException("无法识别当前是国服还是国际服（看 APMConfig.area / exe）");
        if (current == targetRegion)
            throw new InvalidOperationException($"客户端已经是{RegionDisplayName(targetRegion)}，无需转换");

        string version = ReadInstalledVersion(gameDir)
                         ?? throw new InvalidOperationException("读不到客户端版本（APMConfig / config.ini）");
        string currentData = DataFolderFor(current);
        string targetData = DataFolderFor(targetRegion);
        string currentExe = ExeFor(current);
        string targetExe = ExeFor(targetRegion);

        Log($"转服：{RegionDisplayName(current)} → {RegionDisplayName(targetRegion)}");
        Log($"游戏目录={gameDir}");
        Log($"版本={version}");

        Progress(new ProgressInfo { Phase = "拉取目标区服清单…" });
        using var http = CreateHttp();
        var (packageId, password) = await GetBranchAsync(http, targetRegion, ct).ConfigureAwait(false);
        var build = await GetBuildAsync(http, targetRegion, packageId, password, version, ct).ConfigureAwait(false);
        var res = FindResource(build, "game")
                  ?? throw new InvalidOperationException("目标区服缺少 game 分类");
        string chunkPrefix = (res.ChunkDownload?.UrlPrefix ?? "").TrimEnd('/');
        if (string.IsNullOrEmpty(chunkPrefix))
            throw new InvalidOperationException("缺少 chunk_download.url_prefix");

        var allFiles = await LoadFileMapAsync(http, res, ct).ConfigureAwait(false);
        var wanted = FilterSwitchFiles(allFiles, targetRegion);
        if (wanted.Count == 0)
            throw new InvalidOperationException("目标区服清单里找不到转服所需文件");

        long needCompressed = wanted.Sum(f => f.Chunks.Sum(c => c.CompressedSize));
        Log($"需下载 {wanted.Count} 个区服文件，约 {FormatBytes(needCompressed)}");

        string sessionDir = Path.Combine(gameDir, BackupRootName, $"switch_to_{targetRegion}_{Sanitize(version)}");
        string cacheDir = Path.Combine(sessionDir, "cache");
        string backupDir = Path.Combine(sessionDir, "backup");
        Directory.CreateDirectory(cacheDir);
        Directory.CreateDirectory(backupDir);

        long bytesDone = 0;
        long bytesTotal = needCompressed;
        int filesDone = 0;
        int filesTotal = wanted.Count;
        int cacheHits = 0;
        var speedWindow = new ConcurrentQueue<(long ticks, long bytes)>();
        long speedStartTicks = Stopwatch.GetTimestamp();
        long bytesAtSpeedStart = 0;
        long lastUiTicks = 0;
        double smoothedSpeed = 0;

        void Report(string? currentFile = null, bool force = false)
        {
            long now = Stopwatch.GetTimestamp();
            if (!force && now - lastUiTicks < Stopwatch.Frequency / 4) return;
            lastUiTicks = now;
            long cut = now - Stopwatch.Frequency * 5;
            while (speedWindow.TryPeek(out var head) && head.ticks < cut)
                speedWindow.TryDequeue(out _);
            long windowBytes = 0;
            long oldest = now;
            int samples = 0;
            foreach (var (t, b) in speedWindow)
            {
                windowBytes += b;
                if (t < oldest) oldest = t;
                samples++;
            }
            double instant = samples > 0
                ? windowBytes / Math.Max(1.0, (now - oldest) / (double)Stopwatch.Frequency)
                : 0;
            double elapsed = Math.Max(1.0, (now - speedStartTicks) / (double)Stopwatch.Frequency);
            double average = Math.Max(0, Interlocked.Read(ref bytesDone) - bytesAtSpeedStart) / elapsed;
            double speed = instant > 0 ? instant : average;
            if (smoothedSpeed <= 0) smoothedSpeed = speed;
            else smoothedSpeed = smoothedSpeed * 0.7 + speed * 0.3;
            Progress(new ProgressInfo
            {
                Phase = "转服下载中",
                FilesDone = Volatile.Read(ref filesDone),
                FilesTotal = filesTotal,
                BytesDone = Interlocked.Read(ref bytesDone),
                BytesTotal = bytesTotal,
                SpeedBytesPerSec = smoothedSpeed,
                CurrentFile = currentFile,
            });
        }

        Report(force: true);
        using (var sem = new SemaphoreSlim(MaxConcurrency))
        {
            var tasks = new List<Task>();
            foreach (var file in wanted)
            {
                await sem.WaitAsync(ct).ConfigureAwait(false);
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        string dest = Path.Combine(cacheDir, file.Path.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(dest)
                            && new FileInfo(dest).Length == file.Size
                            && string.Equals(ComputeFileMd5(dest), file.Md5, StringComparison.OrdinalIgnoreCase))
                        {
                            Interlocked.Add(ref bytesDone, file.Chunks.Sum(c => c.CompressedSize));
                            Interlocked.Increment(ref filesDone);
                            Interlocked.Increment(ref cacheHits);
                            Report(file.Path, force: true);
                            return;
                        }

                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        var item = new PlanItem("switch", "game", file.Path, file, chunkPrefix);
                        await AssembleFileAsync(http, item, dest, bytes =>
                        {
                            Interlocked.Add(ref bytesDone, bytes);
                            speedWindow.Enqueue((Stopwatch.GetTimestamp(), bytes));
                            Report(file.Path);
                        }, ct).ConfigureAwait(false);

                        if (!string.Equals(ComputeFileMd5(dest), file.Md5, StringComparison.OrdinalIgnoreCase))
                        {
                            File.Delete(dest);
                            throw new InvalidDataException("转服文件 MD5 不匹配: " + file.Path);
                        }

                        int n = Interlocked.Increment(ref filesDone);
                        if (n % 5 == 0 || n == filesTotal)
                            Log($"  转服下载 {n}/{filesTotal}");
                        Report(file.Path, force: true);
                    }
                    finally
                    {
                        sem.Release();
                    }
                }, ct));
            }
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        if (cacheHits > 0)
            Log($"缓存命中 {cacheHits}/{filesTotal}，跳过下载；同版本再转会很快。");
        else
            Log($"首次拉取该方向区服包（{filesTotal} 个文件）；下次同版本再转可走缓存。");

        Progress(new ProgressInfo { Phase = "替换区服文件…", FilesDone = filesTotal, FilesTotal = filesTotal });
        Log("开始替换本地区服文件…");

        foreach (var rootFile in SwitchRootFiles)
        {
            ct.ThrowIfCancellationRequested();
            string src = Path.Combine(cacheDir, rootFile);
            if (!File.Exists(src)) continue;
            string dest = Path.Combine(gameDir, rootFile);
            BackupThenCopy(src, dest, backupDir, gameDir);
            Log($"  已替换: {rootFile}");
        }

        foreach (var rel in SwitchDataFiles)
        {
            ct.ThrowIfCancellationRequested();
            string src = Path.Combine(cacheDir, targetData, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(src)) continue;
            string dest = Path.Combine(gameDir, currentData, rel.Replace('/', Path.DirectorySeparatorChar));
            BackupThenCopy(src, dest, backupDir, gameDir);
            Log($"  已替换: {rel}");
        }

        string exeSrc = Path.Combine(cacheDir, targetExe);
        if (!File.Exists(exeSrc))
            throw new InvalidOperationException("缓存里缺少目标 exe: " + targetExe);
        string exeDest = Path.Combine(gameDir, targetExe);
        BackupThenCopy(exeSrc, exeDest, backupDir, gameDir);
        Log($"  已添加: {targetExe}");

        Progress(new ProgressInfo { Phase = "重命名 Data 目录…" });
        string fromDataPath = Path.Combine(gameDir, currentData);
        string toDataPath = Path.Combine(gameDir, targetData);
        if (!Directory.Exists(fromDataPath))
            throw new InvalidOperationException("找不到 Data 目录: " + currentData);
        if (Directory.Exists(toDataPath))
        {
            string orphan = toDataPath + "_old_" + DateTime.Now.ToString("yyyyMMddHHmmss");
            Directory.Move(toDataPath, orphan);
            Log($"目标 Data 已存在，挪到 {Path.GetFileName(orphan)}");
        }
        ClearReadonlyRecursive(fromDataPath);
        Directory.Move(fromDataPath, toDataPath);
        Log($"已重命名 {currentData} → {targetData}");

        string oldExePath = Path.Combine(gameDir, currentExe);
        if (File.Exists(oldExePath))
        {
            string bakExe = Path.Combine(backupDir, currentExe);
            Directory.CreateDirectory(Path.GetDirectoryName(bakExe)!);
            if (!File.Exists(bakExe))
                File.Copy(oldExePath, bakExe, overwrite: false);
            File.SetAttributes(oldExePath, FileAttributes.Normal);
            File.Delete(oldExePath);
            Log($"已删除旧 exe: {currentExe}");
        }

        // APMConfig 已是目标区服官方文件；config.ini 按新区服重写缺项或整份补全。
        string configPath = Path.Combine(gameDir, "config.ini");
        if (!File.Exists(configPath))
        {
            File.WriteAllText(configPath, BuildDefaultConfigIni(targetRegion, version), Encoding.UTF8);
            Log("已补全 config.ini");
        }
        else
        {
            PatchConfigIniForRegion(configPath, targetRegion, version);
            Log("已更新 config.ini 区服字段");
        }

        Log($"转服完成：现在是{RegionDisplayName(targetRegion)} {version}");
        Log($"备份在: {backupDir}");
        Progress(new ProgressInfo
        {
            Phase = "完成",
            FilesDone = filesTotal,
            FilesTotal = filesTotal,
            BytesDone = bytesTotal,
            BytesTotal = bytesTotal,
        });
    }

    private static List<FileEntry> FilterSwitchFiles(
        Dictionary<string, FileEntry> allFiles, GameRegion targetRegion)
    {
        string dataFolder = DataFolderFor(targetRegion);
        string targetExe = ExeFor(targetRegion);
        var want = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { targetExe };
        foreach (var root in SwitchRootFiles)
            want.Add(root.Replace('\\', '/'));
        foreach (var rel in SwitchDataFiles)
            want.Add($"{dataFolder}/{rel.Replace('\\', '/')}");

        var list = new List<FileEntry>();
        foreach (var (path, file) in allFiles)
        {
            string n = path.Replace('\\', '/');
            if (want.Contains(n))
                list.Add(file);
        }
        return list;
    }

    private static void PatchConfigIniForRegion(string configPath, GameRegion region, string version)
    {
        version = NormalizeTag(version) ?? version.Trim();
        string cps = region == GameRegion.OS ? "hoyoverse" : "mihoyo";
        string uapc = region == GameRegion.OS
            ? "{\"hk4e_global\": {\"uapc\": \"\"}, \"hyp\": {\"ua\": \"pc\"}}"
            : "{\"hk4e_cn\": {\"uapc\": \"\"}, \"hyp\": {\"ua\": \"pc\"}}";

        var lines = File.Exists(configPath) ? File.ReadAllLines(configPath).ToList() : new List<string>();
        if (lines.Count == 0 || !lines.Any(l => l.Trim().Equals("[General]", StringComparison.OrdinalIgnoreCase)))
            lines.Insert(0, "[General]");

        SetIniLine(lines, "game_version", version);
        SetIniLine(lines, "channel", "1");
        SetIniLine(lines, "sub_channel", "0");
        SetIniLine(lines, "cps", cps);
        SetIniLine(lines, "uapc", uapc);
        File.WriteAllLines(configPath, lines);
    }

    private static void SetIniLine(List<string> lines, string key, string value)
    {
        string prefix = key + "=";
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            lines[i] = prefix + value;
            return;
        }
        lines.Add(prefix + value);
    }

    private static void BackupThenCopy(string src, string dest, string backupRoot, string gameDir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if (File.Exists(dest))
        {
            string rel = Path.GetRelativePath(gameDir, dest);
            string bak = Path.Combine(backupRoot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(bak)!);
            if (!File.Exists(bak))
                File.Copy(dest, bak, overwrite: false);
            File.SetAttributes(dest, FileAttributes.Normal);
        }

        string tmp = dest + ".switch-tmp";
        File.Copy(src, tmp, overwrite: true);
        if (File.Exists(dest)) File.Delete(dest);
        File.Move(tmp, dest);
    }

    private static void ClearReadonlyRecursive(string dir)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
            catch
            {
                // ignore locked attrs
            }
        }
        try { File.SetAttributes(dir, FileAttributes.Normal); } catch { /* ignore */ }
    }

    private static BuildData? FindResource(BuildResponse build, string matchingField) =>
        build.Data?.Manifests?.FirstOrDefault(m =>
            string.Equals(m.MatchingField, matchingField, StringComparison.OrdinalIgnoreCase));

    private static async Task<Dictionary<string, FileEntry>> LoadFileMapAsync(
        HttpClient http, BuildData resource, CancellationToken ct)
    {
        string prefix = resource.ManifestDownload?.UrlPrefix?.TrimEnd('/')
                        ?? throw new InvalidOperationException("缺少 manifest url_prefix");
        string id = resource.Manifest?.Id
                    ?? throw new InvalidOperationException("缺少 manifest id");
        byte[] compressed = await http.GetByteArrayAsync($"{prefix}/{id}", ct);
        byte[] raw = DecompressZstd(compressed);
        var manifest = SophonChunkManifest.Parser.ParseFrom(raw);
        var map = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in manifest.Chuncks)
        {
            if (f.IsFolder || string.IsNullOrWhiteSpace(f.File)) continue;
            string path = f.File.Replace('\\', '/');
            var chunks = f.Chunks.Select(c => new ChunkEntry(
                c.Id, c.Offset, c.CompressedSize, c.UncompressedSize, c.CompressedMd5)).ToList();
            map[path] = new FileEntry(path, f.Size, f.Md5, chunks);
        }
        return map;
    }

    private static byte[] DecompressZstd(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var decoder = new DecompressionStream(input);
        using var output = new MemoryStream();
        decoder.CopyTo(output);
        return output.ToArray();
    }

    private static string ComputeFileMd5(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024);
        byte[] hash = MD5.HashData(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool LocalMatchesEntry(string path, FileEntry file)
    {
        if (!File.Exists(path)) return false;
        if (new FileInfo(path).Length != file.Size) return false;
        return string.Equals(ComputeFileMd5(path), file.Md5, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<long> AssembleFileAsync(
        HttpClient http,
        PlanItem item,
        string destPath,
        Action<long> onBytes,
        CancellationToken ct)
    {
        string tmp = destPath + ".partial";
        long got = 0;
        const int maxRetry = 3;

        await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 256, true))
        {
            fs.SetLength(item.File.Size);
            foreach (var chunk in item.File.Chunks.OrderBy(c => c.Offset))
            {
                ct.ThrowIfCancellationRequested();
                byte[] payload = await DownloadWithRetryAsync(http, $"{item.ChunkPrefix}/{chunk.Id}", maxRetry, ct);
                onBytes(payload.Length);
                got += payload.Length;

                byte[] data = payload;
                if (payload.Length == chunk.CompressedSize && chunk.CompressedSize != chunk.UncompressedSize)
                {
                    try { data = DecompressZstd(payload); }
                    catch { data = payload; }
                }
                fs.Position = chunk.Offset;
                await fs.WriteAsync(data, ct);
            }
        }

        if (File.Exists(destPath)) File.Delete(destPath);
        File.Move(tmp, destPath);
        return got;
    }

    private static async Task<byte[]> DownloadWithRetryAsync(HttpClient http, string url, int maxRetry, CancellationToken ct)
    {
        Exception? last = null;
        for (int i = 0; i < maxRetry; i++)
        {
            try
            {
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsByteArrayAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                await Task.Delay(500 * (i + 1), ct);
            }
        }
        throw last ?? new IOException("下载失败: " + url);
    }

    public static string FormatBytes(long bytes)
    {
        double b = Math.Max(0, bytes);
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        int i = 0;
        while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
        return i == 0 ? $"{b:0} {u[i]}" : $"{b:0.00} {u[i]}";
    }

    public static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec <= 0) return "—";
        return FormatBytes((long)bytesPerSec) + "/s";
    }

    public static string FormatEta(long bytesLeft, double bytesPerSec)
    {
        if (bytesPerSec < 32 * 1024 || bytesLeft <= 0) return "—";
        double sec = bytesLeft / bytesPerSec;
        if (double.IsNaN(sec) || double.IsInfinity(sec) || sec > 7 * 24 * 3600) return "—";
        var ts = TimeSpan.FromSeconds(sec);
        if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours} 小时 {ts.Minutes} 分";
        if (ts.TotalMinutes >= 1) return $"{ts.Minutes} 分 {ts.Seconds} 秒";
        return $"{Math.Max(1, ts.Seconds)} 秒";
    }

    /// <summary>预计完成的墙钟时间，如 21:45。</summary>
    public static string FormatEtaClock(long bytesLeft, double bytesPerSec)
    {
        if (bytesPerSec < 32 * 1024 || bytesLeft <= 0) return "—";
        double sec = bytesLeft / bytesPerSec;
        if (double.IsNaN(sec) || double.IsInfinity(sec) || sec > 7 * 24 * 3600) return "—";
        return DateTime.Now.AddSeconds(sec).ToString("HH:mm:ss");
    }

    public sealed record FileEntry(string Path, long Size, string Md5, List<ChunkEntry> Chunks);
    public sealed record ChunkEntry(string Id, long Offset, long CompressedSize, long UncompressedSize, string CompressedMd5);
    public sealed record PlanItem(string Action, string Category, string Path, FileEntry File, string ChunkPrefix);

    private sealed class BranchResponse
    {
        [JsonPropertyName("data")] public BranchData? Data { get; set; }
    }
    private sealed class BranchData
    {
        [JsonPropertyName("game_branches")] public List<GameBranch>? GameBranches { get; set; }
    }
    private sealed class GameBranch
    {
        [JsonPropertyName("main")] public BranchInfo? Main { get; set; }
    }
    private sealed class BranchInfo
    {
        [JsonPropertyName("package_id")] public string? PackageId { get; set; }
        [JsonPropertyName("password")] public string? Password { get; set; }
        [JsonPropertyName("tag")] public string? Tag { get; set; }
    }
    private sealed class BuildResponse
    {
        [JsonPropertyName("retcode")] public int RetCode { get; set; }
        [JsonPropertyName("message")] public string? Message { get; set; }
        [JsonPropertyName("data")] public BuildPayload? Data { get; set; }
    }
    private sealed class BuildPayload
    {
        [JsonPropertyName("tag")] public string? Tag { get; set; }
        [JsonPropertyName("manifests")] public List<BuildData>? Manifests { get; set; }
    }
    private sealed class BuildData
    {
        [JsonPropertyName("matching_field")] public string? MatchingField { get; set; }
        [JsonPropertyName("manifest")] public ManifestInfo? Manifest { get; set; }
        [JsonPropertyName("manifest_download")] public UrlInfo? ManifestDownload { get; set; }
        [JsonPropertyName("chunk_download")] public UrlInfo? ChunkDownload { get; set; }
    }
    private sealed class ManifestInfo
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
    }
    private sealed class UrlInfo
    {
        [JsonPropertyName("url_prefix")] public string? UrlPrefix { get; set; }
    }
}
