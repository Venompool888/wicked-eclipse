using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("回声试炼联机日志")]
[assembly: AssemblyProduct("Wicked Eclipse - EchoCoopLogs")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.6.0")]

namespace CrucibleRestoration.Diagnostics
{
    internal static class Program
    {
        internal static string[] Captures()
        {
            var folder = CoopTraceFormat.DirectoryPath;
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "Echo-*.log").OrderByDescending(s => s, StringComparer.Ordinal).Take(100).ToArray()
                : new string[0];
        }

        internal static CoopReport Open(string path)
        {
            var name = Path.GetFileName(path);
            if (string.Equals(name, "Latest.log", StringComparison.OrdinalIgnoreCase) ||
                (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "Logs", StringComparison.OrdinalIgnoreCase)))
            {
                using (var file = EngineSignals.Open(path))
                {
                    if (file.Length > 64L * 1024 * 1024) throw new InvalidDataException();
                    using (var reader = new StreamReader(file)) return CoopReport.FromMelon(reader);
                }
            }
            if (string.Equals(name, "Player.log", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Player-prev.log", StringComparison.OrdinalIgnoreCase))
            {
                using (var input = EngineSignals.Open(path)) return CoopReport.FromEngine(input);
            }
            return CoopReport.Load(path, true);
        }

        internal static CoopReport Peer(string path)
        {
            var peer = CoopReport.Load(path, false);
            if (peer.IsLocal) throw new InvalidDataException();
            return peer;
        }

        // Non-interactive use for maintainers. No path, stack or raw line is printed.
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 0)
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new MainWindow());
                    return 0;
                }
                if (args.Length == 3 && (args[0] == "--export" || args[0] == "--summary"))
                {
                    var data = Open(args[1]);
                    CoopReport.WriteNewFile(args[2], args[0] == "--export" ? data.Export() : data.Summary());
                    return 0;
                }
                if (args.Length == 4 && args[0] == "--compare")
                {
                    CoopReport.WriteNewFile(args[3], CoopComparison.Compare(Open(args[1]), Peer(args[2])).Describe());
                    return 0;
                }
                if (args.Length == 2 && args[0] == "--latest")
                {
                    var latest = Captures().FirstOrDefault();
                    if (latest == null) return 3;
                    CoopReport.WriteNewFile(args[1], Open(latest).Export());
                    return 0;
                }
                return 2;
            }
            catch (InvalidDataException) { return 4; }
            catch (UnauthorizedAccessException) { return 5; }
            catch (IOException) { return 5; }
            catch (Exception) { return 6; }
        }
    }
}
