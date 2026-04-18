using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
// MonitorServer/Program.cs
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Diagnostics;

namespace MonitorServer
{
    internal class Program
    {
        // ✅ C# 7.3
        static ConcurrentDictionary<string, MachineReport> _machines =
            new ConcurrentDictionary<string, MachineReport>();
        static HttpListener _listener = new HttpListener();
        static string _logFile = "server_log.txt";

        // แก้ฟังก์ชัน Log ให้ thread-safe
        private static readonly object _logLock = new object();

        static void Log(string level, string message)
        {
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";

            Console.WriteLine(line);

            lock (_logLock)
            {
                try
                {
                    File.AppendAllText(_logFile, line + Environment.NewLine);
                }
                catch (Exception ex)
                {
                    // ถ้า log ไม่ได้ก็แค่ print console ไม่ให้ crash
                    Console.WriteLine($"[LOG-ERROR] {ex.Message}");
                }
            }
        }

        static void Main()
        {
            Log("INFO", $"Server starting... PID={Process.GetCurrentProcess().Id}");

            _listener.Prefixes.Add("http://*:5000/");
            _listener.Start();

            Log("INFO", "Listening on port 5000");

            // Log memory ทุก 60 วินาที
            var memTimer = new System.Timers.Timer(60000);
            memTimer.Elapsed += (s, e) => {
                var proc = Process.GetCurrentProcess();
                Log("PERF", $"Memory={proc.WorkingSet64 / 1024 / 1024}MB " +
                             $"Handles={proc.HandleCount} " +
                             $"Threads={proc.Threads.Count} " +
                             $"Machines tracked={_machines.Count}");
            };
            memTimer.Start();

            while (true)
            {
                try
                {
                    var ctx = _listener.GetContext();
                    ThreadPool.QueueUserWorkItem(_ => HandleRequest(ctx));
                }
                catch (Exception ex)
                {
                    Log("ERROR", $"Listener error: {ex.Message}");
                }
            }
        }

        static void HandleRequest(HttpListenerContext ctx)
        {
            var sw = Stopwatch.StartNew();
            var req = ctx.Request;
            var resp = ctx.Response;
            var path = req.Url.AbsolutePath;

            try
            {
                if (path == "/report" && req.HttpMethod == "POST")
                {
                    // ✅ C# 7.3
                    string body;
                    using (var reader = new StreamReader(req.InputStream))
                    {
                        body = reader.ReadToEnd();
                    }
                    sw.Stop();
                    Log("DEBUG", $"/report read body in {sw.ElapsedMilliseconds}ms ({body.Length} bytes)");

                    sw.Restart();
                    var report = JsonSerializer.Deserialize<MachineReport>(body,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    sw.Stop();
                    Log("DEBUG", $"/report deserialize in {sw.ElapsedMilliseconds}ms from {report.MachineName}");

                    _machines[report.MachineName] = report;

                    if (sw.ElapsedMilliseconds > 1000)
                        Log("WARN", $"Slow report from {report.MachineName}: {sw.ElapsedMilliseconds}ms");

                    resp.StatusCode = 200;
                    resp.Close();
                }
                else if (path == "/api/status")
                {
                    sw.Restart();
                    var json = JsonSerializer.Serialize(_machines,
                        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                    sw.Stop();
                    Log("DEBUG", $"/api/status serialize {_machines.Count} machines in {sw.ElapsedMilliseconds}ms ({json.Length} bytes)");

                    var buf = Encoding.UTF8.GetBytes(json);
                    resp.ContentType = "application/json";
                    resp.ContentLength64 = buf.Length;
                    resp.OutputStream.Write(buf, 0, buf.Length);
                    resp.Close();

                    if (sw.ElapsedMilliseconds > 500)
                        Log("WARN", $"Slow /api/status: {sw.ElapsedMilliseconds}ms");
                }
                else
                {
                    sw.Restart();
                    var html = GetDashboardHtml();
                    var buf = Encoding.UTF8.GetBytes(html);
                    resp.ContentType = "text/html; charset=utf-8";
                    resp.ContentLength64 = buf.Length;
                    resp.OutputStream.Write(buf, 0, buf.Length);
                    resp.Close();
                    sw.Stop();
                    Log("DEBUG", $"/ served dashboard in {sw.ElapsedMilliseconds}ms");
                }
            }
            catch (Exception ex)
            {
                Log("ERROR", $"{path} failed: {ex.Message}");
                try { resp.StatusCode = 500; resp.Close(); } catch { }
            }
            finally
            {
                sw.Stop();
                if (sw.ElapsedMilliseconds > 2000)
                    Log("WARN", $"SLOW REQUEST {path}: total {sw.ElapsedMilliseconds}ms");
            }
        }

        static string GetDashboardHtml() => File.ReadAllText("dashboard.html");
    }

    // Models (เหมือนกับ Agent)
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
