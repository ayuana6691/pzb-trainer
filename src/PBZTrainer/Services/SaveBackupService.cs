using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PBZTrainer.Services
{
    internal sealed record SaveAccount(string Folder, string Id)
    {
        public string Primary => Path.Combine(Folder, "PBZSaveGame.sav");
        public string Label => "Steam · 尾号 " + Id[^4..];
    }

    internal sealed record SaveSnapshot(string Name, string Account, DateTime Time, string Kind, string Hash, string Note, long Bytes)
    {
        public string Stamp => Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        public string Category => Kind switch { "auto" => "自动", "before" => "恢复前", _ => "手动" };
        public string Size => $"{Bytes / 1048576.0:0.##} MB";
    }

    /// <summary>按 Steam 账号保存独立主档。游戏自己的历史档、设置和云同步标记不参与替换。</summary>
    internal sealed class SaveBackupService
    {
        private const string Format = "yyyyMMdd-HHmmss-fffffff";
        private static readonly Regex SnapshotName = new(
            @"^(\d{17})-(\d{8}-\d{6}-\d{7})-(auto|manual|before)-([A-F0-9]{64})-(.{0,48})\.sav$");
        private readonly string _root;
        private string AutoOff => Path.Combine(_root, "auto.off");
        public bool Automatic => !File.Exists(AutoOff);

        public SaveBackupService(string stateDir) => _root = Path.Combine(Path.GetFullPath(stateDir), "saves");

        public void SetAutomatic(bool enabled)
        {
            EnsureFolder(_root);
            if (enabled) File.Delete(AutoOff);
            else if (!File.Exists(AutoOff)) File.Open(AutoOff, FileMode.CreateNew).Dispose();
        }

        public static bool GameRunning()
        {
            var games = Process.GetProcessesByName("PBZ");
            foreach (var game in games) game.Dispose();
            return games.Length != 0;
        }

        private static IEnumerable<string> SteamGames()
        {
            const string key = @"HKEY_CURRENT_USER\Software\Valve\Steam";
            if (Registry.GetValue(key, "SteamPath", null) is not string steam) yield break;
            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
            string index = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(index))
                foreach (string line in File.ReadLines(index))
                {
                    var match = Regex.Match(line, "^\\s*\"path\"\\s+\"([^\"]+)\"");
                    if (match.Success) libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
                }

            foreach (var library in libraries)
            {
                if (!Path.IsPathFullyQualified(library) || library.StartsWith(@"\\")) continue;
                string apps = Path.Combine(library, "steamapps");
                string manifest = Path.Combine(apps, "appmanifest_4115450.acf");
                if (!File.Exists(manifest)) continue;
                var match = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"");
                string name = match.Groups[1].Value;
                if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.')) continue;
                yield return Path.GetFullPath(Path.Combine(apps, "common", name));
            }
        }

        public SaveAccount Detect()
        {
            var games = SteamGames().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (games.Count != 1) throw new InvalidOperationException(games.Count == 0
                ? "未找到 Steam 安装目录，请先启动 Steam 并在游戏内保存一次。"
                : "检测到多个游戏安装目录，无法确定当前存档。");
            string root = Path.Combine(games.Single(), "ProjectPBZ", "Saved", "SaveGames", "Steam");
            string active = null;
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", null)
                is int user && user != 0)
                active = (76561197960265728UL + unchecked((uint)user)).ToString(CultureInfo.InvariantCulture);
            return SelectAccount(root, active);
        }

        internal static SaveAccount SelectAccount(string root, string active)
        {
            var accounts = (Directory.Exists(root) ? Directory.GetDirectories(root) : Array.Empty<string>())
                .Select(dir => new SaveAccount(dir, Path.GetFileName(dir)))
                .Where(a => Regex.IsMatch(a.Id, "^[0-9]{17}$") && (active == null || active == a.Id)
                    && File.Exists(a.Primary)).ToList();
            if (accounts.Count != 1) throw new InvalidOperationException(accounts.Count == 0
                ? "没有找到当前 Steam 账号的主存档，请先在游戏内保存一次。"
                : "检测到多个存档账号，请登录 Steam 后刷新。");
            CheckPath(accounts[0].Primary);
            return accounts[0];
        }

        private static void CheckPath(string path)
        {
            for (string p = path; p != null; p = Path.GetDirectoryName(p))
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("存档或备份路径包含重定向链接，已停止操作。");
        }

        private static void EnsureFolder(string path)
        {
            if (!Directory.Exists(path))
            {
                CheckPath(Path.GetDirectoryName(path));
                Directory.CreateDirectory(path);
            }
            CheckPath(path);
        }

        public string Folder(SaveAccount account)
        {
            if (!Regex.IsMatch(account.Id, "^[0-9]{17}$"))
                throw new InvalidOperationException("无法确认存档账号。");
            EnsureFolder(_root);
            string path = Path.Combine(_root, account.Id);
            EnsureFolder(path);
            return path;
        }

        public List<SaveSnapshot> List(SaveAccount account)
        {
            var items = new List<SaveSnapshot>();
            foreach (var file in new DirectoryInfo(Folder(account)).EnumerateFiles("*.sav"))
            {
                var m = SnapshotName.Match(file.Name);
                if (!m.Success || m.Groups[1].Value != account.Id || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (!DateTime.TryParseExact(m.Groups[2].Value, Format, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)) continue;
                items.Add(new(file.Name, account.Id, time, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value, file.Length));
            }
            return items.OrderByDescending(x => x.Time).ToList();
        }

        // 游戏写档时拒绝读取，避免创建只包含部分数据的快照。
        private static byte[] Read(string path)
        {
            CheckPath(path);
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is <= 0 or > 256 * 1024 * 1024)
                throw new InvalidOperationException("存档大小异常，已停止操作。");
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }

        private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

        public bool Backup(SaveAccount account, string note, bool automatic)
        {
            var data = Read(account.Primary);
            var hash = Digest(data);
            var prior = automatic ? List(account).Where(x => x.Kind == "auto").ToList() : null;
            if (prior?.FirstOrDefault() is SaveSnapshot last && last.Hash == hash &&
                last.Bytes == data.Length && Digest(Read(Path.Combine(Folder(account), last.Name))) == hash) return false;
            WriteSnapshot(account, data, hash, automatic ? "auto" : "manual", note);
            if (automatic)
                foreach (var old in prior.Skip(11)) File.Delete(Path.Combine(Folder(account), old.Name));
            return true;
        }

        private void WriteSnapshot(SaveAccount account, byte[] data, string hash, string kind, string note)
        {
            string time = DateTime.UtcNow.ToString(Format, CultureInfo.InvariantCulture);
            var invalid = Path.GetInvalidFileNameChars();
            string safe = string.Concat(note.Trim().Take(48).Select(c => invalid.Contains(c) ? '_' : c));
            string name = $"{account.Id}-{time}-{kind}-{hash}-{safe}.sav";
            string dir = Folder(account);
            WithStagedFile(dir, data, hash, temp => File.Move(temp, Path.Combine(dir, name)));
        }

        private static void WithStagedFile(string dir, byte[] data, string hash, Action<string> commit)
        {
            string temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
            var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (stream)
                {
                    stream.Write(data);
                    stream.Flush(true);
                }
                if (Digest(Read(temp)) != hash) throw new InvalidOperationException("写入校验失败，主存档未更改。");
                commit(temp);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public byte[] Verify(SaveAccount account, SaveSnapshot item)
        {
            if (item == null || account.Id != item.Account || !List(account).Contains(item))
                throw new InvalidOperationException("账号或快照已变更，请刷新列表后重试。");
            var data = Read(Path.Combine(Folder(account), item.Name));
            if (Digest(data) != item.Hash) throw new InvalidOperationException("快照校验失败，请改选其他快照。");
            return data;
        }

        public void Restore(SaveAccount account, SaveSnapshot item)
        {
            void CheckTarget()
            {
                if (GameRunning()) throw new InvalidOperationException("请完全退出游戏后再恢复。");
                if (Detect() != account) throw new InvalidOperationException("当前存档账号或路径已变更，请刷新后重试。");
            }
            CheckTarget();
            var selected = Verify(account, item);
            var current = Read(account.Primary);
            string hash = Digest(current);
            if (hash == item.Hash) throw new InvalidOperationException("当前存档与所选快照相同，无需恢复。");
            WriteSnapshot(account, current, hash, "before", "恢复前自动保留");
            WithStagedFile(account.Folder, selected, item.Hash, temp =>
            {
                CheckTarget();
                if (Digest(Read(account.Primary)) != hash)
                    throw new InvalidOperationException("主存档刚刚发生变化，已取消恢复。");
                File.Replace(temp, account.Primary, null);
            });
        }
    }
}
