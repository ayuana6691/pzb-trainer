using System;
using System.Windows;
using System.Windows.Media;

namespace PBZTrainer.Views;

// 首页题图只绘制一次。按右侧对齐缩放，左侧渐隐，给文字留出完整的对比度。
internal sealed class InkLandscape : FrameworkElement
{
    private static readonly DrawingGroup Art = DrawLandscape();

    private static SolidColorBrush Ink(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    private static DrawingGroup DrawLandscape()
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var rand = new Random(35);
            var sky = new LinearGradientBrush(Ink("#363E49").Color, Ink("#AD9790").Color, 90);
            dc.DrawRectangle(sky, null, new Rect(0,0,670,116));
            var sun = new Point(456,48);
            dc.DrawEllipse(new RadialGradientBrush(Ink("#7FF58057").Color, Colors.Transparent), null, sun,116,106);
            dc.DrawEllipse(new LinearGradientBrush(Ink("#FFAA78").Color, Ink("#E65A42").Color,90), null, sun,31,31);
            for (int i=0; i<35; i++)
                dc.DrawEllipse(Ink("#0CFFF2DE"), null, new Point(rand.Next(670), rand.Next(36,90)),rand.Next(30,128),rand.NextDouble()*1.3);

            void Ridge(string tone, double roughness, params (int X, double Y)[] points)
            {
                var shape = new StreamGeometry();
                using (var ctx = shape.Open())
                {
                    ctx.BeginFigure(new Point(0,116), true,true);
                    void Segment(int x, double y, int x1, double y1)
                    {
                        if (x1-x <= 1) { ctx.LineTo(new Point(x1,y1),true,false); return; }
                        int middle = (x+x1)/2;
                        double height = (y+y1)/2 + (rand.NextDouble()-.5)*Math.Pow(x1-x,.69)*roughness;
                        Segment(x,y,middle,height);
                        Segment(middle,height,x1,y1);
                    }
                    for (int i=1; i<points.Length; i++)
                        Segment(points[i-1].X, points[i-1].Y, points[i].X, points[i].Y);
                    ctx.LineTo(new Point(670,116),true,false);
                }
                dc.DrawGeometry(Ink(tone),null,shape);
            }

            Ridge("#746E73",1.3,(0,70),(125,22),(257,65),(323,40),(379,56),(412,46),(472,69),(553,20),(670,53));
            Ridge("#555760",1.2,(0,28),(165,61),(204,30),(266,52),(349,76),(397,64),(458,83),(587,44),(670,68));
            dc.DrawRectangle(new LinearGradientBrush(Colors.Transparent,Ink("#9FD8C1AF").Color,90),null,new Rect(0,59,670,34));
            Ridge("#393F4A",1.3,(0,12),(200,70),(303,55),(373,89),(450,98),(528,63),(545,62),(567,72),(640,25),(670,14));
            var tower = Ink("#30363F");
            dc.DrawRectangle(tower,null,new Rect(530,39,11,26));
            for(int n=0;n<4;n++)
            {
                double y=39+n*6, w=9+n*1.9;
                var roof = new StreamGeometry();
                using (var path=roof.Open())
                {
                    path.BeginFigure(new Point(535.5-w,y-2),true,true);
                    path.QuadraticBezierTo(new Point(531,y+1),new Point(535.5,y-6),true,false);
                    path.QuadraticBezierTo(new Point(540,y+1),new Point(535.5+w,y-2),true,false);
                    path.LineTo(new Point(541,y+2),true,false);
                    path.LineTo(new Point(530,y+2),true,false);
                }
                dc.DrawGeometry(tower,null,roof);
            }
            dc.DrawLine(new Pen(tower,1),new Point(535.5,25),new Point(535.5,37));
            foreach (var (x,y) in new[]{(379,30),(393,24),(399,33),(412,28),(368,38)})
                dc.DrawGeometry(null,new Pen(tower,1.1),Geometry.Parse($"M{x-5},{y-2} L{x},{y+1} {x+4},{y-3}"));
            Ridge("#262C35",1.5,(0,40),(185,63),(262,81),(292,76),(360,102),(434,110),(548,84),(623,46),(670,34));
            Ridge("#171D25",1.4,(0,10),(178,53),(260,93),(377,116),(499,114),(581,89),(641,60),(670,51));
            for (int i=0;i<18;i++)
            {
                int x=rand.Next(575,670),y=92-(x-575)/2;
                double h=rand.Next(9,35);
                dc.DrawLine(new Pen(Ink("#171D25"),1.3),new Point(x,y+15),new Point(x,y-h));
                for(int j=1;j<9;j++)
                    dc.DrawEllipse(Ink("#171D25"),null,new Point(x+rand.Next(-3,4),y-h+j*h/9),j*.9,1.8);
            }
        }
        drawing.Freeze();
        return drawing;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var area = new Rect(RenderSize);
        dc.PushClip(new RectangleGeometry(area,10,10));
        dc.DrawRectangle(Ui.Brush("Card"),null,area);
        double w = ActualHeight * 670 / 116;
        double portion = Math.Min(.65, 575 / Math.Max(ActualWidth,1));
        var mask = new LinearGradientBrush();
        mask.StartPoint = new Point(0,.5); mask.EndPoint = new Point(1,.5);
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0,0,0,0), Math.Max(0,1-ActualWidth*portion/w)));
        mask.GradientStops.Add(new GradientStop(Colors.White,.72));
        dc.PushOpacityMask(mask);
        dc.PushTransform(new TranslateTransform(ActualWidth-w,0));
        dc.PushTransform(new ScaleTransform(w/670,ActualHeight/116));
        dc.DrawDrawing(Art);
        dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
    }
}
