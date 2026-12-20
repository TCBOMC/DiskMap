using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DiskMap.Services;

/// <summary>
/// WinExe processes have no console attached by default. This bridges stdout/stderr:
/// inherited pipes/files are written as UTF-8; an interactive console is attached
/// (parent console or 0xFFFFFFFF) and written with WriteConsoleW (Unicode-safe).
/// </summary>
public sealed class ConsoleIo : IDisposable
{
    private const int StdOutput = -11;
    private const int StdError = -12;
    private const uint AttachParent = 0xFFFFFFFF;
    private const uint GenericWrite = 0x40000000;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 1;
    private const uint FileShareWrite = 2;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const uint FileTypeChar = 2;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetFileType(IntPtr hFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WriteConsoleW(IntPtr hConsoleOutput, string lpBuffer, uint nNumberOfCharsToWrite,
        out uint lpNumberOfCharsWritten, IntPtr lpReserved);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr hFile, IntPtr lpBuffer, uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

    private bool _attachTried;
    private bool _attached;

    public TextWriter Out { get; }
    public TextWriter Err { get; }
    public bool IsInteractive { get; }

    public ConsoleIo()
    {
        Out = Open(StdOutput, out bool interactive);
        IsInteractive = interactive;
        // If interactive console, reuse the same console writer for errors; otherwise open stderr handle.
        Err = interactive ? Out : Open(StdError, out _);
    }

    private TextWriter Open(int stdHandle, out bool interactive)
    {
        interactive = false;
        IntPtr h = GetStdHandle(stdHandle);
        bool valid = h != IntPtr.Zero && h != new IntPtr(-1);
        if (!valid)
        {
            if (!_attachTried)
            {
                _attachTried = true;
                _attached = AttachConsole(AttachParent);
            }
            if (_attached)
            {
                h = CreateFileW("CONOUT$", GenericWrite | GenericRead, FileShareRead | FileShareWrite,
                    IntPtr.Zero, OpenExisting, FileAttributeNormal, IntPtr.Zero);
                valid = h != IntPtr.Zero && h != new IntPtr(-1);
            }
        }
        if (!valid) return TextWriter.Null;

        uint type = GetFileType(h);
        if (type == FileTypeChar)
        {
            interactive = true;
            return new ConsoleHandleWriter(h);
        }
        return new HandleWriter(h);
    }

    public void Dispose()
    {
        try { if (!ReferenceEquals(Out, Err)) Err.Flush(); } catch { }
        try { Out.Flush(); } catch { }
    }

    private sealed class HandleWriter : TextWriter
    {
        private readonly IntPtr _h;
        private static readonly UTF8Encoding Utf8 = new(false);

        public HandleWriter(IntPtr h) { _h = h; }
        public override Encoding Encoding => Utf8;

        public override void Write(char value) => Write(value.ToString());

        public override unsafe void Write(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            byte[] bytes = Utf8.GetBytes(value);
            fixed (byte* p = bytes)
            {
                int off = 0;
                while (off < bytes.Length)
                {
                    if (!WriteFile(_h, (IntPtr)(p + off), (uint)(bytes.Length - off), out uint written, IntPtr.Zero) ||
                        written == 0)
                        return;
                    off += (int)written;
                }
            }
        }

        public override void WriteLine(string value) => Write((value ?? "") + "\n");
        public override void WriteLine() => Write("\n");
    }

    private sealed class ConsoleHandleWriter : TextWriter
    {
        private readonly IntPtr _h;
        public override Encoding Encoding => Encoding.Unicode;

        public ConsoleHandleWriter(IntPtr h) { _h = h; }

        public override void Write(char value)
        {
            Write(value.ToString());
        }

        public override void Write(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            WriteConsoleW(_h, value, (uint)value.Length, out _, IntPtr.Zero);
        }

        public override void WriteLine(string value)
        {
            if (value == null) Write("\n");
            else Write(value + "\n");
        }

        public override void WriteLine() => Write("\n");
    }
}

public static class Cli
{
    public static string Version => UpdateService.CurrentVersionText;

    public static int Run(string[] args)
    {
        var io = new ConsoleIo();
        try
        {
            return RunCore(args, io);
        }
        catch (Exception ex)
        {
            io.Err.WriteLine("错误: " + ex.Message);
            return 1;
        }
        finally
        {
            io.Dispose();
        }
    }

