using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DiskMap.Services;

/// <summary>
/// 读写系统文件剪贴板（CF_HDROP + Preferred DropEffect），与资源管理器互通：
/// 在 DiskMap 中剪切/复制的项目可以直接在资源管理器里粘贴，反之亦然。
/// </summary>
internal static class FileClipboard
{
    private const uint CF_HDROP = 15;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint GMEM_ZEROINIT = 0x0040;
    private const int DROPEFFECT_COPY = 1;
    private const int DROPEFFECT_MOVE = 2;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormatW(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, System.Text.StringBuilder lpszFile, uint cch);

    private static bool OpenWithRetry()
    {
        for (int i = 0; i < 12; i++)
        {
            if (OpenClipboard(IntPtr.Zero)) return true;
            Thread.Sleep(20);
        }
        return false;
    }

    /// <summary>将一组文件/文件夹以 CF_HDROP 写入剪贴板；move=true 表示剪切。</summary>
    public static void SetFiles(IEnumerable<string> paths, bool move)
    {
        var list = new List<string>();
        foreach (string p in paths)
        {
            if (!string.IsNullOrWhiteSpace(p)) list.Add(p);
        }
        if (list.Count == 0) return;

        int totalChars = 1; // 末尾额外的一个 '\0'
        foreach (string p in list) totalChars += p.Length + 1;
        int bytes = 20 + totalChars * 2; // DROPFILES 头 20 字节 + UTF-16 路径列表

        IntPtr hDrop = IntPtr.Zero;
        IntPtr hEffect = IntPtr.Zero;
        if (!OpenWithRetry())
            throw new IOException("剪贴板正被其他程序占用，请稍后重试。");
        try
        {
            EmptyClipboard();

            hDrop = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)(uint)bytes);
            if (hDrop == IntPtr.Zero)
                throw new OutOfMemoryException("无法为剪贴板分配内存。");
            IntPtr ptr = GlobalLock(hDrop);
            if (ptr == IntPtr.Zero)
                throw new IOException("无法锁定剪贴板内存。");
            try
            {
                // DROPFILES { DWORD pFiles=20; POINT pt={0,0}; BOOL fNC=0; BOOL fWide=1; }
                Marshal.WriteInt32(ptr, 0, 20);
                Marshal.WriteInt32(ptr, 4, 0);
                Marshal.WriteInt32(ptr, 8, 0);
                Marshal.WriteInt32(ptr, 12, 0);
                Marshal.WriteInt32(ptr, 16, 1);
                int offset = 20;
                foreach (string p in list)
                {
                    char[] chars = p.ToCharArray();
                    Marshal.Copy(chars, 0, IntPtr.Add(ptr, offset), chars.Length);
                    offset += chars.Length * 2;
                    Marshal.WriteInt16(ptr, offset, 0);
                    offset += 2;
                }
                Marshal.WriteInt16(ptr, offset, 0);
            }
            finally
            {
                GlobalUnlock(hDrop);
            }

            if (SetClipboardData(CF_HDROP, hDrop) == IntPtr.Zero)
                throw new IOException("写入文件剪贴板失败。");
            hDrop = IntPtr.Zero; // 所有权已交给系统

            uint fmt = RegisterClipboardFormatW("Preferred DropEffect");
            if (fmt != 0)
            {
                hEffect = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)4);
                if (hEffect != IntPtr.Zero)
                {
                    IntPtr ep = GlobalLock(hEffect);
                    if (ep != IntPtr.Zero)
                    {
                        Marshal.WriteInt32(ep, move ? DROPEFFECT_MOVE : DROPEFFECT_COPY);
                        GlobalUnlock(hEffect);
                    }
                    if (SetClipboardData(fmt, hEffect) != IntPtr.Zero)
                        hEffect = IntPtr.Zero;
                }
            }
        }
        finally
        {
            if (hDrop != IntPtr.Zero) GlobalFree(hDrop);
            if (hEffect != IntPtr.Zero) GlobalFree(hEffect);
            CloseClipboard();
        }
    }

    /// <summary>读取剪贴板中的文件/文件夹列表；move=true 表示这些项目是“剪切”状态。</summary>
    public static bool TryGetFiles(out string[] files, out bool move)
    {
        files = Array.Empty<string>();
        move = false;
        try
        {
            if (!IsClipboardFormatAvailable(CF_HDROP)) return false;
            if (!OpenWithRetry()) return false;
            try
            {
                IntPtr hDrop = GetClipboardData(CF_HDROP);
                if (hDrop == IntPtr.Zero) return false;
                uint count = DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0);
                if (count == 0) return false;
                var list = new List<string>((int)count);
                for (uint i = 0; i < count; i++)
                {
                    uint len = DragQueryFileW(hDrop, i, null, 0);
                    if (len == 0) continue;
                    var sb = new System.Text.StringBuilder((int)len + 1);
                    DragQueryFileW(hDrop, i, sb, len + 1);
                    string p = sb.ToString();
                    if (!string.IsNullOrEmpty(p)) list.Add(p);
                }
                if (list.Count == 0) return false;
                files = list.ToArray();

                uint fmt = RegisterClipboardFormatW("Preferred DropEffect");
                if (fmt != 0)
                {
                    IntPtr hEffect = GetClipboardData(fmt);
                    if (hEffect != IntPtr.Zero)
                    {
                        IntPtr ep = GlobalLock(hEffect);
                        if (ep != IntPtr.Zero)
                        {
                            int effect = Marshal.ReadInt32(ep);
                            GlobalUnlock(hEffect);
                            move = (effect & DROPEFFECT_MOVE) != 0;
                        }
                    }
                }
                return true;
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch
        {
            files = Array.Empty<string>();
            move = false;
            return false;
        }
    }

    /// <summary>剪贴板中是否存在可粘贴的文件/文件夹。</summary>
    public static bool HasFiles()
    {
        try
        {
            if (!IsClipboardFormatAvailable(CF_HDROP)) return false;
            return TryGetFiles(out string[] files, out _) && files.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>清空剪贴板（剪切粘贴完成后调用）。</summary>
    public static void Clear()
    {
        try
        {
            if (!OpenWithRetry()) return;
            try { EmptyClipboard(); }
            finally { CloseClipboard(); }
        }
        catch
        {
            // ignore
        }
    }
}
