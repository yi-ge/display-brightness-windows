using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DisplayBrightness;

internal sealed class BrightnessKeys(nint window, Action<int> adjust, Action restore, Action<int> native) : IDisposable
{
    public const string Down = "Ctrl + Alt + Down";
    public const string Up = "Ctrl + Alt + Up";
    public const string Recover = "Ctrl + Alt + Shift + Up";
    private const int DimId = 1;
    private const int BrightenId = 2;
    private const int RestoreId = 3;
    private const ushort ConsumerPage = 0x0C;
    private const uint Input = 0x10000003;
    private const uint PreparsedData = 0x20000005;
    private const int HidSuccess = 0x00110000;
    private readonly Dictionary<nint, ConsumerState> devices = new();
    private readonly List<int> hotkeys = [];
    private bool nativeRegistered;

    private sealed class ConsumerState
    {
        public int Direction;
        public long LastStep;
    }

    public bool UpAvailable => hotkeys.Contains(BrightenId);
    public bool RestoreAvailable => hotkeys.Contains(RestoreId);
    public bool DownAvailable => hotkeys.Contains(DimId);
    public bool NativeAvailable => nativeRegistered;

    public void RegisterHotkeys()
    {
        const uint ctrlAltNoRepeat = 0x4003;
        Register(DimId, ctrlAltNoRepeat, Keys.Down);
        Register(BrightenId, ctrlAltNoRepeat, Keys.Up);
        Register(RestoreId, ctrlAltNoRepeat | 0x0004, Keys.Up);
    }

    private void Register(int id, uint modifiers, Keys key)
    {
        if (Native.RegisterHotKey(window, id, modifiers, (uint)key))
            hotkeys.Add(id);
    }

    public bool SetNative(bool enabled)
    {
        if (nativeRegistered == enabled)
            return true;

        Native.RawInputDevice[] input =
        [
            new() { Page = ConsumerPage, Usage = 1, Flags = enabled ? 0x2100u : 1u,
                Target = enabled ? window : 0 }
        ];
        if (!Native.RegisterRawInputDevices(input, 1, (uint)Marshal.SizeOf<Native.RawInputDevice>()))
            return false;
        nativeRegistered = enabled;
        devices.Clear();
        return true;
    }

    public void HandleHotkey(nint id)
    {
        switch ((int)id)
        {
            case DimId: adjust(-1); break;
            case BrightenId: adjust(+1); break;
            case RestoreId: restore(); break;
        }
    }

    public void Forget(nint device) => devices.Remove(device);

    public void HandleRawInput(nint rawInput)
    {
        if (!nativeRegistered)
            return;
        uint size = 0;
        uint headerSize = (uint)Marshal.SizeOf<Native.RawInputHeader>();
        if (Native.GetRawInputData(rawInput, Input, 0, ref size, headerSize) != 0 ||
            size < headerSize + 8 || size > 1024 * 1024)
            return;

        nint data = Marshal.AllocHGlobal((int)size);
        try
        {
            var read = Native.GetRawInputData(rawInput, Input, data, ref size, headerSize);
            if (read != size || size < headerSize + 8)
                return;
            var header = Marshal.PtrToStructure<Native.RawInputHeader>(data);
            if (header.Type != 2 || header.Device == 0)
                return;
            int length = Marshal.ReadInt32(data, (int)headerSize);
            int count = Marshal.ReadInt32(data, (int)headerSize + 4);
            if (length < 1 || count < 1 || (long)length * count > size - headerSize - 8)
                return;
            ReadConsumerReports(header.Device, data + (int)headerSize + 8, length, count);
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private void ReadConsumerReports(nint device, nint firstReport, int length, int count)
    {
        uint size = 0;
        if (Native.GetRawInputDeviceInfo(device, PreparsedData, 0, ref size) == uint.MaxValue ||
            size is 0 or > 1024 * 1024)
            return;
        nint preparsed = Marshal.AllocHGlobal((int)size);
        try
        {
            if (Native.GetRawInputDeviceInfo(device, PreparsedData, preparsed, ref size) == uint.MaxValue)
                return;
            int maxUsages = Native.HidP_MaxUsageListLength(0, ConsumerPage, preparsed);
            if (maxUsages is < 1 or > 4096)
                return;
            var usages = new ushort[maxUsages];
            for (int i = 0; i < count; i++)
            {
                uint used = (uint)usages.Length;
                if (Native.HidP_GetUsages(0, ConsumerPage, 0, usages, ref used, preparsed,
                    firstReport + i * length, (uint)length) != HidSuccess)
                    continue;
                var active = usages.AsSpan(0, (int)used);
                bool up = active.Contains((ushort)0x6F);
                bool down = active.Contains((ushort)0x70);
                AcceptReport(device, up == down ? 0 : up ? 1 : -1);
            }
        }
        finally { Marshal.FreeHGlobal(preparsed); }
    }

    private void AcceptReport(nint device, int direction)
    {
        if (!devices.TryGetValue(device, out var state))
            devices.Add(device, state = new ConsumerState());
        long now = Stopwatch.GetTimestamp();
        if (direction != 0 && (direction != state.Direction ||
            Stopwatch.GetElapsedTime(state.LastStep, now).TotalMilliseconds >= 125))
        {
            state.LastStep = now;
            native(direction);
        }
        state.Direction = direction;
    }

    public void Dispose()
    {
        SetNative(false);
        foreach (int id in hotkeys)
            Native.UnregisterHotKey(window, id);
        hotkeys.Clear();
    }
}
