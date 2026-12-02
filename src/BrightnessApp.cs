using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace DisplayBrightness;

internal sealed class BrightnessApp : ApplicationContext
{
    private readonly TextWriter? log;
    private readonly Preferences preferences = new();
    private readonly MessageWindow window;
    private readonly BrightnessKeys keys;
    private readonly Icon icon;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip menu = new();
    private readonly Feedback feedback = new();
    private readonly Dictionary<string, Shade> shades = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Windows.Forms.Timer topologyPoll = new() { Interval = 2400 };
    private readonly System.Windows.Forms.Timer topologyDebounce = new() { Interval = 550 };
    private readonly List<Adjustment> pending = [];
    private DisplayTarget[] topology = [];
    private DisplayLevel[] displays = [];
    private ManagementEventWatcher? panelWatcher;
    private bool watcherTried;
    private bool refreshPending;
    private bool processing;
    private bool closed;
    private int revision;

    private readonly record struct Adjustment(string Id, int Steps, bool Native);

    public BrightnessApp(TextWriter? log)
    {
        this.log = log;
        if (SynchronizationContext.Current is null)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        window = new MessageWindow(ReceiveMessage);
        keys = new BrightnessKeys(window.Handle, steps => Adjust(steps), Restore, steps => Adjust(steps, true));
        icon = CreateTrayIcon();
        tray = new NotifyIcon { Icon = icon, Text = "Display Brightness", ContextMenuStrip = menu, Visible = true };
        tray.MouseDoubleClick += (_, args) => { if (args.Button == MouseButtons.Left) ShowCurrent(); };
        menu.Opening += (_, _) => RebuildMenu();
        keys.RegisterHotkeys();
        keys.SetNative(preferences.Current.NativeKeys);
        Log("ready", $"windows={Environment.OSVersion.Version} process={RuntimeInformation.ProcessArchitecture} " +
            $"userInteractive={Environment.UserInteractive} startup={TryReadStartup()} " +
            $"hotkeyDown={keys.DownAvailable} hotkeyUp={keys.UpAvailable} hotkeyRestore={keys.RestoreAvailable} nativeHid={keys.NativeAvailable}");

        topologyPoll.Tick += (_, _) => CheckTopology();
        topologyDebounce.Tick += (_, _) =>
        {
            topologyDebounce.Stop();
            CheckTopology(force: true);
        };
        topologyPoll.Start();
        // Start on the first message-loop turn so continuations return to the desktop thread.
        topologyDebounce.Interval = 1;
        topologyDebounce.Start();
    }

    private DisplayLevel? Selected()
    {
        var preferred = preferences.Current.PreferredDisplay;
        return displays.FirstOrDefault(display => SameId(display.Target.Id, preferred))
            ?? displays.FirstOrDefault(display => display.Target.Bounds.Contains(Cursor.Position))
            ?? displays.FirstOrDefault();
    }

    private static bool SameId(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private void ReceiveMessage(int message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case Native.WmHotkey:
                Log("hotkey", wParam.ToString());
                keys.HandleHotkey(wParam);
                break;
            case Native.WmInput:
                keys.HandleRawInput(lParam);
                break;
            case Native.WmInputDeviceChange:
                keys.Forget(lParam);
                break;
            case Native.WmDisplayChange:
                ScheduleTopologyCheck();
                break;
            case Native.WmDeviceChange when (long)wParam is 0x8000 or 0x8004 && lParam != 0:
                ScheduleTopologyCheck();
                break;
            case Native.WmPowerBroadcast when (long)wParam is 7 or 18:
                ScheduleTopologyCheck();
                break;
        }
    }

    private void ScheduleTopologyCheck()
    {
        topologyDebounce.Stop();
        topologyDebounce.Interval = 550;
        topologyDebounce.Start();
        var current = DisplayControl.Topology();
        if (!topology.SequenceEqual(current))
            ReplaceTopology(current);
    }

    private void CheckTopology(bool force = false)
    {
        var current = DisplayControl.Topology();
        if (!topology.SequenceEqual(current))
            ReplaceTopology(current);
        else if (force)
        {
            refreshPending = true;
            Drain();
        }
    }

