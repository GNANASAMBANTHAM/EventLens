using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EventLens.App.Helpers;

public static class NativeWindowChrome
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaCaptionColor = 35;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyTitleBarTheme(Window window, bool isDark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int useDark = isDark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));

            // COLORREF is 0x00BBGGRR
            int captionColor = isDark ? 0x00140E0B : 0x00FBF6F3;
            _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows builds that don't support DWM caption color.
        }
    }

    public static ImageSource CreateAppIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bgBrush = new LinearGradientBrush(
                Color.FromRgb(37, 99, 235),
                Color.FromRgb(14, 165, 233),
                45);
            dc.DrawRoundedRectangle(bgBrush, null, new Rect(2, 2, 60, 60), 14, 14);

            var pulsePen = new Pen(Brushes.White, 4.6)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(11, 34), false, false);
                ctx.LineTo(new Point(22, 34), true, false);
                ctx.LineTo(new Point(27, 19), true, false);
                ctx.LineTo(new Point(35, 45), true, false);
                ctx.LineTo(new Point(41, 27), true, false);
                ctx.LineTo(new Point(46, 34), true, false);
                ctx.LineTo(new Point(53, 34), true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(null, pulsePen, geo);
        }

        var bmp = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }
}
