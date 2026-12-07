// LMU Active Reset - (c) 2026 anonymous developer.
using System.Runtime.InteropServices;
using System.Text;

namespace LmuActiveReset.Reset;

/// <summary>A button on a game controller (wheel, button box): which device (USB vendor / product id) and which button.</summary>
public sealed record ButtonBinding(string Device, int Mid, int Pid, int Button);

/// <summary>
/// Reads the buttons of wheels, button boxes and other HID game controllers with Windows Raw Input. It works with any number
/// of buttons, also while LMU is the active window (RIDEV_INPUTSINK), and only reads: LMU keeps using the device as normal.
/// The window feeds WM_INPUT messages in through <see cref="OnMessage"/>.
/// </summary>
public sealed class WheelButtons : IDisposable
{
    // ---------------------------------------------------------------- Win32
    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDeviceList { public IntPtr Device; public uint Type; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

    [DllImport("user32.dll", SetLastError = true, EntryPoint = "GetRawInputDeviceInfoW")]
    private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList([Out] RawInputDeviceList[]? list, ref uint count, uint size);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, [Out] ushort[] usages,
        ref uint usageLength, IntPtr preparsed, IntPtr report, uint reportLength);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetProductString(IntPtr device, StringBuilder buffer, int bufferBytes);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private const int WmInput = 0x00FF, WmInputDeviceChange = 0x00FE;
    private const uint RidInput = 0x10000003, RidiPreparsedData = 0x20000005, RidiDeviceName = 0x20000007, RidiDeviceInfo = 0x2000000b;
    private const uint RidevInputSink = 0x00000100, RidevDevNotify = 0x00002000;
    private const uint RimTypeHid = 2;
    private const int HidpInput = 0, HidpStatusSuccess = 0x00110000;
    private const ushort ButtonPage = 0x09;

    // ---------------------------------------------------------------- devices
    private sealed class Device
    {
        public IntPtr Handle;
        public string Name = "";
        public int Vid, Pid;
        public IntPtr Preparsed;           // HID preparsed data (unmanaged, freed in Dispose)
        public HashSet<int> Down = new();
    }

    private readonly object _lock = new();
    private readonly Dictionary<IntPtr, Device> _devices = new();
    private readonly Dictionary<string, DateTime> _lastFired = new();
    private bool _attached;
    private string? _attachError;

    // capture state
    private string? _captureAction;
    private DateTime _captureUntil;

    /// <summary>Called with "save" / "restore" when a bound button is pressed.</summary>
    public Action<string>? Pressed;

    /// <summary>Called when a capture finished: action, binding (null = timed out).</summary>
    public Action<string, ButtonBinding?>? Captured;

    public Func<ButtonBinding?>? SaveBinding, RestoreBinding;

    /// <summary>Start receiving controller input for this window (also while another window is active).</summary>
    public void Attach(IntPtr hwnd)
    {
        var size = (uint)Marshal.SizeOf<RawInputDevice>();
        var devs = new[]
        {
            new RawInputDevice { UsagePage = 0x01, Usage = 0x04, Flags = RidevInputSink | RidevDevNotify, Target = hwnd },  // joystick (wheels)
            new RawInputDevice { UsagePage = 0x01, Usage = 0x05, Flags = RidevInputSink | RidevDevNotify, Target = hwnd },  // game pad
            new RawInputDevice { UsagePage = 0x01, Usage = 0x08, Flags = RidevInputSink | RidevDevNotify, Target = hwnd },  // multi-axis
        };
        bool ok = RegisterRawInputDevices(devs, (uint)devs.Length, size);
        lock (_lock)
        {
            _attached = ok;
            _attachError = ok ? null : "Controller input could not be registered (error " + Marshal.GetLastWin32Error() + ").";
        }
        if (!ok) AppInfo.Log("Raw input: " + _attachError);
        RefreshDevices();
    }