    private void ReplaceTopology(DisplayTarget[] current)
    {
        topology = current;
        revision++;
        feedback.Dismiss();
        pending.Clear();
        foreach (var shade in shades.Values)
            shade.Dispose();
        shades.Clear();
        displays = [];
        refreshPending = true;
        Drain();
    }

    private void Adjust(int steps, bool native = false)
    {
        var selected = Selected();
        if (selected is null)
            return;
        if (native)
            Log("native-key", steps.ToString());
        Queue(selected, steps, native);
    }

    private void Queue(DisplayLevel selected, int steps, bool native = false)
    {
        var command = new Adjustment(selected.Target.Id, steps, native);
        if (pending.Count > 0 && pending[^1] is var last && SameId(last.Id, command.Id) &&
            Math.Sign(last.Steps) == steps && last.Native == native &&
            (!native || selected.Backend != BrightnessBackend.System))
        {
            pending[^1] = last with { Steps = Math.Clamp(last.Steps + steps, -17, 17) };
        }
        else if (pending.Count < 32)
            pending.Add(command);
        Drain();
    }

    private async void Drain()
    {
        if (processing || closed)
            return;
        processing = true;
        try
        {
            while (!closed && (refreshPending || pending.Count > 0))
            {
                int startedAt = revision;
                if (refreshPending)
                {
                    var targets = topology;
                    refreshPending = false;
                    var probed = await Task.Run(() => DisplayControl.Probe(targets));
                    if (closed || startedAt != revision)
                        continue;

                    var previous = displays;
                    displays = probed.Select(display =>
                    {
                        var old = previous.FirstOrDefault(entry => SameId(entry.Target.Id, display.Target.Id));
                        if (old is { Backend: BrightnessBackend.Software } &&
                            display.Backend == BrightnessBackend.Software)
                            return old with { Target = display.Target };
                        return display with { Blackout = old?.Blackout == true };
                    }).ToArray();
                    foreach (var display in displays)
                    {
                        UpdateShade(display);
                        LogDisplay("display", display);
                    }
                    WatchSystemBrightness();
                    continue;
                }

                var command = pending[0];
                pending.RemoveAt(0);
                int index = Array.FindIndex(displays, display => SameId(display.Target.Id, command.Id));
                if (index < 0)
                    continue;
                var current = displays[index];
                var next = await Task.Run(async () =>
                {
                    if (command.Native && current.Backend == BrightnessBackend.System)
                        await Task.Delay(175).ConfigureAwait(false);
                    return DisplayControl.Adjust(current, command.Steps, command.Native);
                });
                if (closed || startedAt != revision)
                    continue;
                if (next.Blackout && !keys.UpAvailable && !keys.RestoreAvailable)
                {
                    feedback.Show(current, "Brighten shortcut unavailable");
                    continue;
                }
                Present(index, next);
            }
        }
        finally
        {
            processing = false;
        }
    }

    private void Present(int index, DisplayLevel next)
    {
        if (UpdateShade(next))
        {
            displays[index] = next;
            feedback.Show(next);
            LogDisplay("level", next);
        }
        else
        {
            var visible = next with { Blackout = false, Percent = 100 };
            displays[index] = visible;
            feedback.Show(visible, "Display overlay unavailable");
            Log("overlay-error", next.Target.GdiName);
        }
    }

    private bool UpdateShade(DisplayLevel display)
    {
        bool needsShade = display.Blackout ||
            display.Backend == BrightnessBackend.Software && display.Percent < 100;
        if (!needsShade)
        {
            if (shades.Remove(display.Target.Id, out var old))
                old.Dispose();
            return true;
        }

        if (!shades.TryGetValue(display.Target.Id, out var shade))
            shades.Add(display.Target.Id, shade = new Shade());
        return shade.Show(display);
    }

    private void Restore()
    {
        // Discard queued key presses and any in-flight result that could darken the screen again.
        revision++;
        pending.Clear();
        foreach (var shade in shades.Values)
            shade.Dispose();
        shades.Clear();

        for (int i = 0; i < displays.Length; i++)
        {
            var display = displays[i];
            displays[i] = display with
            {
                Blackout = false, Percent = display.Backend == BrightnessBackend.Software ? 100 : display.Percent
            };
        }
        ShowCurrent();
        Log("restore", "all overlays cleared");
        refreshPending = true;
        Drain();
    }

