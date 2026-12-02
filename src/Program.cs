using System.Text.Json;
using Microsoft.Win32;

namespace DisplayBrightness;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\Yige.DisplayBrightness", out bool firstInstance);
        if (!firstInstance)
            return;

        using var diagnostics = args is ["--diagnostics", var path] ? OpenDiagnostics(path) : null;
        ApplicationConfiguration.Initialize();
        if (!Environment.UserInteractive)
        {
            diagnostics?.WriteLine("Requires an interactive Windows desktop.");
            return;
        }

        using var app = new BrightnessApp(diagnostics);
        Application.Run(app);
    }

    private static StreamWriter? OpenDiagnostics(string path)
    {
        try { return new StreamWriter(path, append: true) { AutoFlush = true }; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

internal sealed class Preferences
{
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "DisplayBrightness";
    private readonly string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Display Brightness", "settings.json");

    public sealed record Settings(string? PreferredDisplay = null, bool NativeKeys = true);
    public Settings Current { get; private set; } = new();

    public Preferences()
    {
        try { Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public void Save(Settings settings)
    {
        Current = settings;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(settings));
        File.Move(path + ".new", path, overwrite: true);
    }

    private static string StartupCommand => $"\"{Environment.ProcessPath}\"";

    public static bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunPath);
            return string.Equals(key?.GetValue(RunName) as string, StartupCommand,
                StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunPath);
            if (value)
                key.SetValue(RunName, StartupCommand);
            else
                key.DeleteValue(RunName, throwOnMissingValue: false);
        }
    }
}