    private static void PrintUsage(TextWriter w)
    {
        w.WriteLine("DiskMap " + Version + " — 极速磁盘空间分析（Rust 多线程扫描核心 + WinUI 3 Fluent GUI）");
        w.WriteLine();
        w.WriteLine("用法:");
        w.WriteLine("  DiskMap.exe                              启动图形界面");
        w.WriteLine("  DiskMap.exe gui [路径]                   启动图形界面（可选自动扫描路径）");
        w.WriteLine("  DiskMap.exe scan <路径> [选项]           命令行扫描");
        w.WriteLine("  DiskMap.exe <路径> [选项]                等同于 scan <路径>");
        w.WriteLine();
        w.WriteLine("选项:");
        w.WriteLine("  -o, --out <file.tsv>     导出精确字节 TSV（pathfile / sizebytes / disksizebytes / isfile）");
        w.WriteLine("  -t, --threads <N>        扫描线程数（默认自动）");
        w.WriteLine("  -f, --filter <expr>      资源管理器搜索语法过滤，如 \"kind:video size:>1GB\"");
        w.WriteLine("      --top <N>            控制台显示最大的 N 项目录/文件（默认 20）");
        w.WriteLine("      --json <file>        导出 JSON");
        w.WriteLine("      --csv <file>         导出 CSV");
        w.WriteLine("  -q, --quiet              只输出摘要");
        w.WriteLine("  -h, --help               显示帮助");
        w.WriteLine("      --version            显示版本");
        w.WriteLine();
        w.WriteLine("示例:");
        w.WriteLine("  DiskMap.exe scan D:\\ --out d.tsv --threads 32 --top 30");
        w.WriteLine("  DiskMap.exe \"D:\\Projects\" --filter \"ext:py size:>1MB\"");
        w.WriteLine("  DiskMap.exe gui D:\\");
    }

