using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PBZTrainer.Services;

namespace PBZTrainer.Views;

internal sealed record MinimapScene(MapArea Area, Point Player, double Heading, List<MinimapMark> Marks,
    double RadarScale, IReadOnlyList<MapSheet> Sheets, bool UseArtwork, double Zoom, bool ShowCollected)
{
    public bool Painted => UseArtwork && Sheets.Any(s => s.Contains(Player));
    // 手绘图取固定视野，避免敌人出现、消失时底图突然缩放。
    public double Scale => (Painted ? 2200 : RadarScale) * Zoom;
}

/// <summary>设置预览与游戏悬浮层共用同一份投影。点击只命中真实返回且正在显示的标记。</summary>
internal sealed class MinimapSurface : FrameworkElement
{
    public const double Side = 320;
    private const double Radius = 130;
    private static readonly Point Center = new(Side/2, Side/2);
    private static readonly Brush Background = ColorBrush("#F3121419"), Gold = ColorBrush("#DFB87A"),
        Text = ColorBrush("#FAF1DE"), Muted = ColorBrush("#B9B4AF"), Grey = ColorBrush("#ACA79F"),
        Jade = ColorBrush("#53E0C1"), Red = ColorBrush("#F4523C"), Violet = ColorBrush("#CD87FA");
    private static readonly Pen Rim = new(Gold,1), Outline = new(Background,1.5), Faint = new(ColorBrush("#456E747D"),1);
    private static readonly Typeface Font = new("Microsoft YaHei UI");
    private static readonly Geometry Arrow = Geometry.Parse("M 0,-12 L 8,8 L 0,4 L -8,8 Z");
    private readonly List<(MinimapMark mark,Point at)> _hits = new();
    private MinimapScene _scene;
    private string _hint;

    public MinimapSurface()
    {
        Width = Height = Side;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
        MouseMove += (_,e) =>
        {
            var m = Hit(e.GetPosition(this));
            ToolTip = m == null ? null : m.Title + (m.Distance > 0 ? $" · {m.Distance:0} 米" : "");
        };
    }

    private static Brush ColorBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    public void Update(MinimapScene scene, string hint)
    {
        if (ReferenceEquals(_scene,scene) && _hint==hint) return;
        _hits.Clear();
        _scene = scene;
        _hint = hint;
        InvalidateVisual();
    }

    public MinimapMark Hit(Point p)
    {
        var hit = _hits.OrderBy(m=>(m.at-p).LengthSquared).FirstOrDefault();
        return (p-hit.at).Length <= 13 ? hit.mark : null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        _hits.Clear();
        var scene = _scene;
        dc.DrawRoundedRectangle(Background, Faint, new Rect(1,1,318,318),16,16);
        void Caption(string text, double size, double y, Brush brush)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var label = new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                Font,size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip)
                { MaxTextWidth = 300, MaxLineCount = 1, Trimming=TextTrimming.CharacterEllipsis, TextAlignment=TextAlignment.Center };
            dc.DrawText(label,new Point(10,y));
        }
        Caption(scene?.Area.Label ?? "小地图",14,6,Text);
        Caption(_hint,11.5,296,Muted);
        if (scene == null) { Caption("等待地图数据",14,148,Muted); return; }

        bool painted = scene.Painted;
        double scale = scene.Scale;
        dc.PushClip(new EllipseGeometry(Center,Radius,Radius));
        if (painted)
        {
            var layers = scene.Sheets.Where(s=>s.Contains(scene.Player)).ToList();
            var baseMap = layers.FirstOrDefault(s=>s.MarginAt(scene.Player)*scale >= Radius)
                ?? layers.MaxBy(s=>s.MarginAt(scene.Player));
            baseMap.Draw(dc,Center,scene.Player,scale);
            var detail = layers.LastOrDefault(s=>s.MarginAt(scene.Player)*scale >= Radius);
            if (detail != null && detail.Alignment.Scale > baseMap.Alignment.Scale)
                detail.Draw(dc,Center,scene.Player,scale,baseMap);
        }
        else dc.DrawEllipse(null,Faint,Center,Radius/2,Radius/2);
        foreach (var m in scene.Marks.OrderByDescending(x=>x.Collected))
        {
            if (m.Collected && !scene.ShowCollected) continue;
            Vector delta = new(m.U-scene.Player.X,m.V-scene.Player.Y);
            // 离开截图范围时，自动回退不应让标记上下跳转。手动选择旧雷达仍保留其朝向。
            if (!scene.UseArtwork) delta.Y = -delta.Y;
            delta *= scale;
            bool distant = delta.Length > Radius-5;
            if (distant && m.Category != "enemies") continue;
            if (distant) delta *= (Radius-5)/delta.Length;
            Point pt = Center + delta;
            Brush fill = m.Collected ? Grey : m.Category switch
            {
                "bells" => Gold, "enemies" => Red, "challenges" => Violet, _ => Jade
            };
            if (distant) dc.PushOpacity(.6);
            double r = m.Collected ? 3 : 4.5;
            dc.DrawEllipse(fill,Outline,pt,r,r);
            if (distant) dc.Pop();
            else if (!string.IsNullOrEmpty(m.Id)) _hits.Add((m,pt));
        }
        dc.Pop();
        dc.DrawEllipse(null,painted ? Rim : Faint,Center,Radius,Radius);
        dc.PushTransform(new TranslateTransform(Center.X,Center.Y));
        dc.PushTransform(new RotateTransform(scene.Heading*180/Math.PI+90));
        dc.DrawGeometry(Red,new Pen(Text,1.6),Arrow);
        dc.Pop();
        dc.Pop();
    }
}
