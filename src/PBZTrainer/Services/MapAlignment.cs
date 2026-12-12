using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PBZTrainer.Services;

/// <summary>游戏地图 UV 到原始截图像素的等比缩放和平移。两个轴都按截图方向递增。</summary>
internal sealed record MapAlignment(double Scale, double Left, double Top, int Matches, double Error)
{
    public Point ToPixel(Point uv) => new(uv.X * Scale + Left, uv.Y * Scale + Top);

    // 按截图高度换算准星四端的跨度。只有四端均为黑色、外沿和中心较亮时才采用。
    public static Point? FindCursor(BitmapSource bitmap)
    {
        var grey = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
        int w=grey.PixelWidth, h=grey.PixelHeight;
        byte[] data=new byte[w*h];
        grey.CopyPixels(data,w,0);
        int r=(int)Math.Round(h*.032), edge=(int)Math.Ceiling(h*.039);
        bool Arm(int i, int d) => data[i+r*d]<25 && data[i+(r-3)*d]<30 && data[i+edge*d]>48;
        for(int y=edge; y<h-edge; y++)
        for(int x=edge; x<w-edge; x++)
        {
            int i=y*w+x;
            if(data[i]>60 && Arm(i,1) && Arm(i,-1) && Arm(i,w) && Arm(i,-w)) return new Point(x,y);
        }
        return null;
    }

    // 在原图上查找铃铛的浅色钟身、暗纹和橙色飘带。仅用于生成候选点，必须再通过空间匹配。
    public static Point[] DetectBells(BitmapSource image)
    {
        var rgb = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = rgb.PixelWidth, h = rgb.PixelHeight;
        byte[] pixels = new byte[checked(w*h*4)];
        rgb.CopyPixels(pixels, w*4, 0);
        var candidates = new List<(Point center, int score)>();
        // 以橙色像素为种子，检查不同地图缩放和游戏窗口尺寸下的图标。
        bool Orange(int i) => pixels[i+2] >= 40 && pixels[i+2] > pixels[i+1]*1.85 &&
            pixels[i+1] > pixels[i]*1.16 && pixels[i+1] > 12;
        int At(int x, int y) => (y*w+x)*4;
        int min = Math.Max(3, (int)(h/1440d*6)), max = Math.Max(min+2,(int)(h/1440d*14));
        int edge = max*3+1;
        for (int y=edge; y<h-edge; y++)
        for (int x=edge; x<w-edge; x++)
        {
            if (!Orange(At(x,y))) continue;
            for (int size=min; size<=max; size++)
            {
                int cx=x+size/2, cy=y-size;
                int white=0, dark=0, red=0;
                for (int dx=-size/2; dx<=size/2; dx++)
                {
                    int cap = At(cx+dx,cy-size);
                    if (pixels[cap+1] > 55 && Math.Abs(pixels[cap]-pixels[cap+2]) < 13) white++;
                    if (pixels[At(cx+dx,cy)+1] < 43 || pixels[At(cx+dx,cy-size/2)+1] < 43) dark++;
                    if (Orange(At(x+dx,y))) red++;
                }
                if (white < size*.7 || dark < size*.35 || red < size*.45) continue;
                int score = white+dark+red;
                if (Orange(At(cx,cy+2*size))) score += size;
                var center = new Point(cx,cy);
                int index = candidates.FindIndex(p => (center-p.center).LengthSquared < 9*max*max);
                if (index < 0)
                {
                    if (candidates.Count >= 256) return Array.Empty<Point>();
                    candidates.Add((center,score));
                }
                else if (score > candidates[index].score) candidates[index] = (center,score);
            }
        }
        return candidates.OrderByDescending(c=>c.score).Take(64).Select(c=>c.center).ToArray();
    }

    // 一对相距较远的点提出候选变换，其余点独立验证。拒绝只匹配两个点或有歧义的结果。
    public static MapAlignment Fit(IEnumerable<Point> markers, IReadOnlyList<Point> pixels, int width, int height)
    {
        var uv = markers.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).Distinct().ToArray();
        if (uv.Length < 3 || pixels.Count < 3) return null;
        double tolerance = Math.Max(4, height * .006);
        var fits = new List<MapAlignment>();
        for (int a=0; a<pixels.Count; a++)
        for (int b=a+1; b<pixels.Count; b++)
        {
            Vector delta = pixels[b] - pixels[a];
            if (delta.Length < Math.Min(width,height)*.12) continue;
            foreach (var u in uv)
            foreach (var v in uv)
            {
                Vector d = v-u;
                if (d.LengthSquared < 1e-6) continue;
                double scale = Vector.Multiply(d,delta) / d.LengthSquared;
                if (scale < width*.25 || scale > width*25 || (d*scale-delta).Length > tolerance*2) continue;
                Point offset = pixels[a] - (Vector)u*scale;
                var pairs = new List<(Point uv,Point pixel)>();
                foreach (var marker in uv)
                {
                    var expected = offset + (Vector)marker*scale;
                    double best = tolerance*tolerance;
                    Point? match = null;
                    foreach (var candidate in pixels)
                    {
                        var dist = (candidate-expected).LengthSquared;
                        if (dist >= best) continue;
                        best = dist;
                        match = candidate;
                    }
                    if (match is Point hit && !pairs.Any(p=>p.pixel==hit)) pairs.Add((marker,hit));
                }
                if (pairs.Count < 3) continue;
                Point mean = new(pairs.Average(p=>p.uv.X),pairs.Average(p=>p.uv.Y));
                Point center = new(pairs.Average(p=>p.pixel.X),pairs.Average(p=>p.pixel.Y));
                scale = pairs.Sum(p=>Vector.Multiply(p.uv-mean,p.pixel-center)) / pairs.Sum(p=>(p.uv-mean).LengthSquared);
                offset = center - (Vector)mean*scale;
                double error = Math.Sqrt(pairs.Average(p=>(offset+(Vector)p.uv*scale-p.pixel).LengthSquared));
                if (error <= tolerance*.6) fits.Add(new(scale,offset.X,offset.Y,pairs.Count,error));
            }
        }
        var winner = fits.OrderByDescending(f=>f.Matches).ThenBy(f=>f.Error).FirstOrDefault();
        if (winner == null) return null;
        if (fits.Any(f=>f.Matches == winner.Matches && f.Error <= winner.Error+1 &&
            (Math.Abs(f.Scale-winner.Scale)>tolerance*2 || Math.Abs(f.Left-winner.Left)>tolerance*2 ||
             Math.Abs(f.Top-winner.Top)>tolerance*2))) return null;
        return winner;
    }
}
