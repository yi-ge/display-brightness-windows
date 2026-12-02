using System.Management;
using System.Runtime.InteropServices;
using WmiOptions = System.Management.EnumerationOptions;
using System.Diagnostics;

namespace DisplayBrightness;

internal enum BrightnessBackend { Software, System, DdcBrightness, DdcVcp }

internal sealed record DisplayTarget(string Id, string Name, string GdiName, Rectangle Bounds,
    Rectangle WorkArea, bool IsPrimary, bool HasSingleEndpoint, string? Connection = null);

internal sealed record DisplayLevel(DisplayTarget Target, BrightnessBackend Backend, int Percent = 100,
    bool Blackout = false, bool AtMinimum = false, string? PanelInstance = null, byte PanelMinimum = 0)
{
    public int VisiblePercent => Blackout ? 0 : Percent;

    public string Mode => Backend switch
    {
        BrightnessBackend.System => "System backlight",
        BrightnessBackend.Software => "Software dimming",
        _ => "DDC/CI backlight"
    };
}

internal static class DisplayControl
{
    private const byte DdcLuminance = 0x10;
    private const string WmiScope = @"root\wmi";
    private sealed record Panel(string Instance, byte Current, byte[] Levels);
    private sealed record Endpoint(string Source, string Id, string Name, uint? OutputTechnology);
    private readonly record struct DdcLevel(BrightnessBackend Backend, uint Minimum, uint Current, uint Maximum)
    {
        public int Percent => BrightnessMath.Percent(Maximum, Current);
        public bool AtMinimum => Current <= Minimum;
    }

