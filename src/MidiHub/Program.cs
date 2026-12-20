using MidiHub.Core;
using MidiHub.Midi;
using MidiHub.UI;

namespace MidiHub;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Windows lets only one program open a MIDI port, so a second copy would find every device busy.
        // (Same name as before the rename, so an old MIDI Hub and Music Hub can't run together either.)
        using var mutex = new Mutex(initiallyOwned: true, @"Local\MidiHub.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show("Music Hub is already running. Look for its icon in the notification area (next to the clock).",
                "Music Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var configPath = Path.Combine(appData, "Music Hub", "config.json");
        MoveOldSettings(Path.Combine(appData, "MIDI Hub", "config.json"), configPath);
        StartupRegistration.MigrateOldEntry();

        HubConfig config;
        try
        {
            config = HubConfig.Load(configPath);
        }
        catch (Exception ex)
        {
            // Keep the broken file for inspection and start fresh rather than refusing to start.
            try { File.Copy(configPath, configPath + ".broken", overwrite: true); } catch { }
            MessageBox.Show($"Your saved settings could not be read and were reset.\n\n{ex.Message}",
                "Music Hub", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            config = new HubConfig();
        }

        bool minimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        using var engine = new HubEngine(config);
        Application.Run(new MainForm(engine, configPath, minimized));
    }

    /// <summary>The app was called MIDI Hub: carry its settings over the first time Music Hub starts.</summary>
    private static void MoveOldSettings(string oldPath, string newPath)
    {
        try
        {
            if (File.Exists(newPath) || !File.Exists(oldPath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
            File.Copy(oldPath, newPath);
        }
        catch
        {
            // Start with fresh settings rather than not at all.
        }
    }
}
