using System;
using System.Drawing;

namespace MacDock
{
    struct MonitorGeometry
    {
        internal readonly Rectangle Bounds, Work;
        internal readonly float Scale;
        internal readonly bool Primary;

        internal MonitorGeometry(Rectangle bounds, Rectangle work, float scale, bool primary)
        { Bounds = bounds; Work = work; Scale = scale; Primary = primary; }
    }

    static class DisplayGeometry
    {
        internal static int MonitorFor(MonitorGeometry[] monitors, Rectangle window)
        {
            if (monitors.Length == 0) return -1;
            int best = 0;
            long overlap = -1;
            double distance = double.MaxValue;
            double x = window.X + window.Width / 2.0, y = window.Y + window.Height / 2.0;
            for (int i = 0; i < monitors.Length; i++)
            {
                Rectangle bounds = monitors[i].Bounds;
                var hit = Rectangle.Intersect(bounds, window);
                long area = (long)hit.Width * hit.Height;
                double dx = Math.Max(0, Math.Max(bounds.Left - x, x - (bounds.Right - 1)));
                double dy = Math.Max(0, Math.Max(bounds.Top - y, y - (bounds.Bottom - 1)));
                double length = dx * dx + dy * dy;
                if (area < overlap || area == overlap && (length > distance ||
                    length == distance && (!monitors[i].Primary || monitors[best].Primary))) continue;
                best = i; overlap = area; distance = length;
            }
            return best;
        }

        internal static Rectangle Center(Rectangle area, Size logicalSize, float scale)
        {
            int w = Math.Min(area.Width, (int)(logicalSize.Width * scale));
            int h = Math.Min(area.Height, (int)(logicalSize.Height * scale));
            return new Rectangle(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h);
        }

        internal static Rectangle AtCursor(MonitorGeometry[] monitors, Point cursor, Size logicalSize)
        {
            int index = MonitorFor(monitors, new Rectangle(cursor, new Size(1, 1)));
            return index < 0 ? Rectangle.Empty : Center(monitors[index].Work, logicalSize, monitors[index].Scale);
        }

        internal static Rectangle Recover(MonitorGeometry[] monitors, Rectangle bounds)
        {
            foreach (var monitor in monitors) if (monitor.Work.Contains(bounds)) return bounds;
            int index = MonitorFor(monitors, bounds);
            return index < 0 ? bounds : Ui.FitToArea(bounds, monitors[index].Work);
        }
    }
}
