using System.Runtime.InteropServices;
using System.Text;

namespace ClientDiffDemo;

internal static class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AllocConsole();

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--repair", StringComparison.OrdinalIgnoreCase)))
        {
            try { AllocConsole(); } catch { /* ignore */ }
            try { Console.OutputEncoding = Encoding.UTF8; } catch { /* ignore */ }
            RunRepairAsync(args).GetAwaiter().GetResult();
            return;
        }

        // 必须在创建窗口前设置；PerMonitorV2 才能在 125%/150%/200% 下正确缩放热区
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }

    private static async Task RunRepairAsync(string[] args)
    {
        string game = "";
        string toTag = "7.3.0";
        string categories = "game";
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--game", StringComparison.OrdinalIgnoreCase))
                game = args[i + 1];
            if (string.Equals(args[i], "--to", StringComparison.OrdinalIgnoreCase))
                toTag = DiffEngine.NormalizeTag(args[i + 1]) ?? toTag;
            if (string.Equals(args[i], "--categories", StringComparison.OrdinalIgnoreCase))
                categories = args[i + 1];
        }

        if (string.IsNullOrWhiteSpace(game))
            throw new InvalidOperationException("请用 --game 指定客户端目录");

        string logPath = Path.Combine(AppContext.BaseDirectory, "diff-out", "repair.log");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        File.WriteAllText(logPath, $"repair start {DateTime.Now:O}{Environment.NewLine}");

        await DiffEngine.RepairToVersionAsync(new DiffEngine.Options
        {
            GameDir = game,
            ToTag = toTag,
            Categories = categories,
            Log = msg =>
            {
                File.AppendAllText(logPath, msg + Environment.NewLine);
                try { Console.WriteLine(msg); } catch { /* ignore */ }
            },
            Progress = p =>
            {
                if (p.BytesTotal <= 0) return;
                string line =
                    $"{p.Phase} {DiffEngine.FormatBytes(p.BytesDone)}/{DiffEngine.FormatBytes(p.BytesTotal)} " +
                    $"files {p.FilesDone}/{p.FilesTotal} {DiffEngine.FormatSpeed(p.SpeedBytesPerSec)}";
                File.AppendAllText(logPath, line + Environment.NewLine);
                try { Console.WriteLine(line); } catch { /* ignore */ }
            },
        });
    }
}