    private void WatchSystemBrightness()
    {
        if (watcherTried || !displays.Any(display => display.Backend == BrightnessBackend.System))
            return;
        watcherTried = true;
        var context = SynchronizationContext.Current!;
        try
        {
            panelWatcher = new ManagementEventWatcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessEvent");
            panelWatcher.EventArrived += (_, args) =>
            {
                using var change = args.NewEvent;
                if (change["InstanceName"] is string instance && change["Brightness"] is byte level)
                    context.Post(_ => ShowSystemChange(instance, level), null);
            };
            panelWatcher.Start();
        }
        catch (Exception error) when (DisplayControl.IsWmiUnavailable(error))
        {
            panelWatcher?.Dispose();
            panelWatcher = null;
            Log("system-events", error.GetType().Name);
        }
    }

    private void ShowSystemChange(string instance, byte level)
    {
        if (closed || processing || !preferences.Current.NativeKeys)
            return;
        int i = Array.FindIndex(displays, entry => SameId(entry.PanelInstance, instance));
        if (i < 0)
            return;
        var display = displays[i];
        int percent = Math.Clamp((int)level, 1, 100);
        bool atMinimum = level <= display.PanelMinimum;
        if (display.Percent == percent && display.AtMinimum == atMinimum)
            return;

        Present(i, display with
        {
            Percent = percent,
            Blackout = display.Blackout && atMinimum,
            AtMinimum = atMinimum
        });
    }

    private void ShowCurrent()
    {
        if (Selected() is { } selected)
            feedback.Show(selected);
    }

