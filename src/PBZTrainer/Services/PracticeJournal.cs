using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PBZTrainer.Services
{
    internal sealed record PracticeSpot(string Boss, string World, double[] Position)
    {
        public bool Valid => !string.IsNullOrWhiteSpace(Boss) && !string.IsNullOrWhiteSpace(World)
            && Position is { Length: 3 } && Position.All(double.IsFinite);
    }

    internal sealed record PracticeGear(string Name, string[] Items);

    internal sealed record PracticeRun(string Boss, DateTimeOffset At, long Milliseconds, bool Won,
        string Gear, string Notes, int? Damage, int? MaxHit, int? HitsTaken, int? Deflects, int? Guards, int? Dodges)
    {
        public static string Duration(long ms)
        {
            TimeSpan t = TimeSpan.FromMilliseconds(ms);
            return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds / 100}";
        }

        public string Report()
        {
            var parts = new List<string>
            {
                $"{At.LocalDateTime:yyyy-MM-dd HH:mm}　{(Won ? "胜利" : "未胜")}　{Duration(Milliseconds)}"
            };
            if (!string.IsNullOrWhiteSpace(Gear)) parts.Add(Gear);
            if (Damage.HasValue)
            {
                parts.Add($"总伤害 {Damage}");
                parts.Add($"DPS {Damage.Value * 1000.0 / Milliseconds:0.##}");
            }
            if (MaxHit.HasValue) parts.Add($"最高单击 {MaxHit}");
            if (HitsTaken.HasValue) parts.Add($"受击 {HitsTaken}");
            if (Deflects.HasValue) parts.Add($"完美格挡 {Deflects}");
            if (Guards.HasValue) parts.Add($"格挡尝试 {Guards}");
            if (Deflects.HasValue && Guards > 0) parts.Add($"完美格挡率 {(double)Deflects.Value / Guards.Value:P1}");
            if (Dodges.HasValue) parts.Add($"成功闪避 {Dodges}");
            if (!string.IsNullOrWhiteSpace(Notes)) parts.Add(Notes);
            return string.Join("  ·  ", parts);
        }
    }

    internal sealed record PracticeJournal
    {
        public PracticeRun[] Runs { get; init; } = Array.Empty<PracticeRun>();
        public PracticeSpot[] Spots { get; init; } = Array.Empty<PracticeSpot>();
        public PracticeGear[] Gear { get; init; } = Array.Empty<PracticeGear>();
        public string LastBoss { get; init; } = "自由练习";
        public string LastGear { get; init; } = "";

        public static PracticeJournal Load(string path)
        {
            PracticeJournal book;
            try { book = JsonSerializer.Deserialize<PracticeJournal>(File.ReadAllText(path)); }
            catch (FileNotFoundException) { return new PracticeJournal(); }
            if (book?.Runs == null || book.Spots == null || book.Gear == null ||
                book.Runs.Any(r => r == null || string.IsNullOrWhiteSpace(r.Boss) ||
                    r.Milliseconds < 1 || r.Milliseconds >= TimeSpan.MaxValue.TotalMilliseconds) ||
                book.Spots.Any(p => p == null || !p.Valid) ||
                book.Gear.Any(g => g == null || string.IsNullOrWhiteSpace(g.Name) || g.Items == null || g.Items.Any(string.IsNullOrWhiteSpace)))
                throw new JsonException();
            return book;
        }

        public void Save(string path)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, JsonSerializer.Serialize(this));
                if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        public static string Summary(PracticeRun[] runs)
        {
            if (runs.Length == 0) return "暂无战绩";
            var wins = runs.Where(r => r.Won).ToArray();
            string best = wins.Length == 0 ? "—" : PracticeRun.Duration(wins.Min(r => r.Milliseconds));
            return $"挑战 {runs.Length} 次　胜 {wins.Length} 次　胜率 {(double)wins.Length / runs.Length:P0}　最快胜利 {best}";
        }

        public static string Goal(PracticeRun[] runs)
        {
            var wins = runs.Where(r => r.Won).ToArray();
            if (wins.Length == 0) return "先熟悉招式，争取第一次胜利。";
            if (!runs.Take(2).All(r => r.Won) || wins.Length < 2) return "连续获胜两场，稳定应对首领的招式。";
            int? hits = wins.Min(r => r.HitsTaken);
            if (hits > 0) return $"在胜利时将受击次数控制在 {hits - 1} 次以内。";
            return $"尝试快于个人最佳 {PracticeRun.Duration(wins.Min(r => r.Milliseconds))}。";
        }

        // 每项只统计填过相应数据的场次，缺项不能视为零。
        public static string Analysis(PracticeRun[] runs)
        {
            var parts = new List<string>();
            var damage = runs.Where(r => r.Damage.HasValue).ToArray();
            var guards = runs.Where(r => r.Deflects.HasValue && r.Guards > 0).ToArray();
            var hits = runs.Where(r => r.HitsTaken.HasValue).ToArray();
            if (damage.Length > 0)
                parts.Add($"综合 DPS {damage.Sum(r => (double)r.Damage.Value) * 1000 / damage.Sum(r => (double)r.Milliseconds):0.##}（{damage.Length} 场）");
            if (guards.Length > 0)
                parts.Add($"完美格挡率 {guards.Sum(r => (double)r.Deflects.Value) / guards.Sum(r => (double)r.Guards.Value):P1}（{guards.Length} 场）");
            if (hits.Length > 0)
                parts.Add($"场均受击 {hits.Average(r => r.HitsTaken.Value):0.#} 次（{hits.Length} 场）");
            return string.Join("　", parts);
        }
    }
}
