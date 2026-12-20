using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

public class ModuleTests
{
    [Fact]
    public void Midi_is_on_and_flow8_off_by_default()
    {
        var config = new HubConfig();
        Assert.True(config.IsModuleOn(HubModules.Midi));
        Assert.False(config.IsModuleOn(HubModules.Flow8));
        Assert.False(config.IsModuleOn("unknown"));
    }

    [Fact]
    public void Module_switches_are_saved()
    {
        var config = new HubConfig();
        config.SetModule(HubModules.Midi, false);
        config.SetModule(HubModules.Flow8, true);
        config.ActiveModule = HubModules.Flow8;
        var loaded = HubConfig.FromJson(config.ToJson());
        Assert.False(loaded.IsModuleOn(HubModules.Midi));
        Assert.True(loaded.IsModuleOn(HubModules.Flow8));
        Assert.Equal(HubModules.Flow8, loaded.ActiveModule);
    }

    [Fact]
    public void Existing_flow8_users_keep_the_module_on()
    {
        var loaded = HubConfig.FromJson("{\"flow8Output\":\"FLOW 8\"}");
        Assert.True(loaded.IsModuleOn(HubModules.Flow8));
        Assert.False(HubConfig.FromJson("{}").IsModuleOn(HubModules.Flow8));
        Assert.False(HubConfig.FromJson("{\"flow8Output\":\"FLOW 8\",\"modules\":{\"flow8\":false}}").IsModuleOn(HubModules.Flow8));
    }

    [Fact]
    public void Module_ids_are_unique() =>
        Assert.Equal(HubModules.All.Count, HubModules.All.Select(m => m.Id).Distinct().Count());
}