    private void RebuildMenu()
    {
        while (menu.Items.Count > 0)
        {
            var item = menu.Items[0];
            menu.Items.RemoveAt(0);
            item.Dispose();
        }

        var selected = Selected();
        var status = menu.Items.Add(selected is null ? "Detecting displays…" :
            $"{selected.Target.Name}  ·  {selected.VisiblePercent}%  ·  {selected.Mode}");
        status.Enabled = false;
        menu.Items.Add(new ToolStripSeparator());
        AddCommand($"Increase brightness   {BrightnessKeys.Up}", () => Adjust(1), selected is not null);
        AddCommand($"Decrease brightness   {BrightnessKeys.Down}", () => Adjust(-1), selected is not null);
        AddCommand($"Clear dimming   {BrightnessKeys.Recover}", Restore);
        menu.Items.Add(new ToolStripSeparator());

        var displayMenu = new ToolStripMenuItem("Controlled display");
        displayMenu.DropDownItems.Add(new ToolStripMenuItem("Automatic (under pointer)", null,
            (_, _) => ChangePreferences(preferences.Current with { PreferredDisplay = null }))
            { Checked = preferences.Current.PreferredDisplay is null });
        foreach (var display in displays)
        {
            var target = display.Target;
            string label = $"{target.Name} ({target.GdiName.Replace(@"\\.\", "")})";
            displayMenu.DropDownItems.Add(new ToolStripMenuItem(label, null,
                (_, _) => ChangePreferences(preferences.Current with { PreferredDisplay = target.Id }))
                { Checked = SameId(target.Id, preferences.Current.PreferredDisplay) });
        }
        menu.Items.Add(displayMenu);
        AddCommand("Detect displays again", () => CheckTopology(force: true));
        menu.Items.Add(new ToolStripMenuItem("Use native brightness keys", null, (_, _) =>
        {
            bool enabled = !preferences.Current.NativeKeys;
            if (keys.SetNative(enabled))
                ChangePreferences(preferences.Current with { NativeKeys = enabled });
            else
                Notify("Windows did not register the native brightness keys.");
        }) { Checked = preferences.Current.NativeKeys });
        menu.Items.Add(new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartup())
            { Checked = TryReadStartup() });
        if (!keys.DownAvailable || !keys.UpAvailable || !keys.RestoreAvailable)
        {
            var conflicts = new[] { (keys.DownAvailable, BrightnessKeys.Down), (keys.UpAvailable, BrightnessKeys.Up),
                (keys.RestoreAvailable, BrightnessKeys.Recover) }.Where(binding => !binding.Item1);
            menu.Items.Add(new ToolStripMenuItem("Shortcut already in use")
            {
                Enabled = false, ToolTipText = string.Join(", ", conflicts.Select(binding => binding.Item2))
            });
        }
        menu.Items.Add(new ToolStripSeparator());
        AddCommand("Exit", ExitThread);
    }

    private void AddCommand(string label, Action action, bool enabled = true) =>
        menu.Items.Add(new ToolStripMenuItem(label, null, (_, _) => action()) { Enabled = enabled });

    private void ChangePreferences(Preferences.Settings settings)
    {
        try { preferences.Save(settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Notify("Display Brightness could not save settings.");
        }
        ShowCurrent();
    }

    private static bool TryReadStartup()
    {
        try { return Preferences.StartWithWindows; }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private void ToggleStartup()
    {
        try
        {
            Preferences.StartWithWindows = !Preferences.StartWithWindows;
            Log("startup", $"enabled={Preferences.StartWithWindows}");
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Notify("Windows denied the startup setting.");
        }
    }

    private void Notify(string text) => tray.ShowBalloonTip(3500, "Display Brightness", text, ToolTipIcon.Warning);

    private void Log(string operation, string details) =>
        log?.WriteLine($"{DateTimeOffset.Now:O} {operation} {details}");

    private void LogDisplay(string operation, DisplayLevel display)
    {
        if (log is null)
            return;
        var r = display.Target.Bounds;
        Log(operation, JsonSerializer.Serialize(new
        {
            display.Target.Name, display.Target.GdiName, display.Target.IsPrimary, display.Target.HasSingleEndpoint,
            display.Target.Id, display.Target.Connection, X = r.X, Y = r.Y, r.Width, r.Height,
            Backend = display.Backend.ToString(), Percent = display.VisiblePercent, display.Blackout,
            display.AtMinimum
        }));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            topologyPoll.Dispose();
            topologyDebounce.Dispose();
            panelWatcher?.Dispose();
            foreach (var shade in shades.Values)
                shade.Dispose();
            shades.Clear();
            feedback.Dispose();
            tray.Dispose();
            menu.Dispose();
            icon.Dispose();
            keys.Dispose();
            window.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Icon CreateTrayIcon()
    {
        using var image = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(image);
        using var sun = new Pen(Color.FromArgb(255, 201, 79), 2.6f);
        sun.StartCap = sun.EndCap = System.Drawing.Drawing2D.LineCap.Round;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.DrawEllipse(sun, 10, 10, 12, 12);
        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4;
            var x = (float)Math.Cos(angle);
            var y = (float)Math.Sin(angle);
            graphics.DrawLine(sun, 16 + 9.5f * x, 16 + 9.5f * y, 16 + 13.5f * x, 16 + 13.5f * y);
        }
        var handle = image.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { Native.DestroyIcon(handle); }
    }

    private sealed class MessageWindow : NativeWindow, IDisposable
    {
        private readonly Action<int, nint, nint> callback;
        private readonly nint notification;

        public MessageWindow(Action<int, nint, nint> callback)
        {
            this.callback = callback;
            CreateHandle(new CreateParams { Caption = "Display Brightness message window" });
            var filter = new Native.DeviceInterfaceFilter
            {
                Size = (uint)Marshal.SizeOf<Native.DeviceInterfaceFilter>(), Type = 5,
                ClassGuid = new Guid("E6F07B5F-EE97-4A90-B076-33F57BF4EAA7")
            };
            notification = Native.RegisterDeviceNotification(Handle, ref filter, 0);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg is Native.WmInput or Native.WmInputDeviceChange or Native.WmHotkey or
                Native.WmDisplayChange or Native.WmDeviceChange or Native.WmPowerBroadcast)
                callback(message.Msg, message.WParam, message.LParam);
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (notification != 0)
                Native.UnregisterDeviceNotification(notification);
            DestroyHandle();
        }
    }
}
