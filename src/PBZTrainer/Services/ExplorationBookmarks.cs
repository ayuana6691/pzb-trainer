using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PBZTrainer.Services
{
    internal sealed record ExplorationBookmark(string Id, string Name, string Category, string World,
        double[] Position, bool Favorite);

    internal sealed class ExplorationBookmarks
    {
        private readonly string _file;
        internal ExplorationBookmarks(string directory)
        {
            _file = Path.Combine(directory, "exploration_points.json");
        }

        internal List<ExplorationBookmark> Read()
        {
            if (!File.Exists(_file)) return new();
            var points = JsonSerializer.Deserialize<List<ExplorationBookmark>>(File.ReadAllBytes(_file));
            if (points == null || points.Any(p => p == null || string.IsNullOrWhiteSpace(p.Id)
                    || string.IsNullOrWhiteSpace(p.World) || string.IsNullOrWhiteSpace(p.Name)
                    || string.IsNullOrWhiteSpace(p.Category) || p.Position?.Length != 3
                    || !p.Position.All(double.IsFinite))
                || points.Select(p => p.Id).Distinct().Count() != points.Count)
                throw new InvalidDataException();
            return points;
        }

        // 每次从磁盘读取再改一条，避免快捷面板和重连后重建的页面各持有一份旧列表。
        internal void Update(ExplorationBookmark point, bool delete = false)
        {
            var points = Read();
            int index = points.FindIndex(p => p.Id == point.Id);
            if (delete)
            {
                if (index < 0) return;
                points.RemoveAt(index);
            }
            else if (index < 0) points.Add(point);
            else points[index] = point;

            string temp = _file + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(points));
                File.Move(temp, _file, true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
