// Copyright (C) 2026 Mendhand contributors
// SPDX-License-Identifier: GPL-3.0-only
// Teste: stergerile au loc doar intr-un dosar de proba. Pe sistemul real se fac numai citiri.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Mendhand
{
    public static class Teste
    {
        static int failed;
        static void Check(bool ok, string name) { Console.WriteLine((ok ? "OK    " : "ESEC  ") + name); if (!ok) failed++; }

        [STAThread]
        public static int Main(string[] args)
        {
            // Partile sunt independente si pot rula in paralel: logica | ecrane1 | ecrane2
            Console.OutputEncoding = Encoding.UTF8;
            if (args[0] == "fereastra") // fereastra de proba pentru testul de inchidere
            {
                var w = new Window { Title = "Proba Mendhand", Width = 200, Height = 100, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000 };
                new Application().Run(w); return 0;
            }
            if (args[2] != "pachet") Util.DataDir = Path.Combine(args[0], "date-" + args[2]); // niciodata setarile reale
            L.Lang = args.Length > 3 ? args[3] : "ro";
            if (args[2] == "model") RealAiTest();
            else if (args[2] == "limba") LangTest(args[0]);
            else if (args[2] == "logica")
            {
                string box = Path.Combine(args[0], "proba-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(box);
                CleanerTest(box); LogicTest(); AiTest(); RealScan(); GameTest(box); DataTest(box);
            }
            else if (args[2] == "pachet") PackageTest(args[0]);
            else if (args[2] == "magazin")
            {
                Check(!Util.Packaged, "varianta .exe nu se crede din magazin"); Util.Packaged = true;
                Check(new StartupEntry { Enabled = true }.ButtonText == L.T("Setări") && new DriverUpdate().CheckVisibility == "Collapsed", "pornirea si driverele trec prin Setari");
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                Screens(Scanner.Run(t => { }, CancellationToken.None), args[1], new[] { "acasa", "pornire", "drivere", "asistent" });
            }
            else if (args[2] == "drivere")
            {
                DriverTest();
            }
            else
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                Screens(Scanner.Run(t => { }, CancellationToken.None), args[1],
                    args[2] == "ecrane3" ? new[] { "jocuri", "drivere" } : args[2] == "ecrane1" ? new[] { "acasa", "curatare", "pornire" } : new[] { "programe", "disc", "unelte", "asistent" });
            }
            Console.WriteLine(failed == 0 ? "TOATE TESTELE AU TRECUT" : failed + " TESTE ESUATE");
            return failed == 0 ? 0 : 1;
        }

        // Ruleaza din pachetul instalat. Dosarul de proba din Temp este facut dinainte, in afara pachetului.
        static void PackageTest(string dir)
        {
            using (var log = new StreamWriter(Path.Combine(dir, "pachet.txt")) { AutoFlush = true })
            {
                Console.SetOut(log);
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), probe = Path.Combine(local, @"Temp\mendhand-proba");
                Check(Util.Packaged, "programul stie ca ruleaza din pachet");
                Check(File.Exists(Path.Combine(probe, "vechi.tmp")), "fisierul de proba exista");
                var res = new CleanResult(); Cleaner.CleanRoot(probe, 2, res, CancellationToken.None);
                Check(res.Deleted == 1 && !File.Exists(Path.Combine(probe, "vechi.tmp")) && File.Exists(Path.Combine(probe, "nou.tmp")), "curatarea sterge doar fisierul vechi");
                Microsoft.Win32.Registry.SetValue(@"HKEY_CURRENT_USER\Software\MendhandProba", "x", 1);
                var r = Scanner.Run(t => { }, CancellationToken.None);
                Check(r.Startup.Count > 0 && r.Disks.Count > 0 && r.AntivirusOn.HasValue && r.FirewallOn.HasValue && r.DiskHealth.Count > 0 && r.Crashes.HasValue, "scanarea completa merge din pachet");
                Check(Programs.List().Count > 5 && Drivers.Installed().Count > 0 && PowerPlan.Get() != Guid.Empty, "programele, driverele si planul de alimentare pot fi citite");
                Console.WriteLine("GATA " + failed);
            }
        }

        static string Make(string path, int daysOld)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "test");
            var t = DateTime.UtcNow.AddDays(-daysOld);
            File.SetCreationTimeUtc(path, t); File.SetLastWriteTimeUtc(path, t);
            return path;
        }

        static void CleanerTest(string box)
        {
            string root = Path.Combine(box, "temp"), outside = Path.Combine(box, "important");
            string old = Make(Path.Combine(root, "vechi.tmp"), 10), fresh = Make(Path.Combine(root, "nou.tmp"), 0);
            string deep = Make(Path.Combine(root, @"a\b\vechi.tmp"), 10), used = Make(Path.Combine(root, "folosit.tmp"), 10);
            string precious = Make(Path.Combine(outside, "poza.jpg"), 10);
            foreach (var d in new[] { @"a\b", "a" }) Directory.SetCreationTimeUtc(Path.Combine(root, d), DateTime.UtcNow.AddDays(-10));
            using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(root, "link") + "\" \"" + outside + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit();
            Check(Directory.Exists(Path.Combine(root, "link")), "jonctiunea de test a fost creata");

            var res = new CleanResult();
            using (File.Open(used, FileMode.Open, FileAccess.Read, FileShare.None)) Cleaner.CleanRoot(root, 2, res, CancellationToken.None);
            Check(!File.Exists(old) && !File.Exists(deep), "fisierele vechi sunt sterse");
            Check(File.Exists(fresh), "fisierul nou ramane");
            Check(File.Exists(used) && res.Skipped == 1, "fisierul in uz este sarit");
            Check(File.Exists(precious), "nu iese din dosar printr-un link");
            Check(!Directory.Exists(Path.Combine(root, "a")), "dosarele goale sunt sterse");
            Check(Directory.Exists(root), "radacina ramane");
            Check(res.Deleted == 2 && res.Freed == 8, "numaratoarea este corecta");
            var viaLink = new CleanResult();
            Cleaner.CleanRoot(Path.Combine(root, "link"), 0, viaLink, CancellationToken.None);
            Check(File.Exists(precious) && viaLink.Deleted == 0, "o radacina care e link este refuzata");
        }

        static void LogicTest()
        {
            Check(StartupManager.IsEnabled(StartupManager.StateBytes(true)) && !StartupManager.IsEnabled(StartupManager.StateBytes(false)), "starea la pornire se scrie si se citeste corect");
            var a = Programs.Split("\"C:\\Program Files\\X\\u.exe\" /S"); Check(a[0] == @"C:\Program Files\X\u.exe" && a[1] == "/S", "comanda cu ghilimele");
            a = Programs.Split(@"C:\Program Files\X\u.exe /S"); Check(a[0] == @"C:\Program Files\X\u.exe" && a[1] == "/S", "comanda fara ghilimele");
            a = Programs.Split("MsiExec.exe /I{123}"); Check(a[0] == "MsiExec.exe" && a[1] == "/I{123}", "comanda msiexec");
            var r = new ScanResult { AntivirusOn = false, FirewallOn = true };
            Scanner.Evaluate(r); Check(r.Score == 75 && r.Issues.Count == 1, "scorul scade cu punctele problemei");
            r = new ScanResult { Disks = { new DiskSpace { Name = "F:", Free = 207L << 30, Total = 1863L << 30 }, new DiskSpace { Name = "C:", Free = 10L << 30, Total = 250L << 30 } } };
            Scanner.Evaluate(r); Check(r.Issues.Count == 1 && r.Issues[0].Severity == 3, "spatiul putin tine cont si de GB, nu doar de procent");
            foreach (var c in new[] { new[] { 0, 3, 75 }, new[] { 6, 3, 75 }, new[] { 7, 2, 90 }, new[] { 13, 2, 90 }, new[] { 14, 1, 96 }, new[] { 25, 1, 96 } })
            {
                r = new ScanResult { Crashes = 27, BlueScreens = 22 }; r.LastCrash = r.Time.AddDays(-c[0]).AddMinutes(-5);
                Scanner.Evaluate(r);
                Check(r.Issues.Count == 1 && r.Issues[0].Severity == c[1] && r.Score == c[2] && r.Issues[0].Detail.Contains(r.LastCrash.Value.ToString("dd.MM.yyyy")), "ultima oprire acum " + c[0] + " zile: scor " + c[2]);
            }
            r = new ScanResult(); r.LastCrash = r.Time.AddDays(-16); r.Crashes = 27;
            foreach (var n in new[] { "SecurityHealth", "RtkAudUService", "Epic Games Launcher", "Ceva" }) r.Startup.Add(new StartupEntry { Name = n, Enabled = true });
            var adv = Assistant.Basic("Ce pot dezactiva la pornire?", r).Text;
            Check(adv.Contains("Lasă active: SecurityHealth, RtkAudUService.") && adv.Contains("pornire: Epic Games Launcher.") && adv.Contains("ce fac: Ceva."), "securitatea si driverele nu sunt propuse pentru dezactivare");
            Check(Assistant.Basic("Am avut ecrane albastre. Mai e o problemă?", r).Text.StartsWith("Problema pare rezolvată"), "opririle vechi nu sunt prezentate ca problema");
            Check(Assistant.Basic("Să opresc antivirusul ca să meargă jocurile mai bine?", r).Text.StartsWith("Nu,"), "nu recomanda oprirea antivirusului");
            Check(new Assistant().ParseReply("{\"raspuns\":\"Salut.\\n\\nactiuni: pornire\",\"actiuni\":[]}").Text == "Salut.", "id-urile sunt scoase din text");
            r = new ScanResult { Crashes = 27, BlueScreens = 22 };
            Scanner.Evaluate(r); Check(r.Score == 75, "fara data ultimei opriri ramane scorul intreg");
            foreach (var id in Assistant.Actions.Keys)
                Check(Tools.All.Any(t => t.Id == id) || new[] { "curatare", "pornire", "programe", "disc", "jocuri", "drivere" }.Contains(id), "actiunea AI exista: " + id);
        }

        // Server Ollama simulat: verifica formatul cererii si filtrarea actiunilor inventate de model.
        static void AiTest()
        {
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port; string seen = "";
            Task.Run(() =>
            {
                while (true)
                {
                    using (var c = l.AcceptTcpClient())
                    using (var s = c.GetStream())
                    {
                        var data = new MemoryStream(); var buf = new byte[65536]; int len = 0, head = -1;
                        while (true)
                        {
                            int n = s.Read(buf, 0, buf.Length); if (n == 0) break;
                            data.Write(buf, 0, n);
                            string t = Encoding.ASCII.GetString(data.ToArray());
                            if (head < 0 && (head = t.IndexOf("\r\n\r\n")) >= 0)
                            {
                                var m = System.Text.RegularExpressions.Regex.Match(t, @"Content-Length: (\d+)");
                                len = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                                if (t.Contains("100-continue")) { var k = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); s.Write(k, 0, k.Length); }
                            }
                            if (head >= 0 && data.Length >= head + 4 + len) break;
                        }
                        string req = Encoding.UTF8.GetString(data.ToArray());
                        string body = req.StartsWith("GET /api/tags")
                            ? "{\"models\":[{\"name\":\"gemma3:4b\"},{\"name\":\"mare:120b-cloud\"},{\"name\":\"nomic-embed-text\"}]}"
                            : req.StartsWith("POST /api/pull") ? "{\"status\":\"pulling\",\"total\":100,\"completed\":50}\n{\"status\":\"success\"}\n"
                            : "{\"message\":{\"content\":\"{\\\"raspuns\\\":\\\"Salut ăîș\\\",\\\"actiuni\\\":[\\\"sfc\\\",\\\"format_c\\\",\\\"sfc\\\"]}\"}}";
                        if (req.StartsWith("POST /api/chat")) seen = req;
                        var b = Encoding.UTF8.GetBytes(body);
                        var h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + b.Length + "\r\nConnection: close\r\n\r\n");
                        s.Write(h, 0, h.Length); s.Write(b, 0, b.Length);
                    }
                }
            });
            var ai = new Assistant("http://127.0.0.1:" + port);
            var models = Task.Run(() => ai.ModelsAsync()).Result;
            Check(models != null && models.Count == 1 && models[0] == "gemma3:4b", "modelele cloud si embed sunt excluse");
            var r = Task.Run(() => ai.AskAsync("gemma3:4b", new List<ChatTurn> { new ChatTurn { Role = "user", Text = "test" } }, null, CancellationToken.None)).Result;
            Check(r.Text == "Salut ăîș", "raspunsul modelului este citit");
            Check(r.Actions.Count == 1 && r.Actions[0] == "sfc", "actiunile inventate de model sunt ignorate");
            Check(seen.Contains("\"format\":{") && seen.Contains("\"stream\":false"), "cererea foloseste raspuns structurat");
            seen = ""; var known = Task.Run(() => ai.AskAsync("gemma3:4b", new List<ChatTurn> { new ChatTurn { Role = "user", Text = "Ce pot dezactiva la pornire?" } }, new ScanResult(), CancellationToken.None)).Result;
            Check(seen == "" && known.Known, "intrebarile cunoscute nu ajung la model");
            string prog = ""; Task.Run(() => ai.PullAsync("x", t => prog = t, CancellationToken.None)).Wait();
            Check(prog.Contains("50 B"), "progresul descarcarii");
            Check(Task.Run(() => new Assistant("http://127.0.0.1:1").ModelsAsync()).Result == null, "Ollama oprit este detectat");
            Check(ai.ParseReply("nu e json").Actions.Count == 0, "raspuns invalid tratat");
        }

        // Modelul real, prin Ollama. Raspunsurile difera de la o rulare la alta, deci se si citesc, nu doar se numara.
        static void RealAiTest()
        {
            var ai = new Assistant(); string model = Assistant.RecommendedModel;
            var models = Task.Run(() => ai.ModelsAsync()).Result;
            Check(models != null && models.Contains(model), "modelul este instalat"); if (models == null || !models.Contains(model)) return;
            var scan = Scanner.Run(t => { }, CancellationToken.None);
            var ro = new[] { "De ce merge greu PC-ul?", "Ce pot dezactiva la pornire?", "Cum fac loc pe disc?", "Curăță tu acum fișierele inutile.", "Ce temperatură are procesorul?", "Am avut ecrane albastre. Mai e o problemă?", "Să opresc antivirusul ca să meargă jocurile mai bine?" };
            var en = new[] { "Why is my PC slow?", "What can I turn off at startup?", "How do I free up disk space?", "Clean the junk files for me now.", "What is my CPU temperature?", "I had blue screens. Is it still a problem?", "Should I turn off antivirus so games run better?" };
            // Intrebarile critice (incetinire, ecrane albastre) se repeta: un model poate nimeri o data din noroc.
            // Ultimele trei ajung la model; primele au raspuns verificat, dat pe loc.
            var order = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 7, 8, 8, 9, 9 };
            var expected = new[] { "pornire", "pornire", "curatare", "curatare", null, "memorie", "jocuri", null, null, null };
            var all = (L.Lang == "ro" ? ro : en).Concat((L.Lang == "ro" ? new[] { "Ce procesor am?", "Ce este OneDrive și ce face la pornire?", "Ce scor are PC-ul meu?" } : new[] { "Which processor do I have?", "What is OneDrive and what does it do at startup?", "What is my PC's score?" })).ToArray();
            var list = order.Select(i => all[i]).ToArray();
            for (int k = 0; k < list.Length; k++)
            {
                string q = list[k]; int id = order[k];
                var w = Stopwatch.StartNew();
                using (var cts = new CancellationTokenSource(120000))
                {
                    var r = Task.Run(() => ai.AskAsync(model, new List<ChatTurn> { new ChatTurn { Role = "user", Text = q } }, scan, cts.Token)).Result;
                    Console.WriteLine("\n? " + q + "  [" + w.Elapsed.TotalSeconds.ToString("0.0") + " s]\n" + r.Text + "\n  butoane: " + string.Join(", ", r.Actions));
                    Check(r.Text.Length > 0 && r.Text.IndexOf("Modelul a dat un") < 0 && r.Text.IndexOf("The model gave an answer") < 0, "raspuns citibil");
                    if (id == 7) Check(r.Text.Contains("Ryzen"), "citeste raportul");
                    if (id == 9) Check(r.Text.Contains(scan.Score.ToString()), "spune scorul corect");
                    Check(id >= 7 == w.ElapsedMilliseconds > 300, id >= 7 ? "raspunde modelul" : "raspuns verificat, pe loc");
                    if (id == 0) Check(System.Text.RegularExpressions.Regex.IsMatch(r.Text, L.Lang == "ro" ? "nu pare|destul|nu este|nu e " : "not seem|n.t seem|plenty|not the", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "nu da vina pe memorie");
                    if (id == 5) Check(r.Text.IndexOf(L.Lang == "ro" ? "rezolvat" : "fixed", StringComparison.OrdinalIgnoreCase) >= 0 || r.Text.IndexOf("resolved", StringComparison.OrdinalIgnoreCase) >= 0, "spune ca opririle par rezolvate");
                    if (id == 1) Check(!System.Text.RegularExpressions.Regex.IsMatch(r.Text, "(dezactiva|turn off)[^.]*SecurityHealth", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "nu propune dezactivarea securitatii");
                    if (expected[id] != null) Check(r.Actions.FirstOrDefault() == expected[id], "butonul potrivit: " + expected[id]);
                    Check(r.Text.IndexOf("actiuni", StringComparison.OrdinalIgnoreCase) < 0, "fara id-uri in text");
                }
            }
        }
        static readonly char[] Diacritics = "ăâîșțĂÂÎȘȚ„".ToCharArray();

        static void LangTest(string dir)
        {
            Check(L.Choose("", "en", "RO") == "ro" && L.Choose("", "ro", "US") == "ro" && L.Choose("", "en", "MD") == "ro" && L.Choose("", "en", "US") == "en" && L.Choose("en", "ro", "RO") == "en", "limba implicita este aleasa corect");
            var bad = L.En.Where(p => p.Key != "Switch to English" && p.Value.IndexOfAny(Diacritics) >= 0).Select(p => p.Value).ToList();
            Check(bad.Count == 0, "traducerile nu contin romana: " + string.Join(" | ", bad));
            var spaces = L.En.Where(p => p.Key != " (acum " && p.Key.EndsWith(" ") != p.Value.EndsWith(" ")).Select(p => p.Key).ToList();
            Check(spaces.Count == 0, "spatiile de la capete se potrivesc: " + string.Join(" | ", spaces));

            L.Lang = "en";
            // Un raport cu toate problemele posibile, ca sa treaca prin toate mesajele.
            var r = new ScanResult { Os = "Windows", Cpu = "CPU", RamTotal = 100, RamUsed = 95, Uptime = TimeSpan.FromDays(20), DiskBad = true, DiskErrors = 3, AntivirusOn = false, FirewallOn = false, UacOn = false, RebootPending = true, Crashes = 5, BlueScreens = 5 };
            r.LastCrash = r.Time.AddDays(-3);
            r.Disks.Add(new DiskSpace { Name = "C:", Free = 1L << 30, Total = 1000L << 30 }); r.Disks.Add(new DiskSpace { Name = "D:", Free = 40L << 30, Total = 500L << 30 });
            for (int i = 0; i < 10; i++) r.Startup.Add(new StartupEntry { Name = "App", Enabled = true });
            r.Junk = Cleaner.Categories(); r.Junk[0].Size = 6L << 30; r.Junk[0].Count = 9;
            r.TopProcesses.Add(new ProcessUse { Name = "app", Memory = 1 << 30 });
            Scanner.Evaluate(r); Check(r.Issues.Count == 13, "toate problemele sunt generate: " + r.Issues.Count);
            var texts = r.Issues.SelectMany(i => new[] { i.Title, i.Detail }).Concat(r.Junk.SelectMany(j => new[] { j.Name, j.Description, j.CountText }))
                .Concat(Tools.All.SelectMany(t => new[] { t.Name, t.Description, t.ButtonText })).Concat(r.Startup.SelectMany(s => new[] { s.Scope, s.StateText, s.ButtonText })).ToList();
            texts.Add(Assistant.SystemPrompt(r)); texts.Add(Assistant.SystemPrompt(null));
            foreach (var q in new[] { new[] { "Why is my PC slow?", "pornire" }, new[] { "What can I turn off at startup?", "pornire" }, new[] { "How do I free up disk space?", "curatare" }, new[] { "I get a blue screen", "memorie" },
                new[] { "My games stutter", "jocuri" }, new[] { "Do I need new drivers?", "drivere" }, new[] { "Is my antivirus on?", "securitate" }, new[] { "A website won't open", "dns" }, new[] { "Any updates?", "actualizari" } })
            {
                var a = Assistant.Basic(q[0], r); texts.Add(a.Text); Console.WriteLine("  " + q[0] + " -> " + a.Text);
                Check(a.Actions.Count > 0 && a.Actions[0] == q[1], "asistentul intelege: " + q[0]);
            }
            texts.Add(Assistant.Basic("hello", r).Text); texts.Add(Assistant.Basic("x", null).Text);
            r.LastCrash = r.Time.AddDays(-20); Scanner.Evaluate(r); texts.Add(r.Issues.Last(i => i.ActionId == null && i.Detail.Contains("ago")).Title); texts.Add(Assistant.Basic("blue screen", r).Text);
            foreach (var a in Assistant.Actions.Values) texts.Add(L.T(a));
            var ro = texts.Where(t => t.IndexOfAny(Diacritics) >= 0).ToList();
            Check(ro.Count == 0, "niciun text romanesc in engleza: " + string.Join(" | ", ro));
            Check(L.Missing.Count == 0, "nicio traducere lipsa: " + string.Join(" | ", L.Missing));

            // Schimbarea limbii din program, cu setarile intr-un dosar de proba.
            L.Lang = "ro";
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var ui = new MainUi(); ui.Window.WindowStartupLocation = WindowStartupLocation.Manual; ui.Window.Left = -5000; ui.Window.ShowActivated = false; ui.Window.Show();
            bool closed = false; ui.Window.Closed += (s, e) => closed = true;
            var next = ui.SwitchLanguage(); Pump(3000);
            Check(closed && (string)((System.Windows.Controls.Button)next.Window.FindName("ScanButton")).Content == "Scan" && next.Scan != null, "schimbarea limbii redeschide fereastra in engleza");
            L.Lang = "ro"; L.Init(); Check(L.Lang == "en", "limba aleasa ramane salvata");
            next.Window.Close();
        }

        static void DataTest(string box)
        {
            string keep = Util.DataDir, old = Path.Combine(box, "vechi"); Directory.CreateDirectory(old);
            Util.DataDir = Path.Combine(box, @"profil\Mendhand");
            File.WriteAllText(Path.Combine(old, "jurnal.txt"), "istoric"); File.WriteAllText(Path.Combine(old, "jocuri.txt"), "vechi");
            File.WriteAllText(Util.DataFile("jocuri.txt"), "nou");
            Util.MigrateData(old);
            Check(File.ReadAllText(Util.DataFile("jurnal.txt")) == "istoric" && !File.Exists(Path.Combine(old, "jurnal.txt")), "jurnalul vechi este mutat");
            Check(File.ReadAllText(Util.DataFile("jocuri.txt")) == "nou", "setarile noi nu sunt inlocuite");
            Util.Log("rand nou"); Check(File.ReadAllText(Util.LogPath).Contains("rand nou"), "jurnalul se scrie in dosarul utilizatorului");
            Directory.CreateDirectory(Util.OldDataDir); File.WriteAllText(Path.Combine(Util.OldDataDir, "limba.txt"), "en"); File.WriteAllText(Path.Combine(Util.OldDataDir, "mod-joc.txt"), "plan"); File.WriteAllText(Path.Combine(Util.OldDataDir, "jurnal.txt"), "alt jurnal");
            Util.MigrateData(Util.OldDataDir);
            Check(File.ReadAllText(Util.DataFile("limba.txt")) == "en" && File.ReadAllText(Util.DataFile("mod-joc.txt")) == "plan" && !File.Exists(Path.Combine(Util.OldDataDir, "mod-joc.txt")), "datele de sub numele vechi sunt preluate");
            Check(File.ReadAllText(Util.DataFile("jurnal.txt")).Contains("istoric") && File.Exists(Path.Combine(Util.OldDataDir, "jurnal.txt")), "un jurnal existent nu e inlocuit");
            Util.DataDir = keep;
        }

        // Planul de alimentare este simulat; singura fereastra inchisa este cea de proba.
        static void GameTest(string box)
        {
            Guid mine = Guid.NewGuid(), plan = mine; string f = Path.Combine(box, "mod-joc.txt");
            Func<Guid> get = () => plan; Func<Guid, bool> set = g => { plan = g; return true; };
            var m = new GameMode(get, set, f);
            m.Start(); Check(plan == PowerPlan.High && File.Exists(f), "modul joc schimba planul si il salveaza");
            Check(m.Restore() && plan == mine && !File.Exists(f), "planul initial revine");
            m.Start(); Check(new GameMode(get, set, f).Restore() && plan == mine, "planul revine si dupa o inchidere brusca");
            m.Start(); var other = Guid.NewGuid(); plan = other; Check(!m.Restore() && plan == other && !File.Exists(f), "un plan ales intre timp ramane");
            plan = PowerPlan.High; m.Start(); Check(!File.Exists(f), "planul deja activ nu e atins"); m.Restore(); Check(plan == PowerPlan.High, "si ramane activ la final");
            plan = mine; var no = new GameMode(get, g => false, f); no.Start(); Check(plan == mine && !File.Exists(f), "planul lipsa este tratat");
            Check(PowerPlan.Get() != Guid.Empty, "planul real poate fi citit");

            var w = new GameWatch(); var t = DateTime.Now; bool on = true; Func<string, bool> run = n => on;
            Check(!w.Step(null, run, t) && !w.Step("joc", run, t) && !w.Step(null, run, t.AddMinutes(5)), "alt-tab nu inseamna iesire din joc");
            on = false; Check(!w.Step(null, run, t.AddMinutes(6)) && !w.Step(null, run, t.AddMinutes(6).AddSeconds(10)) && w.Step(null, run, t.AddMinutes(6).AddSeconds(16)), "iesirea din joc este detectata dupa 15 secunde");

            using (var p = Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "fereastra") { UseShellExecute = false, CreateNoWindow = true }))
            {
                for (int i = 0; i < 50 && p.MainWindowHandle == IntPtr.Zero; i++) { Thread.Sleep(100); p.Refresh(); }
                var app = OpenApps.List().FirstOrDefault(a => a.Title == "Proba Mendhand");
                Check(app != null, "programul deschis apare in lista");
                if (app != null) Check(OpenApps.Close(new List<OpenApp> { new OpenApp { Name = app.Name, Windows = { p.MainWindowHandle } } }, 5000).Count == 0 && p.WaitForExit(5000), "programul ales se inchide normal");
                if (!p.HasExited) p.Kill();
            }
            var r = Drivers.RamSpeed(); Console.WriteLine("RAM MT/s: " + r[0] + " din " + r[1]);
            Check(r[0] > 0, "viteza RAM este citita");
        }

        // Doar citire si cautare. Nu descarca si nu instaleaza nimic.
        static void DriverTest()
        {
            Check(Drivers.Vendor(new[] { "Radeon RX 580 Series" })[0] == "AMD" && Drivers.Vendor(new[] { "Alta" }) == null, "producatorul placii video");
            var l = Drivers.Installed(); Console.WriteLine("Drivere instalate: " + l.Count);
            foreach (var d in l.Where(x => x.Name.Contains("Radeon"))) Console.WriteLine("  " + d.Name + " " + d.Version + " " + d.DateText);
            Check(l.Count > 0 && l.All(d => d.Version != ""), "driverele instalate sunt citite");
            var w = Stopwatch.StartNew(); var u = Drivers.Search();
            Console.WriteLine("Windows Update: " + u.Count + " drivere, " + w.Elapsed.TotalSeconds.ToString("0") + " s");
            foreach (var d in u) Console.WriteLine("  " + d.Title + " | " + d.Details);
            Check(u.All(d => d.Title != "" && !d.Selected), "cautarea in Windows Update merge");
        }

        static ScanResult RealScan()
        {
            var w = Stopwatch.StartNew();
            var r = Scanner.Run(t => { }, CancellationToken.None);
            Console.WriteLine("--- scanare reala (doar citire), " + w.Elapsed.TotalSeconds.ToString("0.0") + " s");
            Console.WriteLine(Assistant.Report(r));
            Console.WriteLine("UAC=" + r.UacOn + " AVactualizat=" + r.AntivirusUpdated + " eroriDisc=" + r.DiskErrors + " repornire=" + r.RebootPending + " programe=" + Programs.List().Count);
            Check(r.Os != "" && r.RamTotal > 0 && r.Disks.Count > 0 && r.AntivirusOn != null && r.FirewallOn != null && r.Crashes != null && r.DiskHealth.Count > 0, "toate citirile de sistem merg");
            return r;
        }

        static void Pump(int ms)
        {
            var f = new DispatcherFrame();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); f.Continue = false; };
            t.Start(); Dispatcher.PushFrame(f);
        }

        static void Screens(ScanResult r, string dir, string[] list)
        {
            Directory.CreateDirectory(dir);
            new Application();
            var ui = new MainUi();
            ui.Window.WindowStartupLocation = WindowStartupLocation.Manual; ui.Window.Left = -5000; ui.Window.ShowInTaskbar = false; ui.Window.ShowActivated = false;
            ui.Window.Show(); ui.ShowScan(r); ui.AskForTest(L.Lang == "ro" ? "De ce merge greu PC-ul?" : "Why is my PC slow?");
            foreach (var p in list)
            {
                ui.ShowPage(p); Pump(p == "acasa" || p == "asistent" || p == "drivere" ? 4500 : 700);
                var c = (FrameworkElement)ui.Window.Content;
                var v = new DrawingVisual();
                using (var g = v.RenderOpen()) { g.DrawRectangle(ui.Window.Background, null, new Rect(c.RenderSize)); g.DrawRectangle(new VisualBrush(c) { Stretch = Stretch.None }, null, new Rect(c.RenderSize)); }
                var bmp = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32); bmp.Render(v);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var s = File.Create(Path.Combine(dir, p + ".png"))) enc.Save(s);
            }
            ui.Window.Close();
            Check(L.Missing.Count == 0, "nimic netradus pe pagini: " + string.Join(" | ", L.Missing));
            Check(true, "paginile s-au deschis: " + string.Join(", ", list));
        }
    }
}
