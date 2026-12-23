using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LmuActiveReset.Host;

/// <summary>v0.22.4 (v0.22.7: and LMU's start signals): LMU's start screen ("Press any button to start") waits for a key. The Launch page presses Shift for
/// it (a key without a function in LMU's menus): posted to LMU's window, and typed when LMU's window is in front.</summary>
internal static class LmuInput
{
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    private const uint WmKeyDown = 0x0100, WmKeyUp = 0x0101, KeyEventfKeyUp = 0x0002;
    private const byte VkShift = 0x10, ScanShift = 0x2A;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int ipVersion, int tableClass, uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct TcpRowOwnerPid { public uint State, LocalAddr, LocalPort, RemoteAddr, RemotePort, OwningPid; }

    private const int AfInet = 2, TcpTableOwnerPidAll = 5;
    private const uint Established = 5, ErrorInsufficientBuffer = 122;

    /// <summary>v0.22.7: LMU's own open connections to its menu interface on this PC (127.0.0.1:6397): LMU's menu screen
    /// loads its files from there when it starts. 0 when there are none or LMU isn't running, -1 when the list could not
    /// be read.</summary>
    public static int MenuScreenConnections()
    {
        var pids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("Le Mans Ultimate")) { try { pids.Add((uint)p.Id); } finally { p.Dispose(); } }
        if (pids.Count == 0) return 0;
        int size = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
            if (size <= 0) return -1;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                uint result = GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
                if (result == ErrorInsufficientBuffer) continue;      // the table grew in between
                if (result != 0) return -1;
                int rows = Marshal.ReadInt32(buffer), rowSize = Marshal.SizeOf<TcpRowOwnerPid>(), count = 0;
                for (int i = 0; i < rows; i++)
                {
                    var row = Marshal.PtrToStructure<TcpRowOwnerPid>(buffer + 4 + i * rowSize);
                    int remotePort = (int)(((row.RemotePort & 0xFF) << 8) | ((row.RemotePort >> 8) & 0xFF));   // network byte order
                    if (row.State == Established && remotePort == 6397 && pids.Contains(row.OwningPid)) count++;
                }
                return count;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return -1;
    }

    /// <summary>When LMU's process started (UTC), or null.</summary>
    public static DateTime? LmuStartedUtc()
    {
        DateTime? start = null;
        foreach (var p in Process.GetProcessesByName("Le Mans Ultimate"))
        {
            try { var t = p.StartTime.ToUniversalTime(); if (start == null || t < start) start = t; }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        return start;
    }

    /// <summary>Presses Shift in LMU's window: posted to it, and with <paramref name="type"/> also typed when it is in front. False when LMU's window was not found.</summary>
    public static bool PressShift(bool type = true)
    {
        IntPtr window = IntPtr.Zero;
        foreach (var p in Process.GetProcessesByName("Le Mans Ultimate"))
        {
            try { if (window == IntPtr.Zero && p.MainWindowHandle != IntPtr.Zero) window = p.MainWindowHandle; }
            catch (InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        if (window == IntPtr.Zero) return false;
        PostMessage(window, WmKeyDown, VkShift, (IntPtr)0x002A0001);
        Thread.Sleep(40);
        PostMessage(window, WmKeyUp, VkShift, unchecked((IntPtr)0xC02A0001));
        if (type && GetForegroundWindow() == window)
        {
            keybd_event(VkShift, ScanShift, 0, UIntPtr.Zero);
            Thread.Sleep(40);
            keybd_event(VkShift, ScanShift, KeyEventfKeyUp, UIntPtr.Zero);
        }
        return true;
    }
}
