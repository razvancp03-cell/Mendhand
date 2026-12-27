// Copyright (C) 2026 Mendhand contributors
// SPDX-License-Identifier: GPL-3.0-only
// Motorul Mendhand: scanare, curatare, pornire automata, programe, unelte Windows.
// Compatibil C# 5 (compilatorul inclus in Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace Mendhand
{
    public static class Util
    {
        public static string Size(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0") + " MB";
            if (b >= 1L << 10) return (b / (double)(1L << 10)).ToString("0") + " KB";
            return b + " B";
        }

        public static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public const string Version = "0.1.0";

        // Setarile si jurnalul stau in profilul utilizatorului, deci programul merge si dintr-un dosar protejat.
        // Varianta din Microsoft Store: Windows izoleaza scrierile in HKCU si AppData, iar repornirea ca administrator nu e permisa.
        // De aceea pornirea automata, dezinstalarea si driverele trec prin Setarile Windows.
        static readonly string PackageFamily = FindPackage();
        public static bool Packaged = PackageFamily != null;
        public const string IssuesUrl = "https://github.com/razvancp03-cell/Mendhand/issues/new";

        public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            PackageFamily == null ? "Mendhand" : @"Packages\" + PackageFamily + @"\LocalState");

        // Un program pornit de o aplicatie din Store ii mosteneste identitatea, deci conteaza doar pachetul in care sta chiar Mendhand.
        static string FindPackage()
        {
            uint n = 1024, m = 256; var path = new System.Text.StringBuilder(1024); var family = new System.Text.StringBuilder(256);
            if (GetCurrentPackagePath(ref n, path) != 0 || GetCurrentPackageFamilyName(ref m, family) != 0) return null;
            return AppDomain.CurrentDomain.BaseDirectory.StartsWith(path.ToString().TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? family.ToString() : null;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackagePath(ref uint n, System.Text.StringBuilder s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFamilyName(ref uint n, System.Text.StringBuilder s);

        public static string DataFile(string name)
        {
            Try(() => Directory.CreateDirectory(DataDir), null);
            return Path.Combine(DataDir, name);
        }

        // Programul s-a numit Mendwise inainte de prima publicare.
        public static string OldDataDir { get { return Path.Combine(Path.GetDirectoryName(DataDir), "Mendwise"); } }

        // Muta fisierele versiunilor vechi. Nu inlocuieste nimic existent.
        public static void MigrateData(string oldDir)
        {
            foreach (var n in new[] { "jurnal.txt", "jocuri.txt", "limba.txt", "mod-joc.txt" })
            {
                string from = Path.Combine(oldDir, n), to = DataFile(n);
                Try(() => { if (File.Exists(from) && !File.Exists(to)) File.Move(from, to); return 0; }, 0);
            }
        }

        public static string LogPath
        {
            get { return DataFile("jurnal.txt"); }
        }

        public static void Log(string text)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Pentru interogari de sistem care pot lipsi pe unele PC-uri: esecul inseamna "necunoscut".
        public static T Try<T>(Func<T> f, T fallback)
        {
            try { return f(); }
            catch (Exception ex) { Debug.WriteLine(ex); return fallback; }
        }
    }

    // ---------------------------------------------------------------- Curatare

    public class JunkCategory
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public List<string> Roots = new List<string>();
        public int MinAgeDays;
        public string[] BlockedBy = new string[0];
        public bool IsRecycleBin;
        public bool Selected { get; set; }
        public long Size { get; set; }
        public int Count { get; set; }
        public string SizeText { get { return Util.Size(Size); } }
        public string CountText { get { return Count + (Count == 1 ? L.T(" fișier") : L.T(" fișiere")); } }
    }

    public class CleanResult
    {
        public long Freed;
        public int Deleted;
        public int Skipped;
        public List<string> Notes = new List<string>();
    }

    public static class Cleaner
    {
        // Cai fixe, nu variabile de mediu: un TEMP configurat gresit nu poate duce la stergeri in alta parte.
        public static List<JunkCategory> Categories()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var list = new List<JunkCategory>();

            list.Add(new JunkCategory
            {
                Id = "temp", Name = L.T("Fișiere temporare"), Selected = true, MinAgeDays = 2,
                Description = L.T("Resturi lăsate de programe, mai vechi de 2 zile"),
                Roots = new List<string> { Path.Combine(local, "Temp"), Path.Combine(win, "Temp") }
            });
            list.Add(new JunkCategory
            {
                Id = "erori", Name = L.T("Rapoarte de erori"), Selected = true, MinAgeDays = 7,
                Description = L.T("Rapoarte de blocare ale programelor, mai vechi de 7 zile"),
                Roots = new List<string> {
                    Path.Combine(local, "CrashDumps"),
                    Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"),
                    Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"),
                    Path.Combine(progData, @"Microsoft\Windows\WER\ReportArchive"),
                    Path.Combine(progData, @"Microsoft\Windows\WER\ReportQueue") }
            });
            AddChromium(list, "chrome", "Google Chrome", Path.Combine(local, @"Google\Chrome\User Data"), "chrome");
            AddChromium(list, "edge", "Microsoft Edge", Path.Combine(local, @"Microsoft\Edge\User Data"), "msedge");
            AddChromium(list, "brave", "Brave", Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"), "brave");
            AddChromium(list, "opera", "Opera", Path.Combine(local, @"Opera Software"), "opera");

            var ff = SubDirs(Path.Combine(local, @"Mozilla\Firefox\Profiles")).Select(p => Path.Combine(p, "cache2")).Where(Directory.Exists).ToList();
            if (ff.Count > 0) list.Add(Browser("firefox", "Firefox", ff, "firefox"));

            list.Add(new JunkCategory
            {
                Id = "cos", Name = L.T("Coșul de reciclare"), Selected = false, IsRecycleBin = true,
                Description = L.T("Golirea este definitivă. Verifică întâi ce e în el")
            });
            return list;
        }

        static JunkCategory Browser(string id, string name, List<string> roots, string process)
        {
            return new JunkCategory
            {
                Id = id, Name = L.T("Cache ") + name, Selected = true, Roots = roots, BlockedBy = new[] { process },
                Description = L.T("Nu atinge parolele, cookie-urile sau istoricul")
            };
        }

        static void AddChromium(List<JunkCategory> list, string id, string name, string userData, string process)
        {
            var roots = new List<string>();
            var profiles = new List<string>(SubDirs(userData));
            if (id == "opera") profiles.AddRange(profiles.ToArray().SelectMany(p => SubDirs(p)));
            foreach (var profile in profiles)
                foreach (var c in new[] { @"Cache\Cache_Data", @"Code Cache", "GPUCache" })
                {
                    var p = Path.Combine(profile, c);
                    if (Directory.Exists(p)) roots.Add(p);
                }
            if (roots.Count > 0) list.Add(Browser(id, name, roots, process));
        }

        static string[] SubDirs(string p)
        {
            try { return Directory.Exists(p) ? Directory.GetDirectories(p) : new string[0]; }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        static bool IsLink(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

        // Parcurge fisierele fara sa urmeze linkuri/jonctiuni, ca sa nu iasa niciodata din radacina.
        public static IEnumerable<FileInfo> Walk(string root, List<DirectoryInfo> dirs, CancellationToken ct, Func<DirectoryInfo, bool> skip = null)
        {
            var stack = new Stack<DirectoryInfo>();
            var r = new DirectoryInfo(root);
            if (!r.Exists || IsLink(r)) yield break;
            stack.Push(r);
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var d = stack.Pop();
                FileSystemInfo[] items;
                try
                {
                    d.Refresh();
                    if (!d.Exists || IsLink(d)) continue;
                    items = d.GetFileSystemInfos();
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (var i in items)
                {
                    if (IsLink(i)) continue;
                    var sub = i as DirectoryInfo;
                    if (sub != null)
                    {
                        if (skip != null && skip(sub)) continue;
                        stack.Push(sub);
                        if (dirs != null) dirs.Add(sub);
                    }
                    else yield return (FileInfo)i;
                }
            }
        }

        static bool OldEnough(FileSystemInfo f, int days)
        {
            if (days <= 0) return true;
            var cutoff = DateTime.UtcNow.AddDays(-days);
            return f.LastWriteTimeUtc < cutoff && f.CreationTimeUtc < cutoff;
        }

        public static void Measure(JunkCategory c, CancellationToken ct)
        {
            c.Size = 0; c.Count = 0;
            if (c.IsRecycleBin)
            {
                var q = new SHQUERYRBINFO(); q.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                if (SHQueryRecycleBin(null, ref q) == 0) { c.Size = q.i64Size; c.Count = (int)q.i64NumItems; }
                return;
            }
            foreach (var root in c.Roots)
                foreach (var f in Walk(root, null, ct))
                {
                    try { if (OldEnough(f, c.MinAgeDays)) { c.Size += f.Length; c.Count++; } }
                    catch (IOException) { }
                }
        }

        public static CleanResult Clean(IEnumerable<JunkCategory> cats, CancellationToken ct)
        {
            var res = new CleanResult();
            foreach (var c in cats)
            {
                if (c.IsRecycleBin)
                {
                    if (c.Count == 0) continue;
                    int hr = SHEmptyRecycleBin(IntPtr.Zero, null, 7); // fara dialog, progres sau sunet
                    if (hr == 0) { res.Freed += c.Size; res.Deleted += c.Count; }
                    else res.Notes.Add(L.T("Coșul de reciclare nu a putut fi golit."));
                    continue;
                }
                if (IsRunning(c.BlockedBy))
                {
                    res.Notes.Add(c.Name + L.T(": sărit, pentru că browserul este deschis."));
                    continue;
                }
                foreach (var root in c.Roots) CleanRoot(root, c.MinAgeDays, res, ct);
            }
            Util.Log(L.T("Curățare: ") + res.Deleted + L.T(" fișiere șterse, ") + Util.Size(res.Freed) + L.T(" eliberați, ") + res.Skipped + L.T(" sărite."));
            return res;
        }

        static bool IsRunning(string[] names)
        {
            foreach (var n in names)
            {
                var ps = Process.GetProcessesByName(n);
                foreach (var p in ps) p.Dispose();
                if (ps.Length > 0) return true;
            }
            return false;
        }

        public static void CleanRoot(string root, int minAgeDays, CleanResult res, CancellationToken ct)
        {
            var dirs = new List<DirectoryInfo>();
            var oldDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Walk(root, dirs, ct))
            {
                try
                {
                    if (!OldEnough(f, minAgeDays)) continue;
                    long len = f.Length;
                    f.Delete();
                    res.Freed += len; res.Deleted++;
                }
                catch (IOException) { res.Skipped++; }            // folosit de un program
                catch (UnauthorizedAccessException) { res.Skipped++; }
            }
            // Doar dosarele ramase goale, de jos in sus. Data de creare: stergerea fisierelor schimba data modificarii.
            foreach (var d in dirs.OrderByDescending(x => x.FullName.Length))
            {
                try
                {
                    if (minAgeDays > 0 && d.CreationTimeUtc >= DateTime.UtcNow.AddDays(-minAgeDays)) continue;
                    if (!d.EnumerateFileSystemInfos().Any()) d.Delete(false);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);
    }

    // ---------------------------------------------------------------- Pornire automata

    public class StartupEntry
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public bool Enabled { get; set; }
        public bool Machine;
        public string ApprovedKey;
        public string ValueName;
        public string Scope { get { return Machine ? L.T("Toți utilizatorii") : L.T("Doar tu"); } }
        public string StateText { get { return Enabled ? L.T("Pornește cu Windows") : L.T("Dezactivat"); } }
        public string ButtonText { get { return Util.Packaged ? L.T("Setări") : Enabled ? L.T("Dezactivează") : L.T("Activează"); } }
    }

    public static class StartupManager
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Run32Key = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        static RegistryKey Hive(bool machine)
        {
            return RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
        }

        public static List<StartupEntry> List()
        {
            var list = new List<StartupEntry>();
            FromRun(list, false, RunKey, "Run");
            FromRun(list, true, RunKey, "Run");
            FromRun(list, true, Run32Key, "Run32");
            FromFolder(list, false, Environment.SpecialFolder.Startup);
            FromFolder(list, true, Environment.SpecialFolder.CommonStartup);
            return list.OrderByDescending(e => e.Enabled).ThenBy(e => e.Name).ToList();
        }

        static void FromRun(List<StartupEntry> list, bool machine, string key, string approved)
        {
            using (var h = Hive(machine))
            using (var k = h.OpenSubKey(key))
            {
                if (k == null) return;
                foreach (var v in k.GetValueNames())
                    if (v != "") Add(list, machine, v, Convert.ToString(k.GetValue(v)), Approved + approved, v);
            }
        }

        static void FromFolder(List<StartupEntry> list, bool machine, Environment.SpecialFolder folder)
        {
            string dir = Environment.GetFolderPath(folder);
            if (dir == "" || !Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir))
                if (!f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    Add(list, machine, Path.GetFileNameWithoutExtension(f), f, Approved + "StartupFolder", Path.GetFileName(f));
        }

        static void Add(List<StartupEntry> list, bool machine, string name, string cmd, string approvedKey, string valueName)
        {
            bool enabled = true;
            using (var h = Hive(machine))
            using (var k = h.OpenSubKey(approvedKey))
            {
                var b = k == null ? null : k.GetValue(valueName) as byte[];
                if (b != null && b.Length > 0) enabled = IsEnabled(b);
            }
            list.Add(new StartupEntry { Name = name, Command = cmd, Machine = machine, ApprovedKey = approvedKey, ValueName = valueName, Enabled = enabled });
        }

        public static bool IsEnabled(byte[] b) { return (b[0] & 1) == 0; }

        // Acelasi format ca Task Manager: 02 = activ, 03 + data = dezactivat. Intrarea originala ramane neatinsa.
        public static byte[] StateBytes(bool enabled)
        {
            var b = new byte[12];
            b[0] = (byte)(enabled ? 2 : 3);
            if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
            return b;
        }

        public static void SetEnabled(StartupEntry e, bool enabled)
        {
            using (var h = Hive(e.Machine))
            using (var k = h.CreateSubKey(e.ApprovedKey))
                k.SetValue(e.ValueName, StateBytes(enabled), RegistryValueKind.Binary);
            e.Enabled = enabled;
            Util.Log(L.T("Pornire automată: ") + e.Name + " -> " + (enabled ? L.T("activat") : L.T("dezactivat")));
        }
    }

    // ---------------------------------------------------------------- Programe instalate

    public class InstalledProgram
    {
        public string Name { get; set; }
        public string Version { get; set; }
        public string Publisher { get; set; }
        public string UninstallCommand;
        public long Size { get; set; }
        public string SizeText { get { return Size > 0 ? Util.Size(Size) : ""; } }
        public string Details { get { return string.Join("  ·  ", new[] { Publisher, Version }.Where(s => !string.IsNullOrEmpty(s))); } }
    }

    public static class Programs
    {
        public static List<InstalledProgram> List()
        {
            const string p = @"Microsoft\Windows\CurrentVersion\Uninstall";
            var all = new List<InstalledProgram>();
            Read(all, RegistryHive.LocalMachine, @"Software\" + p);
            Read(all, RegistryHive.LocalMachine, @"Software\WOW6432Node\" + p);
            Read(all, RegistryHive.CurrentUser, @"Software\" + p);
            return all.GroupBy(x => x.Name + "|" + x.Version).Select(g => g.First()).OrderBy(x => x.Name).ToList();
        }

        static void Read(List<InstalledProgram> all, RegistryHive hive, string path)
        {
            using (var h = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
            using (var root = h.OpenSubKey(path))
            {
                if (root == null) return;
                foreach (var n in root.GetSubKeyNames())
                    using (var k = root.OpenSubKey(n))
                    {
                        if (k == null) continue;
                        var name = k.GetValue("DisplayName") as string;
                        var cmd = k.GetValue("UninstallString") as string;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(cmd)) continue;
                        if (Convert.ToString(k.GetValue("SystemComponent")) == "1" || k.GetValue("ParentKeyName") != null) continue;
                        long kb = 0; long.TryParse(Convert.ToString(k.GetValue("EstimatedSize")), out kb);
                        all.Add(new InstalledProgram
                        {
                            Name = name.Trim(), UninstallCommand = cmd, Size = kb * 1024,
                            Version = k.GetValue("DisplayVersion") as string, Publisher = k.GetValue("Publisher") as string
                        });
                    }
            }
        }

        // Desparte "C:\cale cu spatii\u.exe /arg" in executabil + argumente.
        public static string[] Split(string cmd)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\""))
            {
                int e = cmd.IndexOf('"', 1);
                if (e > 0) return new[] { cmd.Substring(1, e - 1), cmd.Substring(e + 1).Trim() };
            }
            int from = 0;
            while (true)
            {
                int i = cmd.IndexOf(".exe", from, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                int end = i + 4;
                if (end == cmd.Length || cmd[end] == ' ') return new[] { cmd.Substring(0, end), cmd.Substring(end).Trim() };
                from = end;
            }
            int s = cmd.IndexOf(' ');
            return s < 0 ? new[] { cmd, "" } : new[] { cmd.Substring(0, s), cmd.Substring(s + 1).Trim() };
        }

        public static void Uninstall(InstalledProgram p)
        {
            var c = Split(p.UninstallCommand);
            if (Path.GetFileNameWithoutExtension(c[0]).Equals("msiexec", StringComparison.OrdinalIgnoreCase))
                c[1] = System.Text.RegularExpressions.Regex.Replace(c[1], @"^/I\s*(?=\{)", "/X", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Process.Start(new ProcessStartInfo(c[0], c[1]) { UseShellExecute = true });
            Util.Log(L.T("Dezinstalare pornită: ") + p.Name);
        }
    }

    // ---------------------------------------------------------------- Fisiere mari

    public class BigFile
    {
        public string Path { get; set; }
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
        public string Folder { get { return System.IO.Path.GetDirectoryName(Path); } }
        public long Size { get; set; }
        public string SizeText { get { return Util.Size(Size); } }
    }

    public static class BigFiles
    {
        public static List<BigFile> Find(string root, long min, int max, CancellationToken ct)
        {
            var found = new List<BigFile>();
            // AppData contine fisierele de lucru ale programelor, deci nu e un loc de unde sa stergi manual.
            foreach (var f in Cleaner.Walk(root, null, ct, d => d.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase)))
            {
                try { if (f.Length >= min) found.Add(new BigFile { Path = f.FullName, Size = f.Length }); }
                catch (IOException) { }
            }
            return found.OrderByDescending(x => x.Size).Take(max).ToList();
        }
    }

    // ---------------------------------------------------------------- Starea sistemului

    public class DiskSpace
    {
        public string Name; public long Free; public long Total;
        public double FreePercent { get { return Total == 0 ? 0 : 100.0 * Free / Total; } }
    }

    public class ProcessUse
    {
        public string Name { get; set; }
        public long Memory { get; set; }
        public string MemoryText { get { return Util.Size(Memory); } }
    }

    public class Issue
    {
        public int Severity;               // 3 = grav, 2 = atentie, 1 = mic
        public string Title { get; set; }
        public string Detail { get; set; }
        public string ActionId { get; set; }
        public string Color { get { return Severity == 3 ? "#F0716A" : Severity == 2 ? "#E8B04B" : "#7FA7D9"; } }
        public int Points { get { return Severity == 3 ? 25 : Severity == 2 ? 10 : 4; } }
    }

    public class ScanResult
    {
        public DateTime Time = DateTime.Now;
        public string Os = "", Cpu = "";
        public long RamTotal, RamUsed;
        public TimeSpan Uptime;
        public List<DiskSpace> Disks = new List<DiskSpace>();
        public List<string> DiskHealth = new List<string>();
        public bool DiskBad;
        public bool? AntivirusOn, AntivirusUpdated, FirewallOn, UacOn;
        public string AntivirusName = "";
        public bool RebootPending;
        public int? Crashes, BlueScreens, DiskErrors;
        public DateTime? LastCrash;
        public int? DaysSinceCrash { get { return LastCrash.HasValue ? (int?)Math.Max(0, (int)(Time - LastCrash.Value).TotalDays) : null; } }
        public string LastCrashText { get { return LastCrash.HasValue ? L.T("Ultima: ") + L.Date(LastCrash.Value) + (DaysSinceCrash == 0 ? L.T(" (în ultimele 24 de ore).") : DaysSinceCrash == 1 ? L.T(" (acum o zi).") : L.T(" (acum ") + DaysSinceCrash + (DaysSinceCrash >= 20 ? L.T(" de zile).") : L.T(" zile)."))) : ""; } }
        public List<JunkCategory> Junk = new List<JunkCategory>();
        public List<StartupEntry> Startup = new List<StartupEntry>();
        public List<ProcessUse> TopProcesses = new List<ProcessUse>();
        public List<Issue> Issues = new List<Issue>();
        public int Score;
        public long JunkSize { get { return Junk.Where(j => !j.IsRecycleBin).Sum(j => j.Size); } }
    }

    public static class Scanner
    {
        public static ScanResult Run(Action<string> progress, CancellationToken ct)
        {
            var r = new ScanResult();
            progress(L.T("Citesc informațiile despre sistem..."));
            r.Os = Util.Try(() => WmiFirst(@"root\cimv2", "SELECT Caption FROM Win32_OperatingSystem", "Caption"), "");
            r.Cpu = Util.Try(() => WmiFirst(@"root\cimv2", "SELECT Name FROM Win32_Processor", "Name"), "");
            var mem = Live.Memory(); r.RamTotal = mem[0]; r.RamUsed = mem[1];
            r.Uptime = TimeSpan.FromMilliseconds(GetTickCount64());
            foreach (var d in DriveInfo.GetDrives())
                if (d.DriveType == DriveType.Fixed && d.IsReady)
                    r.Disks.Add(new DiskSpace { Name = d.Name.TrimEnd('\\'), Free = d.AvailableFreeSpace, Total = d.TotalSize });
            r.TopProcesses = Live.TopProcesses(6);

            progress(L.T("Verific discurile..."));
            Util.Try(() => { ReadDiskHealth(r); return 0; }, 0);
            r.DiskErrors = CountEvents("(Provider[@Name='disk'] and (EventID=7 or EventID=51 or EventID=153))");
            // Un ecran albastru lasa ambele evenimente, deci se numara separat, nu se aduna.
            r.Crashes = CountEvents("(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41)");
            r.LastCrash = LastEvent("(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41)");
            r.BlueScreens = CountEvents("(Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001)");

            progress(L.T("Verific securitatea..."));
            Util.Try(() => { ReadAntivirus(r); return 0; }, 0);
            r.FirewallOn = Util.Try(() => ReadFirewall(), (bool?)null);
            r.UacOn = Util.Try(() => (bool?)(Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 1)) == 1), (bool?)null);
            r.RebootPending = KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")
                           || KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");

            progress(L.T("Verific programele care pornesc cu Windows..."));
            r.Startup = StartupManager.List();

            r.Junk = Cleaner.Categories();
            foreach (var c in r.Junk) { progress(L.T("Caut: ") + c.Name + "..."); Cleaner.Measure(c, ct); }

            Evaluate(r);
            return r;
        }

        // Scorul e transparent: 100 minus punctele fiecarei probleme afisate.
        public static void Evaluate(ScanResult r)
        {
            r.Issues.Clear();
            if (r.DiskBad) Add(r, 3, L.T("Un disc raportează probleme"), L.T("Fă acum o copie de siguranță a fișierelor importante. ") + string.Join("; ", r.DiskHealth), "disc");
            if (r.DiskErrors > 0) Add(r, 2, L.T("Erori de disc în ultimele 30 de zile"), r.DiskErrors + L.T(" erori în jurnalul Windows. Verifică discul și cablul lui."), "chkdsk");
            if (r.AntivirusOn == false) Add(r, 3, L.T("Antivirusul este oprit"), L.T("Nu am găsit niciun antivirus activ."), "securitate");
            else if (r.AntivirusUpdated == false) Add(r, 2, L.T("Antivirusul nu este actualizat"), r.AntivirusName, "securitate");
            if (r.FirewallOn == false) Add(r, 3, L.T("Firewall-ul Windows este oprit"), L.T("Dacă folosești firewall-ul altui program de securitate, e normal."), "firewall");
            if (r.UacOn == false) Add(r, 2, L.T("Controlul contului (UAC) este oprit"), L.T("Programele pot primi drepturi de administrator fără să te întrebe."), "uac");
            foreach (var d in r.Disks)
            {
                if (d.FreePercent < 5 && d.Free < 20L << 30) Add(r, 3, L.T("Discul ") + d.Name + L.T(" este aproape plin"), L.T("Mai ai ") + Util.Size(d.Free) + L.T(" liberi."), "disc");
                else if (d.FreePercent < 12 && d.Free < 50L << 30) Add(r, 2, L.T("Puțin spațiu pe discul ") + d.Name, L.T("Mai ai ") + Util.Size(d.Free) + L.T(" liberi."), "disc");
            }
            if (r.Crashes >= 3) AddCrashes(r);
            if (r.RamTotal > 0 && r.RamUsed > r.RamTotal * 0.88) Add(r, 2, L.T("Memoria RAM este aproape plină"), L.T("Închide programele de care nu ai nevoie."), "acasa");
            if (r.RebootPending) Add(r, 1, L.T("Windows așteaptă o repornire"), L.T("Repornește PC-ul ca să se termine actualizările."), null);
            if (r.Uptime.TotalDays >= 14) Add(r, 1, L.T("PC-ul nu a mai fost repornit de ") + (int)r.Uptime.TotalDays + L.T(" zile"), L.T("O repornire rezolvă multe încetiniri."), null);
            int on = r.Startup.Count(s => s.Enabled);
            if (on > 8) Add(r, on > 15 ? 2 : 1, on + L.T(" programe pornesc odată cu Windows"), L.T("Dezactivează-le pe cele de care nu ai nevoie imediat."), "pornire");
            if (r.JunkSize > 5L << 30) Add(r, 2, Util.Size(r.JunkSize) + L.T(" de fișiere inutile"), L.T("Pot fi șterse în siguranță."), "curatare");
            else if (r.JunkSize > 500L << 20) Add(r, 1, Util.Size(r.JunkSize) + L.T(" de fișiere inutile"), L.T("Pot fi șterse în siguranță."), "curatare");
            r.Issues = r.Issues.OrderByDescending(i => i.Severity).ToList();
            r.Score = Math.Max(0, 100 - r.Issues.Sum(i => i.Points));
        }

        // Cu cat a trecut mai mult de la ultima oprire, cu atat problema conteaza mai putin:
        // sub 7 zile = scor intreg, 7-13 zile = atentie (10 puncte), de la 14 zile = mic (4 puncte).
        static void AddCrashes(ScanResult r)
        {
            string detail = r.Crashes + L.T(" opriri în 30 de zile, ") + (r.BlueScreens ?? 0) + L.T(" cu ecran albastru. ") + r.LastCrashText;
            if (r.DaysSinceCrash >= 14)
                Add(r, 1, L.T("Opririle neașteptate par rezolvate"), detail + L.T(" Nu trebuie să faci nimic dacă nu reapar."), null);
            else
                Add(r, r.BlueScreens >= 5 && !(r.DaysSinceCrash >= 7) ? 3 : 2, L.T("PC-ul s-a oprit neașteptat de mai multe ori"), detail + L.T(" Începe cu testul de memorie RAM."), "memorie");
        }

        static void Add(ScanResult r, int sev, string title, string detail, string action)
        {
            r.Issues.Add(new Issue { Severity = sev, Title = title, Detail = detail, ActionId = action });
        }

        static string WmiFirst(string scope, string query, string prop)
        {
            using (var s = new ManagementObjectSearcher(scope, query))
            using (var c = s.Get())
                foreach (ManagementObject o in c) using (o) return Convert.ToString(o[prop]).Trim();
            return "";
        }

        static void ReadDiskHealth(ScanResult r)
        {
            using (var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, HealthStatus, MediaType FROM MSFT_PhysicalDisk"))
            using (var c = s.Get())
                foreach (ManagementObject o in c)
                    using (o)
                    {
                        int h = Convert.ToInt32(o["HealthStatus"]), m = Convert.ToInt32(o["MediaType"]);
                        string type = m == 4 ? "SSD" : m == 3 ? "HDD" : L.T("disc necunoscut");
                        string state = h == 0 ? L.T("sănătos") : h == 1 ? L.T("AVERTISMENT") : h == 2 ? L.T("DEFECT") : L.T("stare necunoscută");
                        if (h == 1 || h == 2) r.DiskBad = true;
                        r.DiskHealth.Add(Convert.ToString(o["FriendlyName"]).Trim() + " (" + type + "): " + state);
                    }
        }

        static void ReadAntivirus(ScanResult r)
        {
            using (var s = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
            using (var c = s.Get())
            {
                bool on = false, updated = false; var names = new List<string>();
                foreach (ManagementObject o in c)
                    using (o)
                    {
                        long st = Convert.ToInt64(o["productState"]);
                        if (((st >> 12) & 0xF) != 1) continue;
                        on = true; names.Add(Convert.ToString(o["displayName"]));
                        if ((st & 0xF0) == 0) updated = true;
                    }
                r.AntivirusOn = on; r.AntivirusName = string.Join(", ", names);
                if (on) r.AntivirusUpdated = updated;
            }
        }

        static bool? ReadFirewall()
        {
            dynamic fw = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
            int current = fw.CurrentProfileTypes;
            foreach (int p in new[] { 1, 2, 4 })
                if ((current & p) != 0 && !(bool)fw.FirewallEnabled[p]) return false;
            return true;
        }

        static bool KeyExists(string path)
        {
            using (var h = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = h.OpenSubKey(path)) return k != null;
        }

        static DateTime? LastEvent(string filter)
        {
            return Util.Try(() =>
            {
                var q = new EventLogQuery("System", PathType.LogName, "*[System[" + filter + "]]") { ReverseDirection = true };
                using (var reader = new EventLogReader(q))
                using (var e = reader.ReadEvent()) return e == null ? null : e.TimeCreated;
            }, (DateTime?)null);
        }

        static int? CountEvents(string filter)
        {
            return Util.Try(() =>
            {
                var q = new EventLogQuery("System", PathType.LogName, "*[System[" + filter + " and TimeCreated[timediff(@SystemTime) <= 2592000000]]]");
                int n = 0;
                using (var reader = new EventLogReader(q))
                    for (var e = reader.ReadEvent(); e != null; e = reader.ReadEvent()) { e.Dispose(); n++; }
                return (int?)n;
            }, (int?)null);
        }

        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    }

    public static class Live
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX { public uint len, load; public ulong total, avail, a, b, c, d, e; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        static long lastIdle, lastTotal;

        public static long[] Memory()
        {
            var m = new MEMORYSTATUSEX(); m.len = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            GlobalMemoryStatusEx(ref m);
            return new[] { (long)m.total, (long)(m.total - m.avail) };
        }

        public static double Cpu()
        {
            long i, k, u; GetSystemTimes(out i, out k, out u);
            long total = k + u, dt = total - lastTotal, di = i - lastIdle;
            lastTotal = total; lastIdle = i;
            return dt <= 0 ? 0 : Math.Max(0, Math.Min(100, 100.0 * (dt - di) / dt));
        }

        public static List<ProcessUse> TopProcesses(int n)
        {
            var sums = new Dictionary<string, long>();
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    long v; sums.TryGetValue(p.ProcessName, out v);
                    sums[p.ProcessName] = v + p.PrivateMemorySize64;
                }
            return sums.OrderByDescending(x => x.Value).Take(n).Select(x => new ProcessUse { Name = x.Key, Memory = x.Value }).ToList();
        }
    }

    // ---------------------------------------------------------------- Unelte Windows

    public class Tool
    {
        public string Id { get; set; }
        string name, description; // traduse la afisare, pentru ca lista este statica
        public string Name { get { return L.T(name); } set { name = value; } }
        public string Description { get { return L.T(description); } set { description = value; } }
        public bool Admin;
        public string File, Args;
        public string ButtonText { get { return File.StartsWith("ms-") || File.StartsWith("windowsdefender") || File.EndsWith("Settings.exe") || File.EndsWith("mdsched.exe") ? L.T("Deschide") : L.T("Pornește"); } }
    }

    public static class Tools
    {
        static string Sys(string f) { return Path.Combine(Environment.SystemDirectory, f); }
        static Tool Cmd(string id, string name, string desc, bool admin, string command)
        {
            return new Tool { Id = id, Name = name, Description = desc, Admin = admin, File = Sys("cmd.exe"), Args = "/k " + command };
        }

        public static readonly List<Tool> All = new List<Tool> {
            Cmd("sfc", "Repară fișierele Windows", "SFC caută și înlocuiește fișierele de sistem corupte. 5-15 minute.", true, Sys("sfc.exe") + " /scannow"),
            Cmd("dism", "Repară imaginea Windows", "DISM, pentru cazul în care SFC nu reușește. Descarcă fișiere de la Microsoft.", true, Sys("dism.exe") + " /Online /Cleanup-Image /RestoreHealth"),
            Cmd("componente", "Curăță actualizările vechi", "Eliberează spațiu ocupat de versiuni înlocuite ale Windows Update.", true, Sys("dism.exe") + " /Online /Cleanup-Image /StartComponentCleanup"),
            Cmd("chkdsk", "Verifică discul C:", "Caută erori în sistemul de fișiere, fără repornire.", true, Sys("chkdsk.exe") + " C: /scan"),
            Cmd("optimizare", "Optimizează discul C:", "TRIM pentru SSD, defragmentare pentru HDD. Windows alege singur.", true, Sys("defrag.exe") + " C: /O /U"),
            new Tool { Id = "restaurare", Name = "Creează un punct de restaurare", Description = "Ca să poți reveni dacă ceva nu merge. Windows permite unul la 24 de ore.", Admin = true,
                File = Sys(@"WindowsPowerShell\v1.0\powershell.exe"), Args = "-NoProfile -NoExit -Command \"Checkpoint-Computer -Description 'Mendhand' -RestorePointType MODIFY_SETTINGS; Write-Host 'OK'\"" },
            new Tool { Id = "memorie", Name = "Testează memoria RAM", Description = "Pentru ecrane albastre și blocaje. Salvează tot înainte: testul cere repornirea PC-ului.", Admin = true, File = Sys("mdsched.exe"), Args = "" },
            Cmd("dns", "Golește memoria DNS", "Ajută când unele site-uri nu se mai deschid.", false, Sys("ipconfig.exe") + " /flushdns"),
            Cmd("actualizari", "Caută actualizări de programe", "Afișează programele care au o versiune nouă (winget). Nu instalează nimic.", false, "winget upgrade"),
            new Tool { Id = "securitate", Name = "Securitate Windows", Description = "Antivirus și scanări.", File = "windowsdefender:", Args = "" },
            new Tool { Id = "firewall", Name = "Firewall", Description = "Setările firewall-ului Windows.", File = "windowsdefender://network/", Args = "" },
            new Tool { Id = "uac", Name = "Controlul contului (UAC)", Description = "Când te întreabă Windows înainte de modificări.", File = Sys("UserAccountControlSettings.exe"), Args = "" },
            new Tool { Id = "windowsupdate", Name = "Windows Update", Description = "Actualizările sistemului.", File = "ms-settings:windowsupdate", Args = "" }
        };

        public static void Run(Tool t)
        {
            var p = new ProcessStartInfo(t.File, t.Args) { UseShellExecute = true };
            if (t.Admin) p.Verb = "runas";
            var started = Process.Start(p);
            if (started != null) started.Dispose();
            Util.Log(L.T("Unealtă pornită: ") + t.Name);
        }
    }
}