    private static int RunCore(string[] args, ConsoleIo io)
    {
        string target = null;
        string outTsv = null, outJson = null, outCsv = null, filterExpr = null;
        uint threads = 0;
        int top = 20;
        bool quiet = false;

        int i = 0;
        if (args.Length > 0 && args[0].Equals("scan", StringComparison.OrdinalIgnoreCase)) i = 1;
        for (; i < args.Length; i++)
        {
            string a = args[i];
            switch (a)
            {
                case "-h":
                case "--help":
                case "help":
                    PrintUsage(io.Out);
                    return 0;
                case "--version":
                    io.Out.WriteLine("DiskMap " + Version);
                    return 0;
                case "-o":
                case "--out":
                    if (++i >= args.Length) { io.Err.WriteLine("缺少 --out 参数"); return 2; }
                    outTsv = args[i];
                    break;
                case "--json":
                    if (++i >= args.Length) { io.Err.WriteLine("缺少 --json 参数"); return 2; }
                    outJson = args[i];
                    break;
                case "--csv":
                    if (++i >= args.Length) { io.Err.WriteLine("缺少 --csv 参数"); return 2; }
                    outCsv = args[i];
                    break;
                case "-t":
                case "--threads":
                    if (++i >= args.Length || !uint.TryParse(args[i], out threads))
                    {
                        io.Err.WriteLine("--threads 需要正整数");
                        return 2;
                    }
                    break;
                case "-f":
                case "--filter":
                    if (++i >= args.Length) { io.Err.WriteLine("缺少 --filter 参数"); return 2; }
                    filterExpr = args[i];
                    break;
                case "--top":
                    if (++i >= args.Length || !int.TryParse(args[i], out top) || top < 1)
                    {
                        io.Err.WriteLine("--top 需要正整数");
                        return 2;
                    }
                    break;
                case "-q":
                case "--quiet":
                    quiet = true;
                    break;
                default:
                    if (a.StartsWith("-") && a.Length > 1)
                    {
                        io.Err.WriteLine("未知选项: " + a);
                        return 2;
                    }
                    if (target != null)
                    {
                        io.Err.WriteLine("多余参数: " + a);
                        return 2;
                    }
                    target = a;
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            PrintUsage(io.Out);
            return 2;
        }

        string root = ScanSession.NormalizeRoot(target);
        if (!Directory.Exists(root))
        {
            io.Err.WriteLine("找不到目录: " + root);
            return 2;
        }

        var filter = FilterSpec.Parse(filterExpr ?? string.Empty);
        if (!quiet)
        {
            io.Out.WriteLine("正在扫描 " + root + (threads > 0 ? $"（线程 {threads}）" : "（线程 自动）") +
                             (filter.IsEmpty ? "" : $" 过滤: {filter.Expression}") + " ...");
        }

        var sw = Stopwatch.StartNew();
        ScanResult result;
        using (var session = ScanSession.Start(root, threads))
        {
            DmProgress p = default;
            bool lastWasLive = false;
            while (true)
            {
                p = session.Poll();
                if (p.State != DmNative.StateRunning) break;
                if (!quiet && io.IsInteractive)
                {
                    io.Out.Write($"\r扫描中 {p.ElapsedMs / 1000.0:0.0}s  文件夹 {Fmt.Count(p.Dirs)}  文件 {Fmt.Count(p.Files)}  占用 {Fmt.Human(p.Disk)}   ");
                    lastWasLive = true;
                }
                Thread.Sleep(50);
            }
            if (lastWasLive) io.Out.WriteLine();
            if (p.State == DmNative.StateCancelled)
            {
                io.Err.WriteLine("扫描已取消");
                return 130;
            }
            if (p.State == DmNative.StateError)
            {
                io.Err.WriteLine(p.ErrorCode == 1 ? "路径无效或不是文件夹: " + root : "扫描线程启动失败");
                return 1;
            }
            result = session.TakeResult();
            if (result == null)
            {
                io.Err.WriteLine("无法读取扫描结果");
                return 1;
            }
        }
        sw.Stop();

        using (result)
        {
            var view = new ScanView(result);
            if (!filter.IsEmpty)
            {
                var tf = Stopwatch.StartNew();
                view.ApplyFilter(filter);
                tf.Stop();
                if (!quiet) io.Out.WriteLine($"过滤完成: {filter.Expression}（{tf.Elapsed.TotalMilliseconds:0} ms）");
            }

            double wallMs = sw.Elapsed.TotalMilliseconds;
            var info = result.Info;
            if (!quiet)
            {
                io.Out.WriteLine();
                io.Out.WriteLine("扫描完成: " + result.RootPath);
                io.Out.WriteLine($"  耗时      {wallMs / 1000.0:0.00} s（扫描 {info.ScanMs / 1000.0:0.00} s + 建树 {info.BuildMs / 1000.0:0.00} s）");
                io.Out.WriteLine($"  目录      {Fmt.Count(info.TotalDirs)}");
                io.Out.WriteLine($"  文件      {Fmt.Count(info.TotalFiles)}");
                if (view.IsFiltered)
                {
                    io.Out.WriteLine($"  逻辑大小  {Fmt.Human(view.TotalSize)}（{Fmt.Count(view.TotalSize)} 字节，过滤后）");
                    io.Out.WriteLine($"  占用空间  {Fmt.Human(view.TotalDisk)}（{Fmt.Count(view.TotalDisk)} 字节，过滤后）");
                    io.Out.WriteLine($"  匹配文件  {Fmt.Count(view.TotalFiles)}（过滤前占用 {Fmt.Human(info.TotalDisk)}）");
                }
                else
                {
                    io.Out.WriteLine($"  逻辑大小  {Fmt.Human(view.TotalSize)}（{Fmt.Count(view.TotalSize)} 字节）");
                    io.Out.WriteLine($"  占用空间  {Fmt.Human(view.TotalDisk)}（{Fmt.Count(view.TotalDisk)} 字节）");
                }
                io.Out.WriteLine($"  簇大小    {Fmt.Count(info.ClusterSize)} 字节");
            }

            if (!quiet && top > 0)
            {
                var dirs = new System.Collections.Generic.List<int>();
                var files = new System.Collections.Generic.List<int>();
                for (int n = 0; n < result.Count; n++)
                {
                    if (n == 0) continue;
                    var node = result.GetNode(n);
                    if (node.IsDir) dirs.Add(n); else files.Add(n);
                }
                dirs.Sort((a, b) => view.Disk[b].CompareTo(view.Disk[a]));
                files.Sort((a, b) => view.Disk[b].CompareTo(view.Disk[a]));
                ulong rootDisk = view.TotalDisk;
                io.Out.WriteLine();
                io.Out.WriteLine($"=== Top {Math.Min(top, dirs.Count)} 目录（按占用空间） ===");
                int shown = 0;
                foreach (int n in dirs)
                {
                    if (view.Disk[n] == 0) break;
                    io.Out.WriteLine($"{Fmt.Human(view.Disk[n]),12}  {Fmt.Human(view.Size[n]),12}  {Fmt.Percent(view.Disk[n], rootDisk),7}  {result.GetPath(n)}");
                    if (++shown >= top) break;
                }
                io.Out.WriteLine();
                io.Out.WriteLine($"=== Top {Math.Min(top, files.Count)} 文件（按占用空间） ===");
                shown = 0;
                foreach (int n in files)
                {
                    if (view.Disk[n] == 0) break;
                    io.Out.WriteLine($"{Fmt.Human(view.Disk[n]),12}  {Fmt.Human(view.Size[n]),12}  {Fmt.Percent(view.Disk[n], rootDisk),7}  {result.GetPath(n)}");
                    if (++shown >= top) break;
                }
            }

            if (outTsv != null)
            {
                var tw = Stopwatch.StartNew();
                ReportWriter.WriteTsv(view, outTsv);
                tw.Stop();
                io.Out.WriteLine($"TSV: {outTsv} ({new FileInfo(outTsv).Length:N0} 字节, {tw.ElapsedMilliseconds} ms)");
            }
            if (outJson != null)
            {
                var tw = Stopwatch.StartNew();
                ReportWriter.WriteJson(view, outJson, result.RootPath, filter.Expression, wallMs);
                tw.Stop();
                io.Out.WriteLine($"JSON: {outJson} ({new FileInfo(outJson).Length:N0} 字节, {tw.ElapsedMilliseconds} ms)");
            }
            if (outCsv != null)
            {
                var tw = Stopwatch.StartNew();
                ReportWriter.WriteCsv(view, outCsv);
                tw.Stop();
                io.Out.WriteLine($"CSV: {outCsv} ({new FileInfo(outCsv).Length:N0} 字节, {tw.ElapsedMilliseconds} ms)");
            }
        }
        return 0;
    }
}
