using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace DiskMap.Services;

internal sealed class PasteResult
{
    public int Done;
    public readonly List<string> Errors = new();
    public readonly List<string> Destinations = new();
}

/// <summary>右键菜单的实际文件操作：粘贴（复制/移动）、重命名、删除到回收站。</summary>
internal static class FileOperations
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        public IntPtr pFrom;
        public IntPtr pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public IntPtr lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW lpFileOp);

    public static bool IsValidFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name == "." || name == "..") return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        if (name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0 || name.IndexOf(':') >= 0) return false;
        if (name.EndsWith(".") || name.EndsWith(" ")) return false;
        return true;
    }

    private static string TrimPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        // 保留盘符根目录（如 "D:\"）
        if (path.Length == 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/')) return path;
        return path.TrimEnd('\\', '/');
    }

    private static string UniquePath(string destDir, string name, bool isDir)
    {
        string candidate = Path.Combine(destDir, name);
        if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        string stem = isDir ? name : Path.GetFileNameWithoutExtension(name);
        string ext = isDir ? string.Empty : Path.GetExtension(name);
        for (int i = 2; i < 10000; i++)
        {
            candidate = Path.Combine(destDir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
        throw new IOException("目标目录中存在过多同名项目。");
    }

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string file in Directory.EnumerateFiles(src))
        {
            string target = Path.Combine(dst, Path.GetFileName(file));
            File.Copy(file, target, true);
            try
            {
                var attr = File.GetAttributes(file);
                if ((attr & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly);
            }
            catch { }
        }
        foreach (string dir in Directory.EnumerateDirectories(src))
        {
            try
            {
                var attr = File.GetAttributes(dir);
                if ((attr & FileAttributes.ReparsePoint) != 0) continue; // 跳过符号链接/联接点，避免递归环
            }
            catch { continue; }
            CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
        }
    }

    private static void CopyPath(string src, string dst, bool isDir)
    {
        if (isDir)
        {
            CopyDirectory(src, dst);
        }
        else
        {
            File.Copy(src, dst, false);
        }
    }

    private static void MovePath(string src, string dst, bool isDir)
    {
        if (isDir)
        {
            try
            {
                Directory.Move(src, dst);
            }
            catch (IOException)
            {
                // 跨卷移动：复制后删除源
                CopyDirectory(src, dst);
                Directory.Delete(src, true);
            }
        }
        else
        {
            try
            {
                File.Move(src, dst);
            }
            catch (IOException)
            {
                File.Copy(src, dst, false);
                try { File.SetAttributes(dst, File.GetAttributes(dst) & ~FileAttributes.ReadOnly); } catch { }
                File.Delete(src);
            }
        }
    }

    /// <summary>把剪贴板中的项目粘贴到目标文件夹。move=true 为剪切移动。</summary>
    public static PasteResult Paste(string[] sources, string destDir, bool move)
    {
        var result = new PasteResult();
        if (sources == null || sources.Length == 0) return result;
        if (!Directory.Exists(destDir))
        {
            result.Errors.Add($"目标文件夹不存在：{destDir}");
            return result;
        }

        foreach (string raw in sources)
        {
            string src = TrimPath(raw);
            if (string.IsNullOrEmpty(src))
                continue;
            if (src.Length == 3 && src[1] == ':')
            {
                result.Errors.Add("不能粘贴磁盘根目录。");
                continue;
            }
            bool isDir = Directory.Exists(src);
            bool isFile = !isDir && File.Exists(src);
            if (!isDir && !isFile)
            {
                result.Errors.Add($"源项目不存在：{src}");
                continue;
            }
            string name = Path.GetFileName(src);
            if (string.IsNullOrEmpty(name))
            {
                result.Errors.Add($"无法识别的项目：{src}");
                continue;
            }

            string normalizedDest = TrimPath(destDir);
            if (isDir)
            {
                if (normalizedDest.Equals(src, StringComparison.OrdinalIgnoreCase) ||
                    normalizedDest.StartsWith(src + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    result.Errors.Add($"不能将文件夹“{name}”粘贴到其自身或其子文件夹中。");
                    continue;
                }
            }

            string dest = Path.Combine(normalizedDest, name);
            if (dest.Equals(src, StringComparison.OrdinalIgnoreCase))
            {
                if (move)
                {
                    result.Errors.Add($"“{name}”已在目标位置。");
                    continue;
                }
                dest = UniquePath(normalizedDest, name, isDir);
            }
            else if (File.Exists(dest) || Directory.Exists(dest))
            {
                dest = UniquePath(normalizedDest, name, isDir);
            }

            try
            {
                if (move) MovePath(src, dest, isDir);
                else CopyPath(src, dest, isDir);
                result.Done++;
                result.Destinations.Add(dest);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"“{name}”：{ex.Message}");
            }
        }
        return result;
    }

    /// <summary>重命名文件或文件夹（同目录内改名）。</summary>
    public static void Rename(string path, string newName)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("路径为空。");
        if (!IsValidFileName(newName)) throw new ArgumentException("名称无效。");
        string full = Path.GetFullPath(path);
        string parent = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(parent)) throw new IOException("无法重命名根目录。");
        string target = Path.Combine(parent, newName);
        if (target.Equals(full, StringComparison.Ordinal)) return;
        bool isDir = Directory.Exists(full);
        bool isFile = !isDir && File.Exists(full);
        if (!isDir && !isFile) throw new FileNotFoundException("项目不存在。", full);
        if (!target.Equals(full, StringComparison.OrdinalIgnoreCase) && (File.Exists(target) || Directory.Exists(target)))
            throw new IOException($"已存在同名{(isDir ? "文件夹" : "文件")}“{newName}”。");
        if (isDir) Directory.Move(full, target);
        else File.Move(full, target);
    }

    /// <summary>删除文件或文件夹到回收站。</summary>
    public static void DeleteToRecycleBin(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("路径为空。");
        string full = Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full))
            throw new FileNotFoundException("项目不存在。", full);
        if (full.Length == 3 && full[1] == ':')
            throw new IOException("不能删除磁盘根目录。");

        IntPtr pFrom = IntPtr.Zero;
        try
        {
            int chars = full.Length;
            pFrom = Marshal.AllocHGlobal((chars + 2) * 2);
            Marshal.Copy(full.ToCharArray(), 0, pFrom, chars);
            Marshal.WriteInt16(pFrom, chars * 2, 0);
            Marshal.WriteInt16(pFrom, (chars + 1) * 2, 0);

            var op = new SHFILEOPSTRUCTW
            {
                hwnd = IntPtr.Zero,
                wFunc = FO_DELETE,
                pFrom = pFrom,
                pTo = IntPtr.Zero,
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            };
            int ret = SHFileOperationW(ref op);
            if (ret != 0)
                throw new IOException($"删除失败（错误码 {ret}）。");
            if (op.fAnyOperationsAborted != 0)
                throw new IOException("删除操作已中止。");
        }
        finally
        {
            if (pFrom != IntPtr.Zero) Marshal.FreeHGlobal(pFrom);
        }
    }
}
