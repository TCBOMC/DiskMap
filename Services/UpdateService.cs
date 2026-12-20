using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DiskMap.Services;

/// <summary>检测到的新版本信息。</summary>
public sealed class UpdateInfo
{
    public string Version { get; init; } = "";
    public string Tag { get; init; } = "";
    public string ReleaseUrl { get; init; } = "";
    public string AssetName { get; init; } = "";
    public string DownloadUrl { get; init; } = "";

    /// <summary>安装包字节数（GitHub Release 资产 size），未知时为 0。</summary>
    public long AssetSize { get; init; }

    /// <summary>安装包的 SHA256 十六进制摘要（来自资产 digest 字段），未知时为空。</summary>
    public string AssetDigest { get; init; } = "";
}

/// <summary>
/// 基于 GitHub Releases 的更新检查与安装包下载。
/// 目标仓库在 <see cref="GitHubRepository"/> 中配置，检查时读取该仓库的最新 Release。
/// 所有检查失败（断网、超时、限流、无更新）都静默返回 null，不抛出异常。
/// </summary>
public static class UpdateService
{
    /// <summary>更新来源仓库（owner/repo）：换项目时改成你自己的仓库即可。</summary>
    public const string GitHubRepository = "TCBOMC/DiskMap";

    private static readonly string LatestReleaseApi =
        "https://api.github.com/repos/" + GitHubRepository + "/releases/latest";

    private const string InstallerFilePrefix = "DiskMap_Setup_";

    private static readonly HttpClient Http = CreateClient();

