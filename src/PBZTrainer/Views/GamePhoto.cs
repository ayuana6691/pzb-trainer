using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PBZTrainer.Views;

internal static class GamePhoto
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int width, int height,
        IntPtr src, int sx, int sy, uint op);

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "影之刃零");

    public static async Task<string> SaveAsync(int pid)
    {
        using var game = Process.GetProcessById(pid);
        var window = game.MainWindowHandle;
        var rect = GameWindow.ClientRect(pid);
        if (window == IntPtr.Zero || window != GetForegroundWindow() || rect == null || game.ProcessName != "PBZ")
            throw new InvalidOperationException("请先切回游戏画面");
        var (left, top, w, h) = rect.Value;
        var dc = GetDC(window);
        if (dc == IntPtr.Zero) throw new InvalidOperationException("游戏窗口暂时无法截图");
        BitmapSource frame;
        var mem = CreateCompatibleDC(dc);
        var bmp = CreateCompatibleBitmap(dc, w, h);
        var old = SelectObject(mem, bmp);
        try
        {
            if (old == IntPtr.Zero || !BitBlt(mem, 0, 0, w, h, dc, 0, 0, 0x00CC0020) || window != GetForegroundWindow())
                throw new InvalidOperationException("截图失败，请使用无边框窗口并保持游戏在前台");
            var raw = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            frame = new FormatConvertedBitmap(raw, PixelFormats.Bgr24, null, 0);
            frame.Freeze();
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            DeleteObject(bmp);
            DeleteDC(mem);
            ReleaseDC(window, dc);
        }
        return await Task.Run(() =>
        {
            var pixels = new byte[checked(w * h * 3)];
            frame.CopyPixels(pixels, w * 3, 0);
            if (!Array.Exists(pixels, x => x != 0)) throw new InvalidOperationException("画面全黑，未保存。请切换到无边框窗口。");
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, $"PBZ-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var file = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            encoder.Save(file);
            return path;
        });
    }
}
