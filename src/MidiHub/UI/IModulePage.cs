namespace MidiHub.UI;

/// <summary>A module's page that does work while its module is switched on (holds ports, runs timers…).</summary>
internal interface IModulePage
{
    /// <summary>The module was switched on or off.</summary>
    void SetActive(bool active);

    /// <summary>MIDI devices were added or removed.</summary>
    void DevicesChanged();
}