    /// <summary>Window procedure hook: handles WM_INPUT and device arrival / removal.</summary>
    public void OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WmInput) HandleInput(lParam);
            else if (msg == WmInputDeviceChange) RefreshDevices();
        }
        catch (Exception e) { AppInfo.Log("Raw input: " + e.Message); }
    }

    private static string DeviceName(IntPtr h)
    {
        uint size = 0;
        GetRawInputDeviceInfo(h, RidiDeviceName, IntPtr.Zero, ref size);
        if (size == 0) return "";
        IntPtr buf = Marshal.AllocHGlobal((int)size * 2 + 2);
        try
        {
            return GetRawInputDeviceInfo(h, RidiDeviceName, buf, ref size) == uint.MaxValue ? "" : Marshal.PtrToStringUni(buf) ?? "";
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>(vendor id, product id, usage page, usage) of a HID device.</summary>
    private static (int Vid, int Pid, int Page, int Usage)? DeviceInfo(IntPtr h)
    {
        uint size = 32;
        IntPtr buf = Marshal.AllocHGlobal(64);
        try
        {
            Marshal.WriteInt32(buf, 32);       // cbSize of RID_DEVICE_INFO
            if (GetRawInputDeviceInfo(h, RidiDeviceInfo, buf, ref size) == uint.MaxValue) return null;
            if (Marshal.ReadInt32(buf, 4) != RimTypeHid) return null;
            return (Marshal.ReadInt32(buf, 8), Marshal.ReadInt32(buf, 12), (ushort)Marshal.ReadInt16(buf, 20), (ushort)Marshal.ReadInt16(buf, 22));
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static IntPtr Preparsed(IntPtr h)
    {
        uint size = 0;
        GetRawInputDeviceInfo(h, RidiPreparsedData, IntPtr.Zero, ref size);
        if (size == 0) return IntPtr.Zero;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        if (GetRawInputDeviceInfo(h, RidiPreparsedData, buf, ref size) == uint.MaxValue)
        {
            Marshal.FreeHGlobal(buf);
            return IntPtr.Zero;
        }
        return buf;
    }

    private static string ProductName(string path, int vid, int pid)
    {
        if (path.Length > 0)
        {
            IntPtr h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);      // no access rights needed, share read/write
            if (h != IntPtr.Zero && h != new IntPtr(-1))
            {
                try
                {
                    var sb = new StringBuilder(128);
                    if (HidD_GetProductString(h, sb, sb.Capacity * 2) && sb.ToString().Trim().Length > 0) return sb.ToString().Trim();
                }
                finally { CloseHandle(h); }
            }
        }
        return $"Controller {vid:X4}:{pid:X4}";
    }

    private static bool IsController((int Vid, int Pid, int Page, int Usage) i) => i.Page == 0x01 && i.Usage is 0x04 or 0x05 or 0x08;

    private Device? Get(IntPtr h)
    {
        lock (_lock)
            if (_devices.TryGetValue(h, out var d)) return d;
        var info = DeviceInfo(h);
        if (info == null || !IsController(info.Value)) return null;
        var dev = new Device
        {
            Handle = h, Vid = info.Value.Vid, Pid = info.Value.Pid, Preparsed = Preparsed(h),
        };
        dev.Name = ProductName(DeviceName(h), dev.Vid, dev.Pid);
        lock (_lock)
        {
            if (_devices.TryGetValue(h, out var existing))
            {
                if (dev.Preparsed != IntPtr.Zero) Marshal.FreeHGlobal(dev.Preparsed);
                return existing;
            }
            _devices[h] = dev;
        }
        return dev;
    }

    private void RefreshDevices()
    {
        uint count = 0, size = (uint)Marshal.SizeOf<RawInputDeviceList>();
        GetRawInputDeviceList(null, ref count, size);
        if (count == 0) return;
        var list = new RawInputDeviceList[count];
        if (GetRawInputDeviceList(list, ref count, size) == uint.MaxValue) return;
        var present = new HashSet<IntPtr>();
        foreach (var d in list.Take((int)count))
        {
            if (d.Type != RimTypeHid) continue;
            if (Get(d.Device) != null) present.Add(d.Device);
        }
        lock (_lock)
            foreach (var h in _devices.Keys.Where(k => !present.Contains(k)).ToList())
            {
                if (_devices[h].Preparsed != IntPtr.Zero) Marshal.FreeHGlobal(_devices[h].Preparsed);
                _devices.Remove(h);
            }
    }

    private void HandleInput(IntPtr hRaw)
    {
        uint headerSize = (uint)(8 + 2 * IntPtr.Size);       // RAWINPUTHEADER
        uint size = 0;
        GetRawInputData(hRaw, RidInput, IntPtr.Zero, ref size, headerSize);
        if (size == 0) return;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(hRaw, RidInput, buf, ref size, headerSize) == uint.MaxValue) return;
            if ((uint)Marshal.ReadInt32(buf, 0) != RimTypeHid) return;
            IntPtr hDevice = Marshal.ReadIntPtr(buf, 8);
            var dev = Get(hDevice);
            if (dev == null || dev.Preparsed == IntPtr.Zero) return;
            int off = (int)headerSize;
            uint sizeHid = (uint)Marshal.ReadInt32(buf, off), countHid = (uint)Marshal.ReadInt32(buf, off + 4);
            if (sizeHid == 0 || countHid == 0) return;
            IntPtr report = buf + off + 8 + (int)(sizeHid * (countHid - 1));      // the newest report
            var usages = new ushort[256];
            uint n = (uint)usages.Length;
            int status = HidP_GetUsages(HidpInput, ButtonPage, 0, usages, ref n, dev.Preparsed, report, sizeHid);
            if (status != HidpStatusSuccess) return;
            var now = new HashSet<int>();
            for (int i = 0; i < n; i++) now.Add(usages[i]);
            Changed(dev, now);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static bool Matches(Device d, ButtonBinding b) =>
        (b.Mid != 0 || b.Pid != 0) ? d.Vid == b.Mid && d.Pid == b.Pid : d.Name == b.Device;

    private void Changed(Device dev, HashSet<int> now)
    {
        List<int> pressed;
        string? capture = null;
        ButtonBinding? got = null;
        lock (_lock)
        {
            pressed = now.Where(b => !dev.Down.Contains(b)).OrderBy(b => b).ToList();
            dev.Down = now;
            if (pressed.Count == 0) return;
            if (_captureAction != null && DateTime.UtcNow <= _captureUntil)
            {
                capture = _captureAction;
                _captureAction = null;
                got = new ButtonBinding(dev.Name, dev.Vid, dev.Pid, pressed[0]);
            }
        }
        if (capture != null)
        {
            Captured?.Invoke(capture, got);
            return;
        }
        foreach (var (name, binding) in new[] { ("save", SaveBinding?.Invoke()), ("restore", RestoreBinding?.Invoke()) })
        {
            if (binding == null || !Matches(dev, binding) || !pressed.Contains(binding.Button)) continue;
            var t = DateTime.UtcNow;
            lock (_lock)
            {
                if (_lastFired.TryGetValue(name, out var lt) && (t - lt).TotalMilliseconds < 400) continue;
                _lastFired[name] = t;
            }
            Pressed?.Invoke(name);
        }
    }

    // ---------------------------------------------------------------- capture / info for the app
    public void StartCapture(string action)
    {
        lock (_lock)
        {
            _captureAction = action;
            _captureUntil = DateTime.UtcNow.AddSeconds(10);
        }
    }

    public void CancelCapture() { lock (_lock) _captureAction = null; }

    /// <summary>The action being captured, or null. A capture that ran out of time is reported through Captured.</summary>
    public string? CaptureAction
    {
        get
        {
            string? expired = null;
            lock (_lock)
            {
                if (_captureAction != null && DateTime.UtcNow > _captureUntil)
                {
                    expired = _captureAction;
                    _captureAction = null;
                }
                else return _captureAction;
            }
            Captured?.Invoke(expired, null);
            return null;
        }
    }

    public List<string> DeviceNames() { lock (_lock) return _devices.Values.Select(d => d.Name).Distinct().OrderBy(n => n).ToList(); }

    public string? Problem { get { lock (_lock) return _attached ? null : _attachError ?? "Controller input is not connected yet."; } }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var d in _devices.Values)
                if (d.Preparsed != IntPtr.Zero) Marshal.FreeHGlobal(d.Preparsed);
            _devices.Clear();
        }
    }
}
