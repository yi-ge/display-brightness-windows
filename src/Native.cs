using System.Runtime.InteropServices;

namespace DisplayBrightness;

internal static class Native
{
    public const int WmHotkey = 0x0312;
    public const int WmInput = 0x00FF;
    public const int WmInputDeviceChange = 0x00FE;
    public const int WmDisplayChange = 0x007E;
    public const int WmDeviceChange = 0x0219;
    public const int WmPowerBroadcast = 0x0218;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Point(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Rect(int Left, int Top, int Right, int Bottom)
    {
        public Rectangle Bounds => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    internal delegate bool MonitorCallback(nint monitor, nint dc, nint bounds, nint data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DisplayDevice
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct PhysicalMonitor
    {
        public nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawInputDevice
    {
        public ushort Page;
        public ushort Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public nint Device;
        public nuint Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceInterfaceFilter
    {
        public uint Size;
        public uint Type;
        public uint Reserved;
        public Guid ClassGuid;
        public ushort Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct AdapterId(uint Low, int High);

    [StructLayout(LayoutKind.Sequential)]
    internal struct DisplayPath
    {
        public AdapterId SourceAdapter;
        public uint SourceId;
        public uint SourceMode;
        public uint SourceStatus;
        public AdapterId TargetAdapter;
        public uint TargetId;
        public uint TargetMode;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint TargetStatus;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DisplayInfoHeader
    {
        public uint Type;
        public uint Size;
        public AdapterId Adapter;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SourceName
    {
        public DisplayInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct TargetName
    {
        public DisplayInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufacturer;
        public ushort EdidProduct;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [DllImport("user32.dll")]
    public static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll")]
    public static extern nint MonitorFromPoint(Point point, uint flags);

    [DllImport("user32.dll")]
    public static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool EnumDisplayDevices(string adapter, uint index, ref DisplayDevice device, uint flags);

    [DllImport("user32.dll")]
    public static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);

    [DllImport("user32.dll")]
    public static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DisplayPath[] paths,
        ref uint modeCount, nint modes, nint topology);

    [DllImport("user32.dll")]
    public static extern int DisplayConfigGetDeviceInfo(ref SourceName name);

    [DllImport("user32.dll")]
    public static extern int DisplayConfigGetDeviceInfo(ref TargetName name);

    [DllImport("dxva2.dll")]
    public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);

    [DllImport("dxva2.dll")]
    public static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] PhysicalMonitor[] physical);

    [DllImport("dxva2.dll")]
    public static extern bool DestroyPhysicalMonitors(uint count,
        [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll")]
    public static extern bool GetMonitorBrightness(nint monitor, out uint minimum, out uint current, out uint maximum);

    [DllImport("dxva2.dll")]
    public static extern bool SetMonitorBrightness(nint monitor, uint brightness);

    [DllImport("dxva2.dll")]
    public static extern bool GetVCPFeatureAndVCPFeatureReply(nint monitor, byte code, nint codeType,
        out uint current, out uint maximum);

    [DllImport("dxva2.dll")]
    public static extern bool SetVCPFeature(nint monitor, byte code, uint value);

    [DllImport("user32.dll")]
    public static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    public static extern uint GetRawInputData(nint input, uint command, nint data, ref uint size, uint headerSize);

    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    public static extern uint GetRawInputDeviceInfo(nint device, uint command, nint data, ref uint size);

    [DllImport("hid.dll")]
    public static extern int HidP_MaxUsageListLength(int reportType, ushort page, nint preparsed);

    [DllImport("hid.dll")]
    public static extern int HidP_GetUsages(int reportType, ushort page, ushort linkCollection,
        [Out] ushort[] usages, ref uint count, nint preparsed, nint report, uint length);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint RegisterDeviceNotification(nint window, ref DeviceInterfaceFilter filter, uint flags);

    [DllImport("user32.dll")]
    public static extern bool UnregisterDeviceNotification(nint notification);

    [DllImport("user32.dll")]
    public static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(nint icon);
}
