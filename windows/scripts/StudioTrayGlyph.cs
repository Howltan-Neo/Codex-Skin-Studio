using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexSkinStudio
{
    // This file is also loaded by the Windows PowerShell 5.1 tray entry point.
    public sealed class StudioTrayGlyph : IDisposable
    {
        private readonly NotifyIcon tray;
        private Icon current;
        private int size;
        private Color ink;
        private int lastCheck;

        public StudioTrayGlyph(NotifyIcon tray)
        {
            this.tray = tray;
            size = TaskbarIconSize();
            ink = TaskbarInk();
            current = Draw(size, ink);
            tray.Icon = current;
            lastCheck = Environment.TickCount;
        }

        public void Refresh()
        {
            Refresh(false);
        }

        public void Refresh(bool systemChanged)
        {
            int now = Environment.TickCount;
            if (!systemChanged && unchecked((uint)(now - lastCheck)) < 3000) return;
            lastCheck = now;
            int nextSize = TaskbarIconSize();
            Color nextInk = TaskbarInk();
            if (nextSize == size && nextInk == ink) return;
            Icon next = Draw(nextSize, nextInk);
            try { tray.Icon = next; }
            catch { next.Dispose(); throw; }
            current.Dispose();
            current = next;
            size = nextSize;
            ink = nextInk;
        }

        public void Dispose()
        {
            tray.Icon = null;
            current.Dispose();
        }

        private static int TaskbarIconSize()
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", IntPtr.Zero);
            uint dpi = taskbar == IntPtr.Zero ? 0 : GetDpiForWindow(taskbar);
            if (dpi == 0) dpi = GetDpiForSystem();
            return Math.Max(16, GetSystemMetricsForDpi(49 /* SM_CYSMICON */, dpi));
        }

        private static Color TaskbarInk()
        {
            if (SystemInformation.HighContrast) return SystemColors.WindowText;
            try
            {
                var light = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "SystemUsesLightTheme", 1);
                return light is int && (int)light == 0 ? Color.White : Color.Black;
            }
            catch (UnauthorizedAccessException) { return SystemColors.MenuText; }
            catch (System.Security.SecurityException) { return SystemColors.MenuText; }
            catch (System.IO.IOException) { return SystemColors.MenuText; }
        }

        internal static Icon Draw(int pixels, Color color)
        {
            float scale = pixels / 20f;
            int stroke = Math.Max(1, (int)Math.Round(1.8f * scale));
            float phase = (stroke % 2) * .5f;
            Func<float, float> snap = value => ((float)Math.Round(value * scale - phase) + phase) / scale;
            float left = snap(1.1f), bottom = 20 - left, rail = snap(5.75f), toe = snap(13.6f);
            const float corner = 1.5f;
            using (var bitmap = new Bitmap(pixels, pixels))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var shape = new GraphicsPath())
            using (var outline = new Pen(color, stroke / scale))
            using (var prompt = new Pen(color, Math.Max(1, (int)Math.Round(1.45f * scale)) / scale))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.ScaleTransform(scale, scale);
                outline.StartCap = outline.EndCap = LineCap.Round;
                outline.LineJoin = LineJoin.Round;
                prompt.StartCap = prompt.EndCap = LineCap.Round;
                prompt.LineJoin = LineJoin.Round;

                shape.AddLine(toe, bottom - 2.2f, toe, bottom - corner);
                shape.AddBezier(toe, bottom - corner, toe, bottom - .45f, toe - .45f, bottom, toe - corner, bottom);
                shape.AddLine(toe - corner, bottom, left + corner, bottom);
                shape.AddBezier(left + corner, bottom, left + .45f, bottom, left, bottom - .45f, left, bottom - corner);
                shape.AddLine(left, bottom - corner, left, rail + corner);
                shape.AddBezier(left, rail + corner, left, rail + .45f, left + .45f, rail, left + corner, rail);
                shape.AddLine(left + corner, rail, 6.1f, rail);
                shape.AddBezier(6.1f, rail, 7.15f, rail, 7.12f, 4.25f, 8.85f, 4.25f);
                shape.AddBezier(8.85f, 4.25f, 9.56f, 4.25f, 10.16f, 4.54f, 10.62f, 5.04f);
                shape.AddBezier(10.62f, 5.04f, 12.67f, 4.41f, 14.4f, 5.91f, 14.26f, 7.79f);
                shape.AddBezier(14.26f, 7.79f, 15.76f, 8.51f, 16.02f, 10.21f, 15.04f, 11.43f);
                graphics.DrawPath(outline, shape);
                using (var turn = new Matrix(-1, 0, 0, -1, 20, 20))
                    shape.Transform(turn);
                graphics.DrawPath(outline, shape);
                if (pixels <= 24)
                {
                    // At taskbar sizes an antialiased diagonal can lose every opaque pixel.
                    graphics.ResetTransform();
                    graphics.SmoothingMode = SmoothingMode.None;
                    int middle = (pixels - 1) / 2, rise = pixels < 20 ? 1 : 2;
                    int tip = pixels / 2 - (pixels < 20 ? 1 : 0);
                    int width = pixels < 20 ? 1 : 2;
                    using (var brush = new SolidBrush(color))
                    {
                        for (int y = -rise; y <= rise; y++)
                            graphics.FillRectangle(brush, tip - Math.Abs(y), middle + y, width, 1);
                        graphics.FillRectangle(brush, tip + 1, middle + rise, pixels < 24 ? 2 : 3, 1);
                    }
                }
                else
                {
                    graphics.DrawLines(prompt, new[] {
                        new PointF(7.45f, 8.32f), new PointF(9.1f, 10f), new PointF(7.45f, 11.68f)
                    });
                    graphics.DrawLine(prompt, 10.67f, 11.68f, 12.43f, 11.68f);
                }

                IntPtr handle = bitmap.GetHicon();
                try { using (var view = Icon.FromHandle(handle)) return (Icon)view.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, IntPtr windowName);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    }
}