    /// <summary>更新安装包下载目录：%TEMP%\DiskMap\update。</summary>
    private static string UpdateDownloadDir =>
        Path.Combine(Path.GetTempPath(), "DiskMap", "update");

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DiskMap-Updater");
        return client;
    }

    /// <summary>当前程序版本（取自程序集版本，四段式）。</summary>
    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? new Version(0, 0, 0, 0) : Normalize(v);
        }
    }

    /// <summary>当前版本显示文本：修订号为 0 时显示三段式。</summary>
    public static string CurrentVersionText => FormatVersion(CurrentVersion);

    public static string FormatVersion(Version v)
    {
        if (v == null) return string.Empty;
        return v.Revision > 0
            ? $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}"
            : $"{v.Major}.{v.Minor}.{v.Build}";
    }

    /// <summary>
    /// 静默检查 GitHub 最新 Release。无更新、无安装包或连接失败时返回 null。
    /// </summary>
    public static async Task<UpdateInfo> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));

            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");

            using HttpResponseMessage response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            string json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            if (root.TryGetProperty("draft", out JsonElement draft) && draft.ValueKind == JsonValueKind.True) return null;
            if (root.TryGetProperty("prerelease", out JsonElement pre) && pre.ValueKind == JsonValueKind.True) return null;

            string tag = root.TryGetProperty("tag_name", out JsonElement tagElement) ? tagElement.GetString() : null;
            Version remote = ParseVersion(tag);
            if (remote == null || remote <= CurrentVersion) return null;

            string releaseUrl = root.TryGetProperty("html_url", out JsonElement urlElement) ? urlElement.GetString() : "";
            string assetName = null;
            string downloadUrl = null;
            long assetSize = 0;
            string assetDigest = "";

            if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out JsonElement n) ? n.GetString() : null;
                    string url = asset.TryGetProperty("browser_download_url", out JsonElement u) ? u.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    bool isSetup = name.Contains("Setup", StringComparison.OrdinalIgnoreCase);
                    if (downloadUrl == null || isSetup)
                    {
                        assetName = name;
                        downloadUrl = url;
                        assetSize = asset.TryGetProperty("size", out JsonElement sizeElement) &&
                                    sizeElement.TryGetInt64(out long size) ? size : 0;
                        assetDigest = NormalizeDigest(
                            asset.TryGetProperty("digest", out JsonElement digestElement) ? digestElement.GetString() : null);
                        if (isSetup) break;
                    }
                }
            }

            // 没有可用的安装包时不提示
            if (string.IsNullOrWhiteSpace(downloadUrl)) return null;

            return new UpdateInfo
            {
                Version = FormatVersion(remote),
                Tag = tag,
                ReleaseUrl = releaseUrl ?? "",
                AssetName = assetName,
                DownloadUrl = downloadUrl,
                AssetSize = assetSize,
                AssetDigest = assetDigest,
            };
        }
        catch (Exception)
        {
            // 静默失败：断网、超时、限流、返回格式异常等都不提示
            return null;
        }
    }

    /// <summary>
    /// 启动时清理下载目录里的安装包：
    /// 删除版本号小于等于当前版本的包；高于当前版本的包最多保留一个版本号最高的。
    /// 任何异常都静默忽略，不影响启动。
    /// </summary>
    public static void CleanupDownloadedInstallers()
    {
        try
        {
            string dir = UpdateDownloadDir;
            if (!Directory.Exists(dir)) return;

            Version current = CurrentVersion;
            var keepers = new List<(string Path, Version Version)>();
            var toDelete = new List<string>();

            foreach (string file in Directory.EnumerateFiles(dir, "*.exe"))
            {
                Version v = ParseInstallerVersion(Path.GetFileName(file));
                if (v == null || v <= current)
                    toDelete.Add(file);
                else
                    keepers.Add((file, v));
            }

            // 高于当前版本的安装包只保留版本号最高的一个（同版本只留一个文件）
            if (keepers.Count > 0)
            {
                int best = 0;
                for (int i = 1; i < keepers.Count; i++)
                {
                    if (keepers[i].Version > keepers[best].Version)
                        best = i;
                }
                for (int i = 0; i < keepers.Count; i++)
                {
                    if (i != best)
                        toDelete.Add(keepers[i].Path);
                }
            }

            foreach (string file in toDelete)
            {
                try { File.Delete(file); }
                catch { /* 文件被占用等情况下跳过，下次启动再试 */ }
            }
        }
        catch
        {
            // 清理失败不影响启动
        }
    }

    /// <summary>
    /// 获取安装包：本地已有同版本号安装包时先校验文件大小和 SHA256，
    /// 校验一致直接复用不重复下载；不一致则删除目录里所有已有安装包后重新下载。
    /// 返回本地安装包路径。
    /// </summary>
    public static async Task<string> DownloadInstallerAsync(
        UpdateInfo info,
        IProgress<double> progress = null,
        CancellationToken cancellationToken = default)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
            throw new ArgumentException("Invalid update info.", nameof(info));

        string dir = UpdateDownloadDir;
        Directory.CreateDirectory(dir);
        string destination = Path.Combine(dir, GetInstallerFileName(info));

        string cached = FindCachedInstaller(dir, destination, info.Version);
        if (cached != null)
        {
            if (await IsCachedInstallerValidAsync(cached, info, cancellationToken).ConfigureAwait(false))
            {
                progress?.Report(1d);
                return cached;
            }

            // 本地同版本安装包校验不一致：删除所有已有安装包，重新下载
            DeleteAllInstallers(dir);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));

        using var request = new HttpRequestMessage(HttpMethod.Get, info.DownloadUrl);
        using HttpResponseMessage response = await Http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long total = response.Content.Headers.ContentLength ?? -1;
        await using Stream source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        await using var target = new FileStream(
            destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        byte[] buffer = new byte[81920];
        long received = 0;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), timeout.Token).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
            received += read;
            if (total > 0) progress?.Report((double)received / total);
        }

        progress?.Report(1d);
        return destination;
    }

    /// <summary>查找本地已有的同版本安装包：优先同名文件，其次按文件名中的版本号匹配。</summary>
    private static string FindCachedInstaller(string dir, string destination, string versionText)
    {
        if (File.Exists(destination)) return destination;

        Version target = ParseVersion(versionText);
        if (target == null) return null;

        try
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.exe"))
            {
                Version v = ParseInstallerVersion(Path.GetFileName(file));
                if (v != null && v == target) return file;
            }
        }
        catch
        {
            // 枚举失败按无缓存处理
        }
        return null;
    }

    private static string GetInstallerFileName(UpdateInfo info) =>
        string.IsNullOrWhiteSpace(info.AssetName)
            ? $"{InstallerFilePrefix}{info.Version}.exe"
            : Path.GetFileName(info.AssetName);

    /// <summary>校验本地缓存的安装包：大小和 SHA256 都要与 Release 资产信息一致。</summary>
    private static async Task<bool> IsCachedInstallerValidAsync(
        string path, UpdateInfo info, CancellationToken cancellationToken)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return false;

            if (info.AssetSize > 0 && file.Length != info.AssetSize) return false;

            if (!string.IsNullOrEmpty(info.AssetDigest))
            {
                await using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
                if (!Convert.ToHexString(hash).Equals(info.AssetDigest, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            else if (info.AssetSize <= 0)
            {
                // 没有任何可用于校验的元数据，无法确认本地文件有效
                return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void DeleteAllInstallers(string dir)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.exe"))
            {
                try { File.Delete(file); }
                catch { /* 被占用等情况下跳过 */ }
            }
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>从安装包文件名（如 DiskMap_Setup_1.1.2.exe）解析版本号。</summary>
    private static Version ParseInstallerVersion(string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName);
        if (name.StartsWith(InstallerFilePrefix, StringComparison.OrdinalIgnoreCase))
            name = name[InstallerFilePrefix.Length..];
        return ParseVersion(name);
    }

    /// <summary>规范化 GitHub 资产 digest：仅接受 sha256:&lt;64位十六进制&gt;，其余返回空串。</summary>
    private static string NormalizeDigest(string digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return "";
        string s = digest.Trim();
        const string prefix = "sha256:";
        if (!s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return "";
        string hex = s[prefix.Length..];
        if (hex.Length != 64) return "";
        foreach (char c in hex)
        {
            if (!Uri.IsHexDigit(c)) return "";
        }
        return hex;
    }

    /// <summary>启动已下载的安装包，以指定路径更新模式覆盖安装到当前程序所在目录。</summary>
    public static void LaunchInstaller(string installerPath)
    {
        // 当前程序的安装位置：即正在运行的 exe 所在目录
        string installDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        installDir = installDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = $"/CHOICE=updatepath /UPDATEDIR=\"{installDir}\"",
            UseShellExecute = true,
        });
    }

    /// <summary>解析 "v1.2.3" / "1.2.3-beta" 形式的标签为版本号；无法解析时返回 null。</summary>
    internal static Version ParseVersion(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        string s = tag.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) s = s[..cut];
        string[] parts = s.Split('.');
        if (parts.Length < 1 || parts.Length > 4) return null;

        int[] nums = new int[4];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out int n) || n < 0) return null;
            nums[i] = n;
        }
        return new Version(nums[0], nums[1], nums[2], nums[3]);
    }

    private static Version Normalize(Version v) =>
        new Version(
            Math.Max(v.Major, 0),
            Math.Max(v.Minor, 0),
            Math.Max(v.Build, 0),
            Math.Max(v.Revision, 0));
}