    public static DisplayTarget[] Topology()
    {
        var displays = new List<DisplayTarget>();
        var endpoints = ActiveEndpoints();
        Native.EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new Native.MonitorInfo { Size = (uint)Marshal.SizeOf<Native.MonitorInfo>() };
            if (Native.GetMonitorInfo(monitor, ref info) && !info.Monitor.Bounds.IsEmpty)
                displays.Add(Describe(info, endpoints));
            return true;
        }, 0);
        return displays.OrderByDescending(target => target.IsPrimary)
            .ThenBy(target => target.GdiName, StringComparer.Ordinal).ToArray();
    }

    private static DisplayTarget Describe(Native.MonitorInfo screen, Endpoint[] endpoints)
    {
        var attached = endpoints.Where(endpoint => endpoint.Source == screen.DeviceName).ToArray();
        if (attached.Length == 0)
            attached = EnumerateEndpoints(screen.DeviceName);
        var name = string.Join(" + ", attached.Select(endpoint => endpoint.Name).Where(name => !string.IsNullOrWhiteSpace(name)));
        if (name.Length == 0)
            name = screen.DeviceName.Replace(@"\\.\", "");

        var id = attached.Length > 0 && attached.All(endpoint => !string.IsNullOrEmpty(endpoint.Id))
            ? string.Join("|", attached.Select(endpoint => endpoint.Id).Order(StringComparer.OrdinalIgnoreCase))
            : screen.DeviceName;
        if (attached.Length > 1)
        {
            id = screen.DeviceName + "|" + id;
            name += " (mirrored)";
        }
        var connection = attached.Length == 1 ? DescribeConnection(attached[0].OutputTechnology) : null;
        return new(id, name, screen.DeviceName, screen.Monitor.Bounds, screen.Work.Bounds,
            (screen.Flags & 1) != 0, attached.Length <= 1, connection);
    }

    private static Endpoint[] EnumerateEndpoints(string source)
    {
        var endpoints = new List<Endpoint>();
        for (uint i = 0; ; i++)
        {
            var device = new Native.DisplayDevice { Size = (uint)Marshal.SizeOf<Native.DisplayDevice>() };
            if (!Native.EnumDisplayDevices(source, i, ref device, 1))
                break;
            if ((device.StateFlags & 1) != 0)
                endpoints.Add(new(source, device.DeviceId, device.DeviceString, null));
        }
        return endpoints.ToArray();
    }

    private static Endpoint[] ActiveEndpoints()
    {
        const uint activeOnly = 2;
        const int modeInfoSize = 64; // sizeof(DISPLAYCONFIG_MODE_INFO), including its native union.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (Native.GetDisplayConfigBufferSizes(activeOnly, out uint pathCount, out uint modeCount) != 0 ||
                pathCount == 0)
                break;
            var paths = new Native.DisplayPath[pathCount];
            var modes = Marshal.AllocHGlobal(checked((int)modeCount * modeInfoSize));
            try
            {
                var status = Native.QueryDisplayConfig(activeOnly, ref pathCount, paths, ref modeCount, modes, 0);
                if (status == 122) // The display configuration changed between the two calls.
                    continue;
                if (status != 0)
                    break;
                return paths.Take((int)pathCount).Select(NameEndpoint).OfType<Endpoint>().ToArray();
            }
            finally { Marshal.FreeHGlobal(modes); }
        }
        return [];
    }

    private static Endpoint? NameEndpoint(Native.DisplayPath path)
    {
        var source = new Native.SourceName
        {
            Header = new() { Type = 1, Size = (uint)Marshal.SizeOf<Native.SourceName>(),
                Adapter = path.SourceAdapter, Id = path.SourceId }
        };
        if (Native.DisplayConfigGetDeviceInfo(ref source) != 0)
            return null;
        var target = new Native.TargetName
        {
            Header = new() { Type = 2, Size = (uint)Marshal.SizeOf<Native.TargetName>(),
                Adapter = path.TargetAdapter, Id = path.TargetId }
        };
        if (Native.DisplayConfigGetDeviceInfo(ref target) != 0)
            return new(source.DeviceName, "", "", path.OutputTechnology);
        return new(source.DeviceName, target.DevicePath, target.FriendlyName, target.OutputTechnology);
    }

    private static string? DescribeConnection(uint? technology) => technology switch
    {
        5 => "HDMI",
        10 => "DisplayPort",
        6 or 11 or 13 or 0x80000000 => "Internal",
        15 => "Miracast",
        16 => "Indirect wired",
        17 => "Indirect virtual",
        null => null,
        _ => $"Video output {technology}"
    };

    public static DisplayLevel[] Probe(DisplayTarget[] targets)
    {
        var panels = ReadPanels();
        return targets.Select(target =>
        {
            var panel = panels.FirstOrDefault(panel => BelongsTo(panel.Instance, target.Id));
            if (panel is not null && target.HasSingleEndpoint)
                return ReadPanelLevel(new(target, BrightnessBackend.System), panel);

            var ddc = WithMonitor<DdcLevel?>(target, monitor => ReadDdc(monitor));
            return ddc is { } level
                ? new DisplayLevel(target, level.Backend, level.Percent, AtMinimum: level.AtMinimum)
                : new DisplayLevel(target, BrightnessBackend.Software);
        }).ToArray();
    }

    public static DisplayLevel Adjust(DisplayLevel display, int steps, bool observeSystem = false)
    {
        if (observeSystem && display.Backend == BrightnessBackend.System)
        {
            if (display.Blackout && steps < 0)
                return display;
            var panel = ReadPanels(display.PanelInstance).FirstOrDefault();
            if (panel is null)
                return display with { Blackout = false };
            return ReadPanelLevel(display, panel) with
            {
                Blackout = steps < 0 && display.AtMinimum && panel.Current <= panel.Levels[0]
            };
        }

        if (display.Blackout && steps < 0)
            return display;

        int desired = Math.Clamp(display.VisiblePercent + steps * BrightnessMath.Step, 0, 100);
        if (display.Backend == BrightnessBackend.Software)
            return display with { Percent = desired, Blackout = desired == 0 };

        // Keep the last hardware level so removing the overlay restores the display immediately.
        if (display.Blackout)
            return display with { Blackout = false };
        var updated = display.Backend == BrightnessBackend.System
            ? AdjustPanel(display, steps)
            : WithMonitor(display.Target, monitor => AdjustDdc(display, monitor, steps, display.Backend)
                ?? (display.Backend == BrightnessBackend.DdcBrightness
                    ? AdjustDdc(display, monitor, steps, BrightnessBackend.DdcVcp) : null));
        if (updated is not null)
            return updated;
        // Software opacity is relative to the remaining backlight level.
        desired = Math.Clamp(100 + steps * BrightnessMath.Step, 0, 100);
        return display with
        {
            Backend = BrightnessBackend.Software, Percent = desired,
            Blackout = desired == 0, AtMinimum = false, PanelInstance = null
        };
    }

    private static DisplayLevel ReadPanelLevel(DisplayLevel display, Panel panel) => display with
    {
        Percent = Math.Clamp((int)panel.Current, 1, 100), AtMinimum = panel.Current <= panel.Levels[0],
        Blackout = false, PanelInstance = panel.Instance, PanelMinimum = panel.Levels[0]
    };

    private static DisplayLevel? AdjustPanel(DisplayLevel display, int steps)
    {
        var panel = ReadPanels(display.PanelInstance).FirstOrDefault();
        if (panel is null)
            return null;
        display = ReadPanelLevel(display, panel);
        int desired = Math.Clamp(display.Percent + steps * BrightnessMath.Step, 0, 100);
        if (steps < 0 && (desired == 0 || display.AtMinimum))
            return display with { Blackout = true };
        byte next = BrightnessMath.PanelTarget(panel.Levels, panel.Current, desired, Math.Sign(steps));

        try
        {
            using var search = Search("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
            using var entries = search.Get();
            foreach (ManagementObject entry in entries)
            {
                using (entry)
                {
                    if (!string.Equals(entry["InstanceName"] as string, panel.Instance, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (panel.Current != next)
                    {
                        using var input = entry.GetMethodParameters("WmiSetBrightness");
                        input["Timeout"] = 0u;
                        input["Brightness"] = next;
                        using var result = entry.InvokeMethod("WmiSetBrightness", input, null);
                        if (result?["ReturnValue"] is not uint status || status != 0)
                            return null;
                    }
                    var actual = ReadPanels(panel.Instance).FirstOrDefault();
                    return actual is not null ? ReadPanelLevel(display, actual) : null;
                }
            }
        }
        catch (Exception e) when (IsWmiUnavailable(e)) { }
        return null;
    }

    private static Panel[] ReadPanels(string? exactInstance = null)
    {
        try
        {
            using var search = Search("SELECT InstanceName, CurrentBrightness, Level FROM WmiMonitorBrightness WHERE Active = TRUE");
            using var entries = search.Get();
            var panels = new List<Panel>();
            foreach (ManagementObject entry in entries)
            {
                using (entry)
                {
                    if (entry["InstanceName"] is string instance && entry["CurrentBrightness"] is byte current &&
                        entry["Level"] is byte[] { Length: > 0 } levels &&
                        (exactInstance is null || string.Equals(instance, exactInstance, StringComparison.OrdinalIgnoreCase)))
                        panels.Add(new(instance, current, levels.Distinct().Order().ToArray()));
                }
            }
            return panels.ToArray();
        }
        catch (Exception e) when (IsWmiUnavailable(e))
        {
            return [];
        }
    }

    private static ManagementObjectSearcher Search(string query) =>
        new(new ManagementScope(WmiScope), new ObjectQuery(query),
            new WmiOptions { Timeout = TimeSpan.FromSeconds(2) });

    public static bool IsWmiUnavailable(Exception error) =>
        error is ManagementException or COMException or UnauthorizedAccessException;

    internal static bool BelongsTo(string instance, string interfacePath)
    {
        if (!interfacePath.StartsWith(@"\\?\", StringComparison.Ordinal))
            return false;
        var parts = interfacePath[4..].Split('#');
        if (parts.Length != 4)
            return false;
        var pnpId = string.Join("\\", parts.Take(3));
        return instance.Equals(pnpId, StringComparison.OrdinalIgnoreCase)
            || (instance.StartsWith(pnpId + "_", StringComparison.OrdinalIgnoreCase)
                && uint.TryParse(instance.AsSpan(pnpId.Length + 1), out _));
    }

    private static DisplayLevel? AdjustDdc(DisplayLevel display, nint monitor, int steps,
        BrightnessBackend backend)
    {
        var reading = ReadDdc(monitor, backend);
        if (reading is not { } level)
            return null;
        int desired = Math.Clamp(level.Percent + steps * BrightnessMath.Step, 0, 100);
        display = display with { Backend = backend, Percent = level.Percent, AtMinimum = level.AtMinimum };
        if (steps < 0 && (desired == 0 || display.AtMinimum))
            return display with { Blackout = true };
        uint next = BrightnessMath.Target(level.Minimum, level.Maximum, level.Current, desired, Math.Sign(steps));
        if (next != level.Current)
        {
            bool written = level.Backend == BrightnessBackend.DdcBrightness
                ? Native.SetMonitorBrightness(monitor, next)
                : Native.SetVCPFeature(monitor, DdcLuminance, next);
            if (!written)
                return null;
            // Some displays keep returning the old value for several refreshes after a write.
            long writtenAt = Stopwatch.GetTimestamp();
            do
            {
                Thread.Sleep(85);
                reading = ReadDdc(monitor, backend);
                if (reading is { } readback && readback.Current != level.Current)
                    break;
            } while (Stopwatch.GetElapsedTime(writtenAt).TotalMilliseconds < 800);
            if (reading is null || reading.Value.Current == level.Current)
                return null;
        }
        return reading is { } actual ? display with
        {
            Blackout = false, Percent = actual.Percent, AtMinimum = actual.AtMinimum
        } : null;
    }

    private static DdcLevel? ReadDdc(nint monitor, BrightnessBackend? backend = null)
    {
        if (backend is null or BrightnessBackend.DdcBrightness &&
            Native.GetMonitorBrightness(monitor, out uint min, out uint current, out uint max) &&
            min < max && current >= min && current <= max)
            return new(BrightnessBackend.DdcBrightness, min, current, max);
        if (backend is null or BrightnessBackend.DdcVcp &&
            Native.GetVCPFeatureAndVCPFeatureReply(monitor, DdcLuminance, 0, out current, out max) &&
            max > 0 && current <= max)
            return new(BrightnessBackend.DdcVcp, 0, current, max);
        return null;
    }

    private static T? WithMonitor<T>(DisplayTarget target, Func<nint, T?> action)
    {
        if (!target.HasSingleEndpoint)
            return default;
        var handle = Native.MonitorFromPoint(new(target.Bounds.Left + target.Bounds.Width / 2,
            target.Bounds.Top + target.Bounds.Height / 2), 0);
        var info = new Native.MonitorInfo { Size = (uint)Marshal.SizeOf<Native.MonitorInfo>() };
        if (handle == 0 || !Native.GetMonitorInfo(handle, ref info) || info.DeviceName != target.GdiName)
            return default;
        if (!string.Equals(Describe(info, ActiveEndpoints()).Id, target.Id, StringComparison.OrdinalIgnoreCase))
            return default;
        if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(handle, out uint count) || count != 1)
            return default;

        var monitors = new Native.PhysicalMonitor[1];
        if (!Native.GetPhysicalMonitorsFromHMONITOR(handle, count, monitors))
            return default;
        try { return action(monitors[0].Handle); }
        finally { Native.DestroyPhysicalMonitors(count, monitors); }
    }
}
