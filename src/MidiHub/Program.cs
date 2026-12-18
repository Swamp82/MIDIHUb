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
        using var mutex = new Mutex(initiallyOwned: true, @"Local\MidiHub.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show("MIDI Hub is already running. Look for its icon in the notification area (next to the clock).",
                "MIDI Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var configPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MIDI Hub", "config.json");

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
                "MIDI Hub", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            config = new HubConfig();
        }

        bool minimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        using var engine = new HubEngine(config);
        Application.Run(new MainForm(engine, configPath, minimized));
    }
}
