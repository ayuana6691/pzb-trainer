using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace PBZTrainer.Services;

internal sealed record TrainerRelease(Version Version, string Url, string Digest, long Size);

internal static class ReleaseService
{
    public static readonly Version Current = new(typeof(ReleaseService).Assembly.GetName().Version.ToString(3));
    private const string Repo = "ayuana6691/pzb-trainer";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    static ReleaseService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("PBZTrainer/" + Current);

    public static async Task<List<TrainerRelease>> CheckAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var json = await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases?per_page=10", cts.Token);
        var releases = new List<TrainerRelease>();
        foreach (var r in JsonNode.Parse(json).AsArray().OfType<JsonObject>())
        {
            if (r["draft"]?.GetValue<bool>() != false || r["prerelease"]?.GetValue<bool>() != false) continue;
            var tag = r["tag_name"]?.ToString();
            if (tag == null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var v) ||
                v.Build < 0 || v.Revision >= 0 || r["assets"] is not JsonArray assets) continue;
            string name = $"PBZTrainer-{tag}-win-x64.zip";
            var file = assets.FirstOrDefault(a => a?["name"]?.ToString() == name);
            string digest = file?["digest"]?.ToString();
            long size = file?["size"]?.GetValue<long>() ?? 0;
            if (digest?.Length != 71 || !digest.StartsWith("sha256:") || !digest[7..].All(Uri.IsHexDigit)
                || size <= 0 || size > 256L * 1024 * 1024) continue;
            releases.Add(new(v, $"https://github.com/{Repo}/releases/download/{tag}/{name}", digest[7..], size));
        }
        if (releases.Count == 0) throw new InvalidDataException("没有可校验的正式版安装包");
        return releases.OrderByDescending(r => r.Version).ToList();
    }

    // 独立版本目录，保留正在使用的版本。只下载和校验，不自动运行网络文件。
    public static async Task<string> StageAsync(TrainerRelease release, string root)
    {
        string dir = Path.Combine(root, "versions", "v" + release.Version);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"PBZTrainer-v{release.Version}-win-x64.zip");
        bool Valid(Stream stream) => stream.Length == release.Size &&
            string.Equals(Convert.ToHexString(SHA256.HashData(stream)), release.Digest, StringComparison.OrdinalIgnoreCase);
        if (File.Exists(path))
        {
            using var previous = File.OpenRead(path);
            if (Valid(previous)) return dir;
        }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var response = await Http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            response.EnsureSuccessStatusCode();
            using var input = await response.Content.ReadAsStreamAsync(cts.Token);
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, cts.Token)) > 0)
                {
                    if (output.Position + read > release.Size) throw new InvalidDataException("下载长度异常");
                    await output.WriteAsync(buffer.AsMemory(0, read), cts.Token);
                }
                output.Position = 0;
                if (!Valid(output)) throw new InvalidDataException("下载文件校验失败，请重新下载");
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                if (zip.GetEntry("PBZTrainer.exe") == null) throw new InvalidDataException("压缩包缺少主程序");
            }
            File.Move(temp, path, true);
            return dir;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
