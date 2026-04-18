using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TesterAgent
{
    class Logger
    {
        static readonly string LogDir = Path.Combine(
        AppDomain.CurrentDomain.BaseDirectory, "logs");
        static readonly object _lock = new object();

        static string LogFile => Path.Combine(LogDir,
            $"agent_{DateTime.Now:yyyy-MM-dd}.log"); // แยกไฟล์ทุกวัน

        static Logger()
        {
            Directory.CreateDirectory(LogDir);
        }

        public static void Info(string msg) => Write("INFO ", msg, ConsoleColor.Cyan);
        public static void Ok(string msg) => Write("OK   ", msg, ConsoleColor.Green);
        public static void Warn(string msg) => Write("WARN ", msg, ConsoleColor.Yellow);
        public static void Error(string msg) => Write("ERROR", msg, ConsoleColor.Red);
        public static void Device(string msg) => Write("DEV  ", msg, ConsoleColor.Magenta);
        public static void Send(string msg) => Write("SEND ", msg, ConsoleColor.DarkCyan);

        static void Write(string level, string msg, ConsoleColor color)
        {
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {msg}";

            // Console
            lock (_lock)
            {
                Console.ForegroundColor = color;
                Console.WriteLine(line);
                Console.ResetColor();
            }

            // File
            try
            {
                lock (_lock)
                {
                    File.AppendAllText(LogFile, line + Environment.NewLine);
                }
            }
            catch { /* ถ้า write ไม่ได้ก็ข้ามไป */ }
        }

        public static void Separator()
        {
            Write("----", new string('-', 60), ConsoleColor.DarkGray);
        }
    }
}
