using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace MacDock
{
    // Subscribers run on the UI thread and borrow the current artwork until the next update.
    static class MediaMonitor
    {
        internal sealed class Track
        {
            internal string Key, Title, Artist;
            internal bool Playing;
            internal Bitmap Art;
            internal double Position = -1;
            internal long PositionStamp;
        }

        static Action<Track> changed;
        static Track current;
        static Timer timer;
        static bool reading;
        static int generation, liveViews, artAttempts;
        static volatile bool active;
        static readonly object workerGate = new object();

        internal static void Attach(Action<Track> listener, bool live)
        {
            if (live) liveViews++;
            changed += listener;
            if (current != null) listener(current);
            if (timer != null) { if (!timer.Enabled && !reading) Read(); return; }
            active = true;
            timer = new Timer();
            timer.Tick += (o, e) => Read();
            Read();
        }

        internal static void Detach(Action<Track> listener, bool live)
        {
            if (live) liveViews--;
            changed -= listener;
            if (changed != null || timer == null)
            {
                if (timer != null && liveViews == 0 && (current == null || current.Art != null || current.Key == null))
                    timer.Stop();
                return;
            }
            active = false;
            generation++;
            timer.Dispose();
            timer = null;
            if (current != null && current.Art != null) current.Art.Dispose();
            current = null;
            artAttempts = 0;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (workerGate) if (!active) MediaControl.ReleaseGs();
            });
        }

        internal static void RefreshSoon()
        {
            if (timer == null) return;
            timer.Stop();
            timer.Interval = 250;
            timer.Start();
        }

        static void Read()
        {
            if (timer == null) return;
            if (reading) { RefreshSoon(); return; }
            timer.Stop();
            reading = true;
            int version = generation;
            string knownKey = current != null && current.Art != null ? current.Key : null;
            var ui = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var next = new Track();
                lock (workerGate)
                {
                    if (active)
                    {
                        MediaControl.GetArtwork(72, knownKey, out next.Key, out next.Title, out next.Artist,
                            out next.Playing, out next.Art, out next.Position, out next.PositionStamp);
                        if (string.IsNullOrEmpty(next.Title))
                            MediaControl.GetNowPlaying(out next.Title, out next.Artist, out next.Playing);
                    }
                }
                try { ui.Post(_result => Apply(version, next), null); }
                catch (InvalidOperationException) { if (next.Art != null) next.Art.Dispose(); }
            });
        }

        static void Apply(int version, Track next)
        {
            reading = false;
            if (version != generation)
            {
                if (next.Art != null) next.Art.Dispose();
                if (timer != null) Read();
                return;
            }
            if (current == null || current.Key != next.Key) artAttempts = 0;
            if (current != null && current.Art != null)
            {
                if (current.Key == next.Key && next.Art == null) next.Art = current.Art;
                else current.Art.Dispose();
            }
            bool notify = !SamePausedTrack(current, next);
            current = next;
            if (!timer.Enabled)
            {
                if (next.Key != null && next.Art == null && artAttempts < 3)
                {
                    timer.Interval = 1500 << artAttempts++;
                    timer.Start();
                }
                else if (liveViews > 0)
                {
                    timer.Interval = next.Playing ? 2000 : 5000;
                    timer.Start();
                }
            }
            if (notify) changed(next);
        }

        internal static bool SamePausedTrack(Track previous, Track next)
        {
            return previous != null && !previous.Playing && !next.Playing &&
                previous.Key == next.Key && previous.Title == next.Title && previous.Artist == next.Artist &&
                ReferenceEquals(previous.Art, next.Art) && previous.Position == next.Position;
        }
    }
}
