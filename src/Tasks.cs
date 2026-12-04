using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Pixill
{
    // Progress of long-running jobs, shown as rows under the weather. Any program can feed it: one JSON file per
    // task in the tasks folder (docs\tasks.md has the format). Field names below are the JSON keys.
    //
    // A task is a list of segments. Each segment has a guessed duration (est_s) and a number of ticks. The bar
    // gives every segment a share of the width in proportion to its time: the real time once it has finished,
    // elapsed / fraction while it runs and counts ticks, and the guess otherwise. A segment with a single tick
    // cannot report progress, so it fills by elapsed time against its guess and stops at 95% until it ends.

#pragma warning disable 0649     // these fields are filled in from JSON
    class TaskSegment
    {
        public string name = "";
        public double est_s = 1;
        public int ticks = 1, done;
        public string state = "pending";        // pending | running | done
        public double started, ended;           // Unix seconds
    }

    class TaskInfo
    {
        public string id = "", title = "", state = "running", note = "";    // running | done | failed
        public double started, updated, ended;
        public List<TaskSegment> segments = new List<TaskSegment>();
        public string path;                     // the file it was read from (not part of the format)

        public static double Now() { return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; }

        public bool Running { get { return state == "running"; } }

        public TaskSegment Current
        {
            get { foreach (var s in segments) if (s.state == "running") return s; return null; }
        }

        // A task that has ended is frozen at the moment it ended.
        double Clock(double now) { return Running ? now : ended > 0 ? ended : updated; }

        public double Fraction(TaskSegment s, double now)
        {
            if (s.state == "done" || state == "done") return 1;
            if (s.state != "running") return 0;
            if (s.ticks > 1) return Math.Max(0, Math.Min(1, s.done / (double)s.ticks));
            double elapsed = Clock(now) - s.started;
            return s.est_s > 0 ? Math.Max(0, Math.Min(0.95, elapsed / s.est_s)) : 0;
        }

        public double Weight(TaskSegment s, double now)
        {
            const double least = 0.001;
            if (s.state == "done") return Math.Max(least, s.ended - s.started);
            if (s.state != "running") return Math.Max(least, s.est_s);
            double elapsed = Math.Max(0, Clock(now) - s.started), f = Fraction(s, now);
            if (s.ticks > 1 && f >= 0.05) return Math.Max(least, elapsed / f);
            return Math.Max(Math.Max(least, s.est_s), elapsed / 0.95);
        }

        /// <summary>Overall fraction done (0-1) and the estimated seconds still to go.</summary>
        public double Progress(double now, out double remaining)
        {
            double total = 0, got = 0;
            foreach (var s in segments)
            {
                double w = Weight(s, now), f = Fraction(s, now);
                total += w; got += w * f;
            }
            remaining = Math.Max(0, total - got);
            if (state == "done") { remaining = 0; return 1; }
            return total > 0 ? got / total : 0;
        }

        public static string Span(double seconds)
        {
            int s = (int)Math.Max(0, Math.Round(seconds));
            if (s < 60) return s + "s";
            if (s < 3600) return (s + 30) / 60 + "m";
            return s / 3600 + "h" + (s % 3600 / 60).ToString("00");
        }
    }

    /// <summary>Reads the tasks folder and says when it changed (a folder notification, not a poll).</summary>
    sealed class TaskStore : IDisposable
    {
        readonly string dir;
        readonly Control owner;
        readonly FileSystemWatcher watcher;
        readonly Timer settle = new Timer { Interval = 80 };       // several writes in a row are read once
        readonly Dictionary<string, TaskInfo> byFile = new Dictionary<string, TaskInfo>(StringComparer.OrdinalIgnoreCase);

        public event Action Changed;

        /// <summary>"" = %LOCALAPPDATA%\Pixill\tasks; a relative path is relative to the exe.</summary>
        public static string ResolveDir(string configured)
        {
            if (string.IsNullOrWhiteSpace(configured))
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pixill", "tasks");
            string expanded = Environment.ExpandEnvironmentVariables(configured);
            return Path.IsPathRooted(expanded) ? expanded : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, expanded);
        }

        public TaskStore(string dir, Control owner)
        {
            this.dir = dir;
            this.owner = owner;
            settle.Tick += delegate
            {
                settle.Stop();
                Reload();
                var changed = Changed; if (changed != null) changed();
            };
            try
            {
                Directory.CreateDirectory(dir);
                watcher = new FileSystemWatcher(dir, "*.json");
                watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                FileSystemEventHandler poke = delegate { Poke(); };
                watcher.Changed += poke;
                watcher.Created += poke;
                watcher.Deleted += poke;
                watcher.Renamed += delegate { Poke(); };
                watcher.EnableRaisingEvents = true;
            }
            catch { }
            Reload();
        }

        // Called on a background thread.
        void Poke()
        {
            try { if (owner.IsHandleCreated) owner.BeginInvoke((Action)delegate { settle.Stop(); settle.Start(); }); } catch { }
        }

        void Reload()
        {
            string[] files;
            try { files = Directory.GetFiles(dir, "*.json"); } catch { files = new string[0]; }
            var seen = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            foreach (string f in files)
            {
                try
                {
                    string text;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var r = new StreamReader(fs)) text = r.ReadToEnd();
                    var t = new JavaScriptSerializer().Deserialize<TaskInfo>(text);
                    if (t == null || t.segments == null || t.segments.Count == 0) continue;
                    t.path = f;
                    if (string.IsNullOrEmpty(t.title)) t.title = Path.GetFileNameWithoutExtension(f);
                    if (t.state == null) t.state = "running";
                    foreach (var s in t.segments) { if (s.name == null) s.name = ""; if (s.state == null) s.state = "pending"; }
                    byFile[f] = t;
                }
                catch { }       // caught half-written: keep what was read last time
            }
            foreach (string gone in byFile.Keys.Where(k => !seen.Contains(k)).ToList()) byFile.Remove(gone);
        }

        /// <summary>
        /// Running tasks, plus finished ones for a while after they end. A "running" task that has not been
        /// written to for staleHours is taken to be abandoned.
        /// </summary>
        public List<TaskInfo> Visible(int keepDoneSeconds, int staleHours, int max)
        {
            double now = TaskInfo.Now();
            return byFile.Values
                .Where(t => t.Running ? now - t.updated < Math.Max(1, staleHours) * 3600.0 : now - (t.ended > 0 ? t.ended : t.updated) < keepDoneSeconds)
                .OrderBy(t => t.started).Take(Math.Max(1, max)).ToList();
        }

        public void Dismiss(TaskInfo t)
        {
            try { File.Delete(t.path); } catch { }
            byFile.Remove(t.path);
        }

        public void Dispose()
        {
            if (watcher != null) watcher.Dispose();
            settle.Dispose();
        }
    }
}
