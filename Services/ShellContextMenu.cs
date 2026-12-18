using System;
using System.Runtime.InteropServices;

namespace DiskMap.Services;

/// <summary>
/// 弹出 Windows Shell 经典右键菜单（等价于资源管理器 / Win11 的“显示更多选项”），
/// 由 Shell 聚合注册表中的第三方上下文菜单扩展。
/// </summary>
internal static class ShellContextMenu
{
    private const uint CMF_NORMAL = 0x00000000;
    private const uint CMF_EXPLORE = 0x00000004;
    private const uint CMIC_MASK_UNICODE = 0x00004000;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const int SW_SHOWNORMAL = 1;

    private const uint WM_DRAWITEM = 0x002B;
    private const uint WM_MEASUREITEM = 0x002C;
    private const uint WM_INITMENUPOPUP = 0x0117;
    private const uint WM_MENUSELECT = 0x011F;
    private const uint WM_MENUCHAR = 0x0120;

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public IntPtr lpParameters;
        public IntPtr lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr lpTitle;
        public IntPtr lpVerbW;
        public IntPtr lpParametersW;
        public IntPtr lpDirectoryW;
        public IntPtr lpTitleW;
        public POINT ptInvoke;
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig]
        int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName,
            out uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
        [PreserveSig]
        int EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
        [PreserveSig]
        int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig]
        int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig]
        int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig]
        int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        [PreserveSig]
        unsafe int GetAttributesOf(uint cidl, IntPtr* apidl, ref uint rgfInOut);
        [PreserveSig]
        unsafe int GetUIObjectOf(IntPtr hwndOwner, uint cidl, IntPtr* apidl, ref Guid riid,
            IntPtr rgfReserved, out IntPtr ppv);
        [PreserveSig]
        int GetDisplayNameOf(IntPtr pidl, uint uFlags, out IntPtr pName);
        [PreserveSig]
        int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName,
            uint uFlags, out IntPtr ppidlOut);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idcmdFirst, uint idcmdLast, uint uFlags);
        [PreserveSig]
        int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig]
        int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idcmdFirst, uint idcmdLast, uint uFlags);
        [PreserveSig]
        int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig]
        int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig]
        int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idcmdFirst, uint idcmdLast, uint uFlags);
        [PreserveSig]
        int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig]
        int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig]
        int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
        [PreserveSig]
        int HandleMenuMsg2(uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr plResult);
    }

    private delegate IntPtr SUBCLASSPROC(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam,
        UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl,
        uint sfgaoIn, out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr ppidlLast);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, UIntPtr uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    internal static bool TryGetCursorPos(out int x, out int y)
    {
        if (GetCursorPos(out POINT pt))
        {
            x = pt.X;
            y = pt.Y;
            return true;
        }
        x = 0;
        y = 0;
        return false;
    }

    /// <summary>
    /// 为指定路径的文件/文件夹弹出 Shell 经典上下文菜单。返回 false 表示无法获取菜单（如路径已不存在）。
    /// </summary>
    public static unsafe bool Show(IntPtr hwnd, string path, int screenX, int screenY)
    {
        IntPtr pidl = IntPtr.Zero;
        IntPtr parentPtr = IntPtr.Zero;
        IntPtr childPidl = IntPtr.Zero;
        IntPtr ctxPtr = IntPtr.Zero;
        IntPtr hMenu = IntPtr.Zero;
        IShellFolder folder = null;
        IContextMenu cm = null;
        IContextMenu2 cm2 = null;
        IContextMenu3 cm3 = null;
        try
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero)
                return false;

            Guid iidShellFolder = typeof(IShellFolder).GUID;
            if (SHBindToParent(pidl, ref iidShellFolder, out parentPtr, out childPidl) != 0 ||
                parentPtr == IntPtr.Zero || childPidl == IntPtr.Zero)
                return false;

            folder = (IShellFolder)Marshal.GetObjectForIUnknown(parentPtr);
            parentPtr = IntPtr.Zero;

            Guid iidCtx = typeof(IContextMenu).GUID;
            IntPtr child = childPidl;
            if (folder.GetUIObjectOf(hwnd, 1, &child, ref iidCtx, IntPtr.Zero, out ctxPtr) != 0 ||
                ctxPtr == IntPtr.Zero)
                return false;

            Guid iidCtx2 = typeof(IContextMenu2).GUID;
            if (Marshal.QueryInterface(ctxPtr, ref iidCtx2, out IntPtr p2) == 0 && p2 != IntPtr.Zero)
            {
                cm2 = (IContextMenu2)Marshal.GetObjectForIUnknown(p2);
                Guid iidCtx3 = typeof(IContextMenu3).GUID;
                if (Marshal.QueryInterface(p2, ref iidCtx3, out IntPtr p3) == 0 && p3 != IntPtr.Zero)
                    cm3 = (IContextMenu3)Marshal.GetObjectForIUnknown(p3);
            }

            cm = (IContextMenu)Marshal.GetObjectForIUnknown(ctxPtr);
            ctxPtr = IntPtr.Zero;

            hMenu = CreatePopupMenu();
            if (hMenu == IntPtr.Zero) return false;

            const uint idCmdFirst = 1;
            const uint idCmdLast = 0x7FFF;
            if (cm.QueryContextMenu(hMenu, 0, idCmdFirst, idCmdLast, CMF_NORMAL | CMF_EXPLORE) < 0)
                return false;

            var forwarder = new MenuMessageForwarder(cm2, cm3);
            forwarder.Install(hwnd);
            uint cmd;
            try
            {
                cmd = TrackPopupMenuEx(hMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, screenX, screenY, hwnd, IntPtr.Zero);
            }
            finally
            {
                forwarder.Uninstall(hwnd);
            }

            if (cmd != 0)
            {
                uint offset = cmd - idCmdFirst;
                var info = new CMINVOKECOMMANDINFOEX
                {
                    cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                    fMask = CMIC_MASK_UNICODE,
                    hwnd = hwnd,
                    lpVerb = (IntPtr)(int)offset,
                    lpVerbW = (IntPtr)(int)offset,
                    nShow = SW_SHOWNORMAL,
                    ptInvoke = new POINT { X = screenX, Y = screenY },
                };
                try { cm.InvokeCommand(ref info); } catch { /* 部分第三方扩展可能抛错，忽略 */ }
            }
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (hMenu != IntPtr.Zero) DestroyMenu(hMenu);
            if (cm3 != null) Marshal.ReleaseComObject(cm3);
            if (cm2 != null) Marshal.ReleaseComObject(cm2);
            if (cm != null) Marshal.ReleaseComObject(cm);
            if (folder != null) Marshal.ReleaseComObject(folder);
            if (ctxPtr != IntPtr.Zero) Marshal.Release(ctxPtr);
            if (parentPtr != IntPtr.Zero) Marshal.Release(parentPtr);
            if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
        }
    }

    /// <summary>
    /// 菜单弹出期间子类化宿主窗口，把所有者绘制/子菜单相关消息转发给 IContextMenu2/3，
    /// 否则第三方扩展的图标、自绘项和级联子菜单无法正常显示。
    /// </summary>
    private sealed class MenuMessageForwarder
    {
        private readonly IContextMenu2 _cm2;
        private readonly IContextMenu3 _cm3;
        private SUBCLASSPROC _proc;

        public MenuMessageForwarder(IContextMenu2 cm2, IContextMenu3 cm3)
        {
            _cm2 = cm2;
            _cm3 = cm3;
        }

        public void Install(IntPtr hwnd)
        {
            _proc = SubclassProc;
            SetWindowSubclass(hwnd, _proc, (UIntPtr)0x444D4150, IntPtr.Zero);
        }

        public void Uninstall(IntPtr hwnd)
        {
            if (_proc != null)
            {
                RemoveWindowSubclass(hwnd, _proc, (UIntPtr)0x444D4150);
                _proc = null;
            }
        }

        private IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam,
            UIntPtr uIdSubclass, IntPtr dwRefData)
        {
            switch (uMsg)
            {
                case WM_MENUCHAR when _cm3 != null:
                    _cm3.HandleMenuMsg2(uMsg, wParam, lParam, out IntPtr result);
                    return result;
                case WM_INITMENUPOPUP:
                case WM_DRAWITEM:
                case WM_MEASUREITEM:
                case WM_MENUSELECT:
                    if (_cm3 != null) _cm3.HandleMenuMsg(uMsg, wParam, lParam);
                    else if (_cm2 != null) _cm2.HandleMenuMsg(uMsg, wParam, lParam);
                    break;
            }
            return DefSubclassProc(hWnd, uMsg, wParam, lParam);
        }
    }
}
