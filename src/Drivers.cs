// Copyright (C) 2026 Mendhand contributors
// SPDX-License-Identifier: GPL-3.0-only
// Drivere: lista celor instalate si actualizari doar prin Windows Update.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace Mendhand
{
    public class InstalledDriver
    {
        public string Name { get; set; }
        public string Provider { get; set; }
        public string Version { get; set; }
        public DateTime? Date { get; set; }
        public string DateText { get { return Date.HasValue ? L.Date(Date.Value) : ""; } }
        public string Details { get { return Provider + "  ·  " + Version; } }
    }

    public class DriverUpdate
    {
        public string Title { get; set; }
        public string Provider { get; set; }
        public DateTime? Date { get; set; }
        public long Size { get; set; }
        public bool Selected { get; set; }
        public string CheckVisibility { get { return Util.Packaged ? "Collapsed" : "Visible"; } }
        public bool NeedsEula;
        public object Com;
        public string Details
        {
            get
            {
                return string.Join("  ·  ", new[] { Provider, Date.HasValue ? L.T("din ") + L.Date(Date.Value) : "", Size > 0 ? L.T("cel mult ") + Util.Size(Size) : "",
                    NeedsEula ? L.T("cere acceptarea unei licențe, instalează-l din Windows Update") : "" }.Where(s => !string.IsNullOrEmpty(s)));
            }
        }
    }

    public static class Drivers
    {
        // Driverele Microsoft vin odata cu Windows, deci nu incarca lista cu ele.
        public static List<InstalledDriver> Installed()
        {
            var all = new List<InstalledDriver>();
            using (var s = new ManagementObjectSearcher(@"root\cimv2", "SELECT DeviceName, DriverVersion, DriverDate, DriverProviderName FROM Win32_PnPSignedDriver WHERE DriverProviderName IS NOT NULL"))
            using (var c = s.Get())
                foreach (ManagementObject o in c)
                    using (o)
                    {
                        string name = Convert.ToString(o["DeviceName"]), prov = Convert.ToString(o["DriverProviderName"]);
                        if (name == "" || prov.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
                        string date = Convert.ToString(o["DriverDate"]);
                        all.Add(new InstalledDriver
                        {
                            Name = name, Provider = prov, Version = Convert.ToString(o["DriverVersion"]),
                            Date = date == "" ? null : Util.Try(() => (DateTime?)ManagementDateTimeConverter.ToDateTime(date).ToUniversalTime().Date, (DateTime?)null)
                        });
                    }
            return all.GroupBy(d => d.Name + "|" + d.Version).Select(g => g.First()).OrderBy(d => d.Name).ToList();
        }

        public static List<string> VideoCards()
        {
            var l = new List<string>();
            using (var s = new ManagementObjectSearcher(@"root\cimv2", "SELECT Name FROM Win32_VideoController"))
            using (var c = s.Get())
                foreach (ManagementObject o in c) using (o) l.Add(Convert.ToString(o["Name"]));
            return l;
        }

        // Pagina oficiala a producatorului: { nume, adresa } sau null.
        public static string[] Vendor(IEnumerable<string> cards)
        {
            string all = string.Join(" ", cards).ToUpperInvariant();
            if (all.Contains("NVIDIA") || all.Contains("GEFORCE")) return new[] { "NVIDIA", "https://www.nvidia.com/Download/index.aspx" };
            if (all.Contains("AMD") || all.Contains("RADEON")) return new[] { "AMD", "https://www.amd.com/en/support" };
            if (all.Contains("INTEL")) return new[] { "Intel", "https://www.intel.com/content/www/us/en/download-center/home.html" };
            return null;
        }

        public static List<DriverUpdate> Search()
        {
            dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
            session.ClientApplicationID = "Mendhand";
            dynamic found = session.CreateUpdateSearcher().Search("IsInstalled=0 and IsHidden=0 and Type='Driver'");
            var list = new List<DriverUpdate>();
            int n = found.Updates.Count;
            for (int i = 0; i < n; i++)
            {
                dynamic u = found.Updates.Item(i);
                object size = u.MaxDownloadSize, date = u.DriverVerDate, prov = u.DriverProvider;
                list.Add(new DriverUpdate { Title = (string)u.Title, Provider = Convert.ToString(prov), Date = date as DateTime?, Size = Convert.ToInt64(size), NeedsEula = !(bool)u.EulaAccepted, Com = u });
            }
            return list;
        }

        // null = reusit. Windows creeaza cel mult un punct la 24 de ore.
        public static string RestorePoint()
        {
            try
            {
                using (var c = new ManagementClass(@"\\.\root\default:SystemRestore"))
                using (var p = c.GetMethodParameters("CreateRestorePoint"))
                {
                    p["Description"] = "Mendhand - inainte de drivere"; p["RestorePointType"] = 10; p["EventType"] = 100;
                    using (var r = c.InvokeMethod("CreateRestorePoint", p, null))
                    {
                        uint code = Convert.ToUInt32(r["ReturnValue"]);
                        return code == 0 ? null : code == 1058 ? L.T("Protecția sistemului este oprită în Windows.") : L.T("Windows a dat codul ") + code + ".";
                    }
                }
            }
            catch (ManagementException ex) { return ex.Message; }
            catch (COMException ex) { return ex.Message; }
            catch (UnauthorizedAccessException ex) { return ex.Message; }
        }

        public static string Install(List<DriverUpdate> updates, Action<string> progress)
        {
            dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
            session.ClientApplicationID = "Mendhand";
            int ok = 0, i = 0; bool reboot = false; var failed = new List<string>();
            foreach (var u in updates)
            {
                i++;
                string pos = " " + i + L.T(" din ") + updates.Count + ": " + u.Title;
                try
                {
                    dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl"));
                    coll.Add((dynamic)u.Com);
                    progress(L.T("Descarc") + pos);
                    dynamic d = session.CreateUpdateDownloader(); d.Updates = coll;
                    if ((int)d.Download().ResultCode != 2) { failed.Add(u.Title); continue; }
                    progress(L.T("Instalez") + pos);
                    dynamic inst = session.CreateUpdateInstaller(); inst.Updates = coll;
                    dynamic r = inst.Install();
                    if ((int)r.ResultCode == 2) ok++; else failed.Add(u.Title);
                    if ((bool)r.RebootRequired) reboot = true;
                }
                catch (COMException ex) { failed.Add(u.Title + " (0x" + ex.ErrorCode.ToString("X8") + ")"); }
            }
            string text = L.T("Instalate: ") + ok + L.T(" din ") + updates.Count + "." + (failed.Count > 0 ? L.T(" Nu au reușit: ") + string.Join("; ", failed) + "." : "") + (reboot ? L.T(" Repornește PC-ul ca să se termine instalarea.") : "");
            Util.Log(L.T("Drivere. ") + text);
            return text;
        }

        // Viteza RAM: { configurata, maxima raportata }. Zero = necunoscut.
        public static int[] RamSpeed()
        {
            int now = 0, max = 0;
            using (var s = new ManagementObjectSearcher(@"root\cimv2", "SELECT Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory"))
            using (var c = s.Get())
                foreach (ManagementObject o in c)
                    using (o)
                    {
                        int n = Convert.ToInt32(o["ConfiguredClockSpeed"]), m = Convert.ToInt32(o["Speed"]);
                        if (n > 0 && (now == 0 || n < now)) now = n;
                        if (m > max) max = m;
                    }
            return new[] { now, max };
        }
    }
}
