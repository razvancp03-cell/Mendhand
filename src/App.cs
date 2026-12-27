// Copyright (C) 2026 Mendhand contributors
// SPDX-License-Identifier: GPL-3.0-only
// Interfata Mendhand (WPF).
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("Mendhand")]
[assembly: AssemblyProduct("Mendhand")]
[assembly: AssemblyDescription("Întreținere pentru Windows, cu asistent AI local")]
[assembly: AssemblyCopyright("© 2026 Mendhand contributors, GPL-3.0-only")]
[assembly: AssemblyVersion("0.1.0.0")]

namespace Mendhand
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                Util.Log(L.T("Eroare: ") + e.Exception);
                MessageBox.Show(L.T("A apărut o eroare: ") + e.Exception.Message, "Mendhand", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            if (!Util.Packaged) { Util.MigrateData(AppDomain.CurrentDomain.BaseDirectory); Util.MigrateData(Util.OldDataDir); }
            L.Init();
            app.Run(Open().Window);
        }

        public static MainUi Open()
        {
            var ui = new MainUi();
            ui.Window.Loaded += async (s, e) => await ui.ScanAsync();
            return ui;
        }
    }

    public partial class MainUi
    {
        public readonly Window Window;
        public ScanResult Scan;
        readonly Assistant ai = new Assistant();
        readonly List<ChatTurn> history = new List<ChatTurn>();
        readonly CancellationTokenSource closing = new CancellationTokenSource();
        readonly Dictionary<string, FrameworkElement> pages = new Dictionary<string, FrameworkElement>();
        readonly Dictionary<string, RadioButton> navs = new Dictionary<string, RadioButton>();
        List<InstalledProgram> programs;
        bool busy, aiBusy, liveBusy, ollamaRunning;

        T Get<T>(string name) where T : class { return (T)Window.FindName(name); }
        TextBlock Text(string name) { return Get<TextBlock>(name); }
        Button Btn(string name) { return Get<Button>(name); }
        ListBox Lst(string name) { return Get<ListBox>(name); }

        public MainUi()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Parse(L.Xaml(s));

            foreach (var id in new[] { "Acasa", "Curatare", "Pornire", "Programe", "Disc", "Drivere", "Jocuri", "Unelte", "Asistent" })
            {
                string page = id.ToLowerInvariant();
                pages[page] = Get<FrameworkElement>("Page" + id);
                navs[page] = Get<RadioButton>("Nav" + id);
                navs[page].Checked += (s, e) => PageShown(page);
            }

            bool admin = Util.IsAdmin();
            Text("AdminText").Text = admin ? L.T("Rulează ca administrator") : L.T("Unele curățări și setări cer drepturi de administrator.");
            Btn("AdminButton").Visibility = admin || Util.Packaged ? Visibility.Collapsed : Visibility.Visible;
            if (Util.Packaged)
            {
                Text("AdminText").Visibility = Btn("StoreStartup").Visibility = Visibility.Collapsed;
                Btn("DriverInstall").Content = L.T("Deschide Windows Update");
                // Pornirea se schimba in Setari, deci lista se reciteste cand revii in program.
                Window.Activated += async (s, e) =>
                {
                    if (Scan == null || pages["pornire"].Visibility != Visibility.Visible) return;
                    Scan.Startup = await Task.Run(() => StartupManager.List());
                    Lst("StartList").ItemsSource = Scan.Startup;
                };
            }
            Btn("AdminButton").Click += (s, e) => RestartAsAdmin();

            Btn("ScanButton").Click += async (s, e) => await ScanAsync();
            Btn("CleanButton").Click += async (s, e) => await CleanAsync();
            Btn("BigButton").Click += async (s, e) => await BigFilesAsync();
            Btn("StoreStartup").Click += (s, e) => Open("ms-settings:startupapps", "");
            Btn("UpdatesButton").Click += (s, e) => RunAction("actualizari");
            Get<TextBox>("ProgSearch").TextChanged += (s, e) => ShowPrograms();

            OnRow<Issue>("IssueList", i => RunAction(i.ActionId));
            OnRow<StartupEntry>("StartList", ToggleStartup);
            OnRow<InstalledProgram>("ProgList", UninstallProgram);
            OnRow<BigFile>("BigList", f => Open(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + f.Path + "\""));
            OnRow<Tool>("ToolList", t => RunAction(t.Id));
            Lst("ToolList").ItemsSource = Tools.All;

            Btn("SendButton").Click += async (s, e) => await AskAsync();
            Get<TextBox>("AskBox").KeyDown += async (s, e) => { if (e.Key == Key.Enter) await AskAsync(); };
            Btn("AiReport").Click += (s, e) => Open(Util.IssuesUrl, "");
            Btn("AiRefresh").Click += async (s, e) => await RefreshAiAsync();
            Btn("AiSetup").Click += async (s, e) => await SetupAiAsync();
            AddBubble(L.T("Întreabă-mă, de exemplu: „De ce merge greu PC-ul?”, „Ce pot dezactiva la pornire?” sau „Cum fac loc pe disc?”"), false, null);

            InitPages();
            Live.Cpu();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += async (s, e) => await LiveAsync();
            timer.Start();
            Window.Closed += (s, e) => { timer.Stop(); closing.Cancel(); };
        }

        void OnRow<T>(string list, Action<T> action) where T : class
        {
            Lst(list).AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button;
                var item = b == null ? null : b.DataContext as T;
                if (item != null) action(item);
            }));
        }

        void Status(string t) { Text("Status").Text = t; }
        bool Confirm(string t) { return MessageBox.Show(Window, t, "Mendhand", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes; }
        void Info(string t) { MessageBox.Show(Window, t, "Mendhand", MessageBoxButton.OK, MessageBoxImage.Information); }

        // ------------------------------------------------ navigare si actiuni

        public void ShowPage(string page) { navs[page].IsChecked = true; }

        async void PageShown(string page)
        {
            foreach (var p in pages) p.Value.Visibility = p.Key == page ? Visibility.Visible : Visibility.Collapsed;
            if (page == "programe") await LoadProgramsAsync();
            if (page == "asistent") await RefreshAiAsync();
            if (page == "jocuri") await LoadAppsAsync();
            if (page == "drivere") await LoadDriversAsync();
        }

        void RunAction(string id)
        {
            if (id == null) return;
            if (pages.ContainsKey(id)) { ShowPage(id); return; }
            var t = Tools.All.FirstOrDefault(x => x.Id == id);
            if (t == null) return;
            if ((t.Args != "" || t.Admin) && !Confirm(t.Name + "\n\n" + t.Description + (t.Admin ? L.T("\n\nWindows îți va cere drepturi de administrator.") : "") + L.T("\n\nPornesc?"))) return;
            try { Tools.Run(t); Status(L.T("Am pornit: ") + t.Name); }
            catch (Win32Exception ex) { Status(ex.NativeErrorCode == 1223 ? L.T("Ai anulat.") : L.T("Nu am putut porni: ") + ex.Message); }
        }

        void Open(string file, string args)
        {
            try { using (Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true })) { } }
            catch (Win32Exception ex) { Status(ex.NativeErrorCode == 1223 ? L.T("Ai anulat.") : L.T("Nu am putut deschide: ") + ex.Message); }
        }

        void RestartAsAdmin()
        {
            if (busy || aiBusy || driverBusy || gameBusy) { Info(L.T("Așteaptă să se termine operația curentă.")); return; }
            try
            {
                using (Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location) { UseShellExecute = true, Verb = "runas" })) { }
                Window.Close();
            }
            catch (Win32Exception) { Status(L.T("Ai anulat repornirea ca administrator.")); }
        }

        // ------------------------------------------------ scanare

        void SetBusy(bool b)
        {
            busy = b;
            Btn("ScanButton").IsEnabled = Btn("CleanButton").IsEnabled = !b;
        }

        public async Task ScanAsync()
        {
            if (busy) return;
            SetBusy(true);
            try { await ScanCoreAsync(); }
            catch (OperationCanceledException) { }
            finally { SetBusy(false); }
        }

        async Task ScanCoreAsync()
        {
            Text("ScoreTitle").Text = L.T("Se scanează PC-ul");
            Action<string> progress = t => Window.Dispatcher.BeginInvoke(new Action(() => { Text("ScoreDetail").Text = t; }));
            var r = await Task.Run(() => Scanner.Run(progress, closing.Token));
            ShowScan(r);
        }

        public void ShowScan(ScanResult r)
        {
            Scan = r;
            var score = Text("ScoreText");
            score.Text = r.Score.ToString();
            score.Foreground = (Brush)new BrushConverter().ConvertFromString(r.Score >= 80 ? "#4CC2A5" : r.Score >= 55 ? "#E8B04B" : "#F0716A");
            Text("ScoreTitle").Text = r.Score >= 80 ? L.T("PC-ul este în stare bună") : r.Score >= 55 ? L.T("PC-ul are nevoie de puțină atenție") : L.T("PC-ul are probleme de rezolvat");
            Window.Dispatcher.BeginInvoke(new Action(() => { Text("ScoreDetail").Text = L.T("Ultima scanare: ") + r.Time.ToString("HH:mm"); }));
            Text("NoIssues").Text = r.Issues.Count == 0 ? L.T("Nu am găsit probleme.") : "";
            Lst("IssueList").ItemsSource = r.Issues;
            Lst("ProcList").ItemsSource = r.TopProcesses;
            Text("DiskText").Text = string.Join(", ", r.Disks.Take(1).Select(d => d.Name + " " + Util.Size(d.Free)));
            Text("JunkText").Text = Util.Size(r.JunkSize);
            Lst("JunkList").ItemsSource = r.Junk;
            Lst("StartList").ItemsSource = r.Startup;
            Text("DiskInfo").Text = string.Join("\n", r.Disks.Select(d => d.Name + "  " + Util.Size(d.Free) + L.T(" liberi din ") + Util.Size(d.Total))
                .Concat(r.DiskHealth));
        }

        async Task LiveAsync()
        {
            if (liveBusy || pages["acasa"].Visibility != Visibility.Visible) return;
            liveBusy = true;
            try
            {
                Text("CpuText").Text = Live.Cpu().ToString("0") + "%";
                var m = Live.Memory();
                Text("RamText").Text = Util.Size(m[1]) + L.T(" din ") + Util.Size(m[0]);
                if (Scan != null) Lst("ProcList").ItemsSource = await Task.Run(() => Live.TopProcesses(6));
            }
            finally { liveBusy = false; }
        }

        // ------------------------------------------------ curatare

        async Task CleanAsync()
        {
            if (busy || Scan == null) return;
            var sel = Scan.Junk.Where(j => j.Selected && j.Count > 0).ToList();
            if (sel.Count == 0) { Info(L.T("Nu este nimic de curățat în categoriile bifate.")); return; }
            if (!Confirm(L.T("Șterg definitiv până la ") + Util.Size(sel.Sum(j => j.Size)) + L.T(" din:\n\n") + string.Join("\n", sel.Select(j => "•  " + j.Name + " (" + j.SizeText + ")")) + L.T("\n\nContinui?"))) return;
            SetBusy(true);
            try
            {
                Text("CleanResult").Text = L.T("Curăț...");
                var res = await Task.Run(() => Cleaner.Clean(sel, closing.Token));
                Text("CleanResult").Text = L.T("Am eliberat ") + Util.Size(res.Freed) + " (" + res.Deleted + L.T(" fișiere).")
                    + (res.Skipped > 0 ? " " + res.Skipped + L.T(" sunt în uz sau protejate și au rămas.") : "")
                    + (res.Notes.Count > 0 ? " " + string.Join(" ", res.Notes) : "");
                await ScanCoreAsync();
            }
            catch (OperationCanceledException) { }
            finally { SetBusy(false); }
        }

        // ------------------------------------------------ pornire, programe, disc

        void ToggleStartup(StartupEntry e)
        {
            if (Util.Packaged) { Open("ms-settings:startupapps", ""); Status(L.T("Caută „") + e.Name + L.T("” în Setările Windows.")); return; }
            if (e.Machine && !Util.IsAdmin()) { Info(L.T("„") + e.Name + L.T("” pornește pentru toți utilizatorii. Apasă întâi „Repornește ca administrator”, în stânga jos.")); return; }
            try { StartupManager.SetEnabled(e, !e.Enabled); }
            catch (UnauthorizedAccessException) { Info(L.T("Windows nu permite modificarea acestei intrări.")); return; }
            Lst("StartList").Items.Refresh();
            Status(e.Name + ": " + (e.Enabled ? L.T("va porni cu Windows.") : L.T("nu va mai porni cu Windows.")));
        }

        async Task LoadProgramsAsync()
        {
            programs = await Task.Run(() => Programs.List());
            ShowPrograms();
        }

        void ShowPrograms()
        {
            if (programs == null) return;
            string q = Get<TextBox>("ProgSearch").Text.Trim();
            Lst("ProgList").ItemsSource = programs.Where(p => (p.Name + " " + p.Publisher).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
        }

        void UninstallProgram(InstalledProgram p)
        {
            if (Util.Packaged) { Open("ms-settings:appsfeatures", ""); Status(L.T("Caută „") + p.Name + L.T("” în Setările Windows.")); return; }
            if (!Confirm(L.T("Pornesc dezinstalarea pentru „") + p.Name + "”?")) return;
            try { Programs.Uninstall(p); Status(L.T("Am deschis dezinstalarea pentru ") + p.Name + "."); }
            catch (Win32Exception ex) { Status(ex.NativeErrorCode == 1223 ? L.T("Ai anulat.") : L.T("Nu am putut porni dezinstalarea: ") + ex.Message); }
        }

        async Task BigFilesAsync()
        {
            Btn("BigButton").IsEnabled = false;
            Text("BigInfo").Text = L.T("Caut...");
            try
            {
                var files = await Task.Run(() => BigFiles.Find(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), 100L << 20, 100, closing.Token));
                Lst("BigList").ItemsSource = files;
                Text("BigInfo").Text = files.Count == 0 ? L.T("Nu ai fișiere de peste 100 MB în dosarele tale.") : files.Count + L.T(" fișiere, ") + Util.Size(files.Sum(f => f.Size)) + L.T(" în total.");
            }
            catch (OperationCanceledException) { }
            finally { Btn("BigButton").IsEnabled = true; }
        }

        // ------------------------------------------------ asistent

        async Task RefreshAiAsync()
        {
            if (aiBusy) return;
            Text("AiStatus").Text = L.T("Caut modelul AI local...");
            var models = await ai.ModelsAsync();
            if (aiBusy) return;
            ollamaRunning = models != null;
            var box = Get<ComboBox>("ModelBox");
            string current = box.SelectedItem as string;
            box.ItemsSource = models ?? new List<string>();
            bool ready = models != null && models.Count > 0;
            if (ready) box.SelectedItem = models.Contains(current) ? current : models.Contains(Assistant.RecommendedModel) ? Assistant.RecommendedModel : models[0];
            box.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
            Btn("AiReport").Visibility = box.Visibility;
            Btn("AiSetup").Visibility = Btn("AiRefresh").Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
            Btn("AiSetup").Content = models == null ? L.T("Instalează Ollama") : L.T("Descarcă modelul ") + Assistant.RecommendedModel;
            Text("AiStatus").Text = ready ? L.T("Despre starea PC-ului răspund cu date verificate, iar la restul cu modelul AI, care poate greși. Totul rămâne pe PC-ul tău.")
                : models == null ? L.T("Acum răspund cu reguli simple. Pentru AI adevărat, instalează sau pornește Ollama (gratuit), care rulează modelul pe PC-ul tău.")
                : L.T("Ollama rulează. Mai trebuie modelul AI, descărcat o singură dată (circa 3,3 GB).");
        }

        async Task SetupAiAsync()
        {
            if (aiBusy) return;
            if (!ollamaRunning)
            {
                if (Util.Packaged) Open("https://ollama.com/download/windows", "");
                else if (Confirm(L.T("Deschid o fereastră care instalează Ollama prin winget, de la Microsoft. Descărcarea este mare.\n\nDupă instalare, apasă „Verifică din nou”. Continui?")))
                    Open(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/k winget install -e --id Ollama.Ollama");
                return;
            }
            if (!Confirm(L.T("Descarc modelul ") + Assistant.RecommendedModel + L.T(" (circa 3,3 GB)?"))) return;
            aiBusy = true;
            Btn("AiSetup").IsEnabled = Btn("SendButton").IsEnabled = false;
            string error = null;
            try { await ai.PullAsync(Assistant.RecommendedModel, t => Text("AiStatus").Text = t, closing.Token); }
            catch (OperationCanceledException) { return; }
            catch (HttpRequestException ex) { error = ex.Message; }
            catch (IOException ex) { error = ex.Message; }
            catch (InvalidOperationException ex) { error = ex.Message; }
            finally { aiBusy = false; Btn("AiSetup").IsEnabled = Btn("SendButton").IsEnabled = true; }
            await RefreshAiAsync();
            if (error != null) Text("AiStatus").Text = L.T("Descărcarea nu a reușit: ") + error;
        }

        async Task AskAsync()
        {
            var box = Get<TextBox>("AskBox");
            string q = box.Text.Trim();
            if (q == "" || aiBusy) return;
            aiBusy = true;
            Btn("SendButton").IsEnabled = false;
            box.Clear();
            AddBubble(q, true, null);
            history.Add(new ChatTurn { Role = "user", Text = q });
            var waiting = AddBubble(L.T("Mă gândesc..."), false, null);
            Reply reply = null; string note = "";
            string model = Get<ComboBox>("ModelBox").SelectedItem as string;
            try
            {
                if (model != null)
                    using (var cts = CancellationTokenSource.CreateLinkedTokenSource(closing.Token))
                    {
                        cts.CancelAfter(TimeSpan.FromMinutes(5));
                        reply = await ai.AskAsync(model, history, Scan, cts.Token);
                    }
            }
            catch (OperationCanceledException) { note = L.T("Modelul a răspuns prea greu, așa că am folosit regulile simple. "); }
            catch (HttpRequestException) { note = L.T("Ollama nu răspunde, așa că am folosit regulile simple. "); }
            catch (InvalidOperationException ex) { Util.Log(ex.Message); note = L.T("Modelul a dat o eroare, așa că am folosit regulile simple. "); }
            finally { aiBusy = false; Btn("SendButton").IsEnabled = true; }
            if (reply == null) { reply = Assistant.Basic(q, Scan); reply.Text = note + reply.Text; }
            history.Add(new ChatTurn { Role = "assistant", Text = reply.Text });
            Get<StackPanel>("Chat").Children.Remove(waiting);
            AddBubble(reply.Text, false, reply.Actions);
            box.Focus();
        }

        public void AskForTest(string q)
        {
            AddBubble(q, true, null);
            var r = Assistant.Basic(q, Scan);
            AddBubble(r.Text, false, r.Actions);
        }

        Border AddBubble(string text, bool mine, List<string> actions)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 21 });
            if (actions != null && actions.Count > 0)
            {
                var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                foreach (var a in actions)
                {
                    string id = a;
                    var b = new Button { Content = L.T(Assistant.Actions[id]), Margin = new Thickness(0, 0, 8, 6) };
                    b.Click += (s, e) => RunAction(id);
                    row.Children.Add(b);
                }
                panel.Children.Add(row);
            }
            var bubble = new Border
            {
                Child = panel, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 10), MaxWidth = 620,
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Background = (Brush)new BrushConverter().ConvertFromString(mine ? "#23493F" : "#1E2228")
            };
            Get<StackPanel>("Chat").Children.Add(bubble);
            Get<ScrollViewer>("ChatScroll").ScrollToEnd();
            return bubble;
        }
    }
}
