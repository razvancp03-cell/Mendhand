// Copyright (C) 2026 Mendhand contributors
// SPDX-License-Identifier: GPL-3.0-only
// Paginile Jocuri si Drivere.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Mendhand
{
    public partial class MainUi
    {


        readonly GameMode game = new GameMode(PowerPlan.Get, PowerPlan.Set, Util.DataFile("mod-joc.txt"));
        readonly DispatcherTimer gameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        GameWatch watch;
        bool gameBusy, driversLoaded, driverBusy, installing;
        string[] vendor;

        void InitPages()
        {
            Btn("GameButton").Click += async (s, e) => { if (game.Active) StopGame(L.T("Modul joc este oprit.")); else await StartGameAsync(); };
            Btn("GameRefresh").Click += async (s, e) => await LoadAppsAsync();
            Btn("GameNotify").Click += (s, e) => Open("ms-settings:notifications", "");
            Btn("GameWindows").Click += (s, e) => Open("ms-settings:gaming-gamemode", "");
            gameTimer.Tick += (s, e) =>
            {
                if (watch.Step(OpenApps.FullScreen(), OpenApps.IsRunning, DateTime.Now)) StopGame(L.T("Ai ieșit din ") + watch.Game + L.T(", așa că am oprit modul joc."));
                else if (watch.Game != null) Text("GameInfo").Text = L.T("Modul joc este activ. Joc detectat: ") + watch.Game + ".";
            };

            Btn("DriverSearch").Click += async (s, e) => await SearchDriversAsync();
            Btn("DriverInstall").Click += async (s, e) => await InstallDriversAsync();
            Btn("DriverVendor").Click += (s, e) => { if (vendor != null) Open(vendor[1], ""); };

            Window.Closing += (s, e) =>
            {
                if (installing) { e.Cancel = true; Info(L.T("Se instalează drivere. Așteaptă să se termine.")); }
            };
            Window.Closed += (s, e) => { gameTimer.Stop(); game.Restore(); };

            Btn("LangButton").Click += (s, e) => SwitchLanguage();
            Btn("AboutButton").Click += (s, e) =>
            {
                if (Confirm("Mendhand " + Util.Version + L.T("\nGratuit, cu licență GPLv3, fără nicio garanție. Îl poți folosi, modifica și distribui în condițiile din fișierul LICENSE.\n\n") +
                    L.T("Confidențialitate: Mendhand nu are conturi, reclame sau statistici și nu trimite nimic autorilor. Scanarea și jurnalul rămân pe acest PC. ") +
                    L.T("Internetul este folosit doar când ceri tu: căutarea de drivere și actualizări, unele reparații Windows, instalarea Ollama, descărcarea modelului AI și site-urile producătorilor.\n\n") +
                    L.T("Jurnalul și setările sunt în:\n") + Util.DataDir + L.T("\n\nDeschid acest dosar?")))
                { Util.DataFile(""); Open(Util.DataDir, ""); }
            };

            // Programul s-a inchis brusc cu modul joc pornit: readuce planul de alimentare.
            if (game.Restore()) Status(L.T("Am readus planul de alimentare de dinaintea jocului."));
        }

        // ------------------------------------------------ jocuri

        // Redeschide fereastra in cealalta limba, in acelasi loc.
        public MainUi SwitchLanguage()
        {
            if (busy || aiBusy || driverBusy || gameBusy) { Info(L.T("Așteaptă să se termine operația curentă.")); return null; }
            if (game.Active) { Info(L.T("Oprește întâi modul joc.")); return null; }
            L.Save(L.Lang == "ro" ? "en" : "ro");
            var r = Window.RestoreBounds;
            var next = Program.Open();
            next.Window.WindowStartupLocation = WindowStartupLocation.Manual;
            next.Window.Left = r.Left; next.Window.Top = r.Top; next.Window.Width = r.Width; next.Window.Height = r.Height;
            next.Window.WindowState = Window.WindowState;
            next.Window.Show();
            Window.Close();
            return next;
        }

        async Task LoadAppsAsync()
        {
            var current = Lst("AppList").ItemsSource as List<OpenApp>;
            var chosen = new HashSet<string>(current != null ? current.Where(a => a.Selected).Select(a => a.Name)
                : Util.Try(() => File.ReadAllLines(Util.DataFile("jocuri.txt")), new string[0]), StringComparer.OrdinalIgnoreCase);
            var apps = await Task.Run(() => OpenApps.List());
            foreach (var a in apps) a.Selected = chosen.Contains(a.Name);
            Lst("AppList").ItemsSource = apps;
            Text("NoApps").Text = apps.Count == 0 ? L.T("Nu ai alte programe deschise.") : "";
            var ram = await Task.Run(() => Util.Try(() => Drivers.RamSpeed(), new[] { 0, 0 }));
            Text("RamSpeed").Text = ram[0] == 0 ? "" : L.T("Memoria RAM rulează la ") + ram[0] + " MT/s"
                + (ram[1] > ram[0] ? L.T(", deși modulele raportează ") + ram[1] + L.T(" MT/s. Verifică XMP/DOCP în BIOS.") : L.T(". Dacă pe cutia ei scrie mai mult, XMP/DOCP este oprit în BIOS."));
        }

        async Task StartGameAsync()
        {
            if (gameBusy) return;
            var apps = (Lst("AppList").ItemsSource as List<OpenApp> ?? new List<OpenApp>()).Where(a => a.Selected).ToList();
            if (apps.Count > 0 && !Confirm(L.T("Închid: ") + string.Join(", ", apps.Select(a => a.Name)) + L.T(".\n\nSalvează-ți întâi lucrul din ele. Continui?"))) return;
            gameBusy = true; Btn("GameButton").IsEnabled = false;
            try
            {
                Util.Try(() => { File.WriteAllLines(Util.DataFile("jocuri.txt"), apps.Select(a => a.Name)); return 0; }, 0);
                Text("GameInfo").Text = L.T("Pregătesc PC-ul...");
                var open = await Task.Run(() => OpenApps.Close(apps, 6000));
                string plan = game.Start();
                watch = new GameWatch(); gameTimer.Start();
                Util.Log(L.T("Mod joc pornit. ") + plan);
                Text("GameInfo").Text = L.T("Modul joc este activ. ") + plan + (open.Count > 0 ? L.T(" Au rămas deschise: ") + string.Join(", ", open) + "." : "")
                    + L.T(" Pornește jocul și lasă Mendhand deschis sau minimizat.");
                Btn("GameButton").Content = L.T("Oprește modul joc");
            }
            finally { gameBusy = false; Btn("GameButton").IsEnabled = true; }
            await LoadAppsAsync();
        }

        void StopGame(string text)
        {
            gameTimer.Stop();
            bool back = game.Restore();
            Btn("GameButton").Content = L.T("Pornește modul joc");
            Text("GameInfo").Text = text + (back ? L.T(" Planul de alimentare este cel de dinainte.") : "");
            Util.Log(text);
        }

        // ------------------------------------------------ drivere

        async Task LoadDriversAsync()
        {
            if (driversLoaded) return;
            driversLoaded = true;
            Text("DriverCount").Text = L.T("Citesc driverele...");
            var list = await Task.Run(() => Util.Try(() => Drivers.Installed(), new List<InstalledDriver>()));
            vendor = await Task.Run(() => Util.Try(() => Drivers.Vendor(Drivers.VideoCards()), null));
            Lst("DriverList").ItemsSource = list;
            Text("DriverCount").Text = L.T("Instalate, fără cele de la Microsoft: ") + list.Count;
            Btn("DriverVendor").Visibility = vendor == null ? Visibility.Collapsed : Visibility.Visible;
            if (vendor != null) Btn("DriverVendor").Content = L.T("Drivere video de la ") + vendor[0];
        }

        void ShowUpdates(List<DriverUpdate> list)
        {
            Lst("UpdateList").ItemsSource = list;
            Btn("DriverInstall").Visibility = list.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        async Task SearchDriversAsync()
        {
            if (driverBusy) return;
            driverBusy = true; Btn("DriverSearch").IsEnabled = Btn("DriverInstall").IsEnabled = false;
            Text("DriverInfo").Text = L.T("Întreb Windows Update. Poate dura un minut sau două...");
            try
            {
                var list = await Task.Run(() => Drivers.Search());
                ShowUpdates(list);
                Text("DriverInfo").Text = list.Count == 0 ? L.T("Windows Update nu are drivere noi pentru PC-ul tău.")
                    : L.T("Găsite: ") + list.Count + (Util.Packaged ? L.T(". Le găsești în Windows Update, la actualizări opționale. Dacă totul merge bine, nu ești obligat să le instalezi.")
                    : L.T(". Bifează doar ce îți trebuie: dacă totul merge bine, nu ești obligat să le instalezi."));
            }
            catch (COMException ex) { Text("DriverInfo").Text = L.T("Windows Update nu a răspuns (0x") + ex.ErrorCode.ToString("X8") + L.T("). Verifică internetul și încearcă din nou."); }
            finally { driverBusy = false; Btn("DriverSearch").IsEnabled = Btn("DriverInstall").IsEnabled = true; }
        }

        async Task InstallDriversAsync()
        {
            if (driverBusy) return;
            if (Util.Packaged) { Open("ms-settings:windowsupdate-optionalupdates", ""); return; }
            var sel = (Lst("UpdateList").ItemsSource as List<DriverUpdate> ?? new List<DriverUpdate>()).Where(u => u.Selected).ToList();
            if (sel.Count == 0) { Info(L.T("Bifează întâi driverele pe care le vrei.")); return; }
            if (sel.Any(u => u.NeedsEula)) { Info(L.T("Unul dintre drivere are o licență pe care trebuie să o accepți tu. Debifează-l și instalează-l din Windows Update.")); return; }
            if (!Util.IsAdmin()) { Info(L.T("Instalarea cere drepturi de administrator. Apasă „Repornește ca administrator”, în stânga jos, apoi caută din nou.")); return; }
            if (!Confirm(L.T("Instalez din Windows Update:\n\n") + string.Join("\n", sel.Select(u => "•  " + u.Title)) + L.T("\n\nÎncerc întâi să creez un punct de restaurare. Ecranul poate clipi, iar internetul se poate întrerupe scurt. Continui?"))) return;
            driverBusy = installing = true; Btn("DriverSearch").IsEnabled = Btn("DriverInstall").IsEnabled = false;
            string result = null;
            try
            {
                Text("DriverInfo").Text = L.T("Creez un punct de restaurare...");
                string error = await Task.Run(() => Drivers.RestorePoint());
                if (error != null && !Confirm(L.T("Nu am putut crea punctul de restaurare: ") + error + L.T("\n\nInstalez totuși driverele?"))) { Text("DriverInfo").Text = L.T("Nu am instalat nimic."); return; }
                Action<string> progress = t => Window.Dispatcher.BeginInvoke(new Action(() => { Text("DriverInfo").Text = t; }));
                result = await Task.Run(() => Drivers.Install(sel, progress));
                ShowUpdates(new List<DriverUpdate>()); // starea s-a schimbat: cere o cautare noua
                driversLoaded = false;
                await LoadDriversAsync();
                Text("DriverInfo").Text = result;
            }
            catch (COMException ex) { Text("DriverInfo").Text = L.T("Instalarea nu a reușit (0x") + ex.ErrorCode.ToString("X8") + ")."; }
            finally { driverBusy = installing = false; Btn("DriverSearch").IsEnabled = Btn("DriverInstall").IsEnabled = true; }
        }
    }
}
