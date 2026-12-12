using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PBZTrainer.Services;

internal sealed record MapArea(string World, string Title, int Layer)
{
    public bool Valid => !string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(World);
    public string Label => Layer == 0 ? Title : $"{Title} · 第 {Layer} 层";
}

internal sealed record MapSheet(BitmapSource Image, MapAlignment Alignment, Point? Cursor)
{
    // 屏幕边缘的游戏菜单不属于地形。只裁剪显示区域，保留原始截图。
    public Rect Bounds => new(-Alignment.Left/Alignment.Scale,
        (Image.PixelHeight*.074-Alignment.Top)/Alignment.Scale,
        Image.PixelWidth/Alignment.Scale, Image.PixelHeight*.846/Alignment.Scale);

    public bool Contains(Point uv)
    {
        var p = Alignment.ToPixel(uv);
        return Bounds.Contains(uv) && (p.X > Image.PixelWidth*.25 || p.Y < Image.PixelHeight*.78);
    }

    public double MarginAt(Point uv)
    {
        var bounds = Bounds;
        return Math.Min(Math.Min(uv.X-bounds.Left,bounds.Right-uv.X), Math.Min(uv.Y-bounds.Top,bounds.Bottom-uv.Y));
    }

    public void Draw(DrawingContext dc, Point center, Point player, double scale, MapSheet fallback = null)
    {
        Point pixel = Alignment.ToPixel(player);
        double ratio = scale/Alignment.Scale;
        var rect = new Rect(center.X-pixel.X*ratio,center.Y-pixel.Y*ratio,
            Image.PixelWidth*ratio,Image.PixelHeight*ratio);
        var clip = new RectangleGeometry(new Rect(rect.Left,rect.Top+rect.Height*.074,rect.Width,rect.Height*.846));
        var footer = new RectangleGeometry(new Rect(rect.Left,rect.Top+rect.Height*.78,rect.Width*.25,rect.Height*.22));
        Geometry visible = new CombinedGeometry(GeometryCombineMode.Exclude,clip,footer);
        // 高清图的静态十字光标不代表玩家。重叠区域可直接透出另一张图的同一处地形。
        if (Cursor is Point cursor && fallback != null)
        {
            var uv = new Point((cursor.X-Alignment.Left)/Alignment.Scale,(cursor.Y-Alignment.Top)/Alignment.Scale);
            double r = Image.PixelHeight*.042;
            if (fallback.Contains(uv) && fallback.MarginAt(uv) > r/Alignment.Scale)
                visible = new CombinedGeometry(GeometryCombineMode.Exclude,visible,
                    new EllipseGeometry(rect.TopLeft + (Vector)cursor*ratio, r*ratio, r*ratio));
        }
        dc.PushClip(visible);
        dc.DrawImage(Image,rect);
        dc.Pop();
    }
}

/// <summary>仅把经本区铃铛校验的截图保存在当前用户目录。按世界、地图和楼层隔离。</summary>
internal sealed class MapAtlas
{
    private readonly string _root;
    private MapArea _area;
    private MapSheet[] _sheets = Array.Empty<MapSheet>();
    private int _revision;
    public IReadOnlyList<MapSheet> Sheets => _sheets;
    public MapAtlas(string directory) => _root = Path.Combine(directory, "maps");

    private string Folder(MapArea area) => Path.Combine(_root,Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"{area.World}\n{area.Title}\n{area.Layer}"))));

    private static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        var image = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        if (image.PixelWidth < 320 || image.PixelHeight < 180 || (long)image.PixelWidth*image.PixelHeight > 20000000)
            throw new InvalidDataException("请使用清晰的游戏截图，分辨率不超过 2000 万像素。");
        image.Freeze();
        return image;
    }

    private static byte[] Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > 48000000) throw new InvalidDataException("请使用 48 MB 以内的地图截图。");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    public MapAlignment Import(string path, MapArea area, Point[] bells)
    {
        if (!area.Valid) throw new InvalidOperationException("请等当前区域和楼层就绪。");
        var bytes = Read(path);
        var bitmap = Decode(bytes);
        var points = MapAlignment.DetectBells(bitmap);
        var fit = MapAlignment.Fit(bells,points,bitmap.PixelWidth,bitmap.PixelHeight);
        if (fit == null)
            throw new InvalidOperationException("未能对齐。请使用当前区域的原始截图，至少露出三个彼此分开的铃铛。");
        var dir = Folder(area);
        Directory.CreateDirectory(dir);
        string name = Path.Combine(dir,Convert.ToHexString(SHA256.HashData(bytes)));
        Persist(name+".image", bytes);
        Persist(name+".json",JsonSerializer.SerializeToUtf8Bytes(fit));
        return fit;
    }

    private static void Persist(string path, byte[] bytes)
    {
        string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllBytes(temp,bytes); File.Move(temp,path,true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void Reset()
    {
        _revision++;
        _area = null;
        _sheets = Array.Empty<MapSheet>();
    }

    public async Task LoadAsync(MapArea area)
    {
        if (_area == area) return;
        Reset();
        _area = area;
        if (!area.Valid) return;
        int revision = _revision;
        MapSheet[] sheets;
        try { sheets = await Task.Run(() => Load(Folder(area))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        if (revision == _revision) _sheets = sheets;
    }

    private static MapSheet[] Load(string folder)
    {
        var result = new List<MapSheet>();
        if (!Directory.Exists(folder)) return Array.Empty<MapSheet>();
        // 保留最近导入的几张图，按比例从小到大绘制，局部高清图优先。
        foreach (var file in new DirectoryInfo(folder).GetFiles("*.json").OrderByDescending(f=>f.LastWriteTimeUtc))
        {
            try
            {
                if (file.Length > 4096) continue;
                var fit = JsonSerializer.Deserialize<MapAlignment>(File.ReadAllBytes(file.FullName));
                if (fit == null || fit.Matches < 3 || !double.IsFinite(fit.Scale+fit.Left+fit.Top)) continue;
                var bytes = Read(Path.ChangeExtension(file.FullName,".image"));
                if (Convert.ToHexString(SHA256.HashData(bytes)) != Path.GetFileNameWithoutExtension(file.Name)) continue;
                var bitmap = Decode(bytes);
                if (fit.Scale < bitmap.PixelWidth*.25 || fit.Scale > bitmap.PixelWidth*25) continue;
                result.Add(new MapSheet(bitmap,fit,MapAlignment.FindCursor(bitmap)));
                if (result.Count >= 4) break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException or FormatException or InvalidDataException)
            { /* 单张损坏时仍可使用其余底图 */ }
        }
        return result.OrderBy(s=>s.Alignment.Scale).ToArray();
    }
}
