// Copyright (C) 2026 Mendhand contributors
// SPDX-License-Identifier: GPL-3.0-only
// Modul pentru jocuri: inchide politicos programele alese si trece temporar pe planul de performanta.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Mendhand
{
    public class OpenApp
    {
        public string Name { get; set; }
        public string Title { get; set; }
        public long Memory { get; set; }
        public string MemoryText { get { return Util.Size(Memory); } }
        public bool Selected { get; set; }
        public List<IntPtr> Windows = new List<IntPtr>();
    }

    public static class OpenApps
    {
        static readonly HashSet<string> Hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Mendhand", "explorer", "ApplicationFrameHost", "TextInputHost", "SystemSettings", "ShellExperienceHost",
            "StartMenuExperienceHost", "SearchHost", "LockApp", "SecHealthUI", "Taskmgr" };

        // Un browser sau un player pe tot ecranul nu este un joc.
        static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "brave", "chrome", "msedge", "firefox", "opera", "vlc", "mpc-hc64", "Microsoft.Media.Player", "PotPlayerMini64", "POWERPNT", "claude" };

        public static List<OpenApp> List()
        {
            var apps = new Dictionary<string, OpenApp>(StringComparer.OrdinalIgnoreCase);
            EnumWindows((h, l) =>
            {
                if (!IsAppWindow(h)) return true;
                string name = ProcessName(h);
                if (name == null || Hidden.Contains(name)) return true;
                OpenApp a;
                if (!apps.TryGetValue(name, out a)) apps[name] = a = new OpenApp { Name = name, Title = Title(h) };
                a.Windows.Add(h);
                return true;
            }, IntPtr.Zero);
            foreach (var a in apps.Values)
                foreach (var p in Process.GetProcessesByName(a.Name))
                    using (p) a.Memory += p.PrivateMemorySize64;
            return apps.Values.OrderByDescending(a => a.Memory).ToList();
        }

        // Trimite doar cererea normala de inchidere (ca butonul X). Nu forteaza niciodata un program.
        public static List<string> Close(List<OpenApp> apps, int waitMs)
        {
            foreach (var h in apps.SelectMany(a => a.Windows)) PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);
            var clock = Stopwatch.StartNew();
            while (true)
            {
                var open = apps.Where(a => a.Windows.Any(h => IsWindow(h) && IsWindowVisible(h))).Select(a => a.Name).ToList();
                if (open.Count == 0 || clock.ElapsedMilliseconds >= waitMs) return open;
                Thread.Sleep(200);
            }
        }

        // Numele programului care ocupa tot ecranul, sau null.
        public static string FullScreen()
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return null;
            RECT w; var m = new MONITORINFO(); m.size = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetWindowRect(h, out w) || !GetMonitorInfo(MonitorFromWindow(h, 2), ref m)) return null;
            if (w.l > m.mon.l || w.t > m.mon.t || w.r < m.mon.r || w.b < m.mon.b) return null;
            string name = ProcessName(h);
            return name == null || Hidden.Contains(name) || NotGames.Contains(name) ? null : name;
        }

        public static bool IsRunning(string name)
        {
            var ps = Process.GetProcessesByName(name);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }

        static bool IsAppWindow(IntPtr h)
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || GetWindowTextLength(h) == 0) return false;
            if ((GetWindowLong(h, -20) & 0x80) != 0) return false; // fereastra de tip unealta
            int cloaked;
            return DwmGetWindowAttribute(h, 14, out cloaked, 4) != 0 || cloaked == 0;
        }

        static string ProcessName(IntPtr h)
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            try { using (var p = Process.GetProcessById((int)pid)) return p.ProcessName; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        static string Title(IntPtr h) { var b = new StringBuilder(256); GetWindowText(h, b, 256); return b.ToString(); }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int size; public RECT mon, work; public uint flags; }
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder b, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
    }

    public static class PowerPlan
    {
        public static readonly Guid High = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        public static readonly Guid Ultimate = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");

        public static Guid Get()
        {
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return Guid.Empty;
            try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); }
            finally { LocalFree(p); }
        }

        public static bool Set(Guid g) { return PowerSetActiveScheme(IntPtr.Zero, ref g) == 0; }

        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr g);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid g);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    }

    // Tine minte planul initial pe disc, ca sa poata fi readus si dupa o blocare sau o repornire.
    public class GameMode
    {
        readonly Func<Guid> get; readonly Func<Guid, bool> set; readonly string file;
        public bool Active { get; private set; }

        public GameMode(Func<Guid> get, Func<Guid, bool> set, string file) { this.get = get; this.set = set; this.file = file; }

        public string Start()
        {
            Active = true;
            var now = get();
            if (now == PowerPlan.High || now == PowerPlan.Ultimate) return L.T("Planul de performanță era deja activ.");
            if (now == Guid.Empty) return L.T("Nu am putut citi planul de alimentare, așa că nu l-am schimbat.");
            try { File.WriteAllText(file, now.ToString()); }
            catch (IOException) { return L.T("Nu am putut salva planul actual, așa că nu l-am schimbat."); }
            catch (UnauthorizedAccessException) { return L.T("Nu am putut salva planul actual, așa că nu l-am schimbat."); }
            if (set(PowerPlan.High)) return L.T("Planul de performanță ridicată este activ.");
            File.Delete(file);
            return L.T("Windows nu are planul de performanță ridicată pe acest PC, așa că a rămas cel obișnuit.");
        }

        // true = planul initial a fost readus.
        public bool Restore()
        {
            Active = false;
            Guid old;
            if (!File.Exists(file)) return false;
            if (!Guid.TryParse(File.ReadAllText(file).Trim(), out old)) { File.Delete(file); return false; }
            // Daca ai ales intre timp alt plan, alegerea ta ramane.
            bool done = get() == PowerPlan.High;
            if (done && !set(old)) return false; // pastram fisierul si incercam la urmatoarea pornire
            File.Delete(file);
            return done;
        }
    }

    // Jocul s-a terminat cand programul vazut pe tot ecranul nu mai ruleaza de 15 secunde.
    public class GameWatch
    {
        public string Game { get; private set; }
        DateTime? goneSince;

        public bool Step(string fullScreen, Func<string, bool> running, DateTime now)
        {
            if (fullScreen != null) { Game = fullScreen; goneSince = null; return false; }
            if (Game == null) return false;
            if (running(Game)) { goneSince = null; return false; }
            if (goneSince == null) { goneSince = now; return false; }
            return (now - goneSince.Value).TotalSeconds >= 15;
        }
    }
}
