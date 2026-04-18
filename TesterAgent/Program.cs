using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
// TesterAgent/Program.cs
using System.Diagnostics;
using System.Management;
using System.Net.Http;
using System.Text.Json;
using System.IO.Ports;
using System.Threading;
using System.IO;

namespace TesterAgent
{
    internal class Program
    {
        static string SERVER_URL = "http://192.168.40.111:5000/report"; // ← เปลี่ยน IP
        static string MACHINE_NAME = Environment.MachineName;
        static HttpClient http = new HttpClient();

        static void Main(string[] args)
        {
            Logger.Separator();
            Logger.Info($"Agent starting on machine: {MACHINE_NAME}");
            Logger.Info($"Server URL: {SERVER_URL}");
            Logger.Info($"Log folder: {Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs")}");
            Logger.Separator();

            WatchDeviceChanges();
            Logger.Info("WMI device watcher started");

            int cycle = 0;
            while (true)
            {
                cycle++;
                Logger.Info($"--- Cycle #{cycle} ---");
                try
                {
                    var report = BuildReport();
                    SendReport(report);
                }
                catch (Exception ex)
                {
                    Logger.Error($"Main loop exception: {ex.Message}");
                }
                Thread.Sleep(10000);
            }
        }

        static MachineReport BuildReport()
        {
            Logger.Info("Building report...");

            var usb = GetUsbDevices();
            var com = GetComPorts();
            var events = GetRecentWarnings();

            Logger.Info($"  USB devices : {usb.Count} found");
            Logger.Info($"  COM ports   : {string.Join(", ", com.Count > 0 ? com : new List<string> { "none" })}");
            Logger.Info($"  Events      : {events.Count} warning/error in last 30 min");

            return new MachineReport
            {
                MachineName = MACHINE_NAME,
                Timestamp = DateTime.Now,
                UsbDevices = usb,
                ComPorts = com,
                RecentEvents = events
            };
        }

        static List<string> GetUsbDevices()
        {
            var list = new List<string>();
            try
            {
                var query = new ManagementObjectSearcher(
                    "SELECT * FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB%'");
                foreach (ManagementObject obj in query.Get())
                {
                    var name = obj["Name"]?.ToString() ?? "Unknown";
                    var status = obj["Status"]?.ToString() ?? "Unknown";
                    var entry = $"{name} [{status}]";
                    list.Add(entry);

                    if (status != "OK")
                        Logger.Warn($"  USB not OK: {entry}");
                    else
                        Logger.Device($"  USB: {entry}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"GetUsbDevices failed: {ex.Message}");
            }
            return list;
        }

        static List<string> GetComPorts()
        {
            var list = new List<string>();
            try
            {
                foreach (var port in SerialPort.GetPortNames())
                {
                    list.Add(port);
                    Logger.Device($"  COM: {port}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"GetComPorts failed: {ex.Message}");
            }
            return list;
        }

        static List<EventEntry> GetRecentWarnings()
        {
            var list = new List<EventEntry>();
            try
            {
                var log = new EventLog("System");
                var cutoff = DateTime.Now.AddMinutes(-30);
                foreach (EventLogEntry e in log.Entries)
                {
                    if (e.TimeGenerated < cutoff) continue;
                    if (e.EntryType != EventLogEntryType.Warning &&
                        e.EntryType != EventLogEntryType.Error) continue;

                    var entry = new EventEntry
                    {
                        Time = e.TimeGenerated,
                        Level = e.EntryType.ToString(),
                        Source = e.Source,
                        Message = e.Message.Length > 150
                                  ? e.Message.Substring(0, 150) + "..."
                                  : e.Message
                    };
                    list.Add(entry);

                    if (e.EntryType == EventLogEntryType.Error)
                        Logger.Error($"  SysEvent: [{e.Source}] {entry.Message.Split('\n')[0]}");
                    else
                        Logger.Warn($"  SysEvent: [{e.Source}] {entry.Message.Split('\n')[0]}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"GetRecentWarnings failed: {ex.Message}");
            }
            return list;
        }

        static ManagementEventWatcher _watcher;

        static void WatchDeviceChanges()
        {
            try
            {
                _watcher = new ManagementEventWatcher(
                    new WqlEventQuery("SELECT * FROM Win32_DeviceChangeEvent"));

                _watcher.EventArrived += (s, e) =>
                {
                    int type = Convert.ToInt32(e.NewEvent["EventType"]);
                    string label = type == 2 ? "ARRIVED" : type == 3 ? "REMOVED" : "CHANGED";

                    if (type == 2) Logger.Ok($"[WMI] Device {label}");
                    else if (type == 3) Logger.Warn($"[WMI] Device {label}");
                    else Logger.Info($"[WMI] Device {label}");

                    // ส่ง report ทันทีตอน device เปลี่ยน
                    Task.Run(() => {
                        Thread.Sleep(1500);
                        Logger.Info("[WMI] Sending immediate report after device change...");
                        try
                        {
                            SendReport(BuildReport());
                        }
                        catch (Exception ex)
                        {
                            Logger.Error($"[WMI] Immediate send failed: {ex.Message}");
                        }
                    });
                };

                _watcher.Start();
            }
            catch (Exception ex)
            {
                Logger.Error($"WatchDeviceChanges failed: {ex.Message}");
            }
        }

        static void SendReport(MachineReport report)
        {
            try
            {
                var json = JsonSerializer.Serialize(report);
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                var resp = http.PostAsync(SERVER_URL, content).Result;

                if (resp.IsSuccessStatusCode)
                    Logger.Send($"Report sent OK → {SERVER_URL} ({json.Length} bytes)");
                else
                    Logger.Warn($"Server returned {resp.StatusCode}");
            }
            catch (TaskCanceledException)
            {
                Logger.Warn("Send timeout — server not responding");
            }
            catch (Exception ex)
            {
                Logger.Error($"SendReport failed: {ex.Message}");
            }
        }
    }

    // Models
    class MachineReport
    {
        public string MachineName { get; set; }
        public DateTime Timestamp { get; set; }
        public List<string> UsbDevices { get; set; }
        public List<string> ComPorts { get; set; }
        public List<EventEntry> RecentEvents { get; set; }
    }

    class EventEntry
    {
        public DateTime Time { get; set; }
        public string Level { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
    }
}
