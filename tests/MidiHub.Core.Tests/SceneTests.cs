using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

public class SceneTests
{
    private static Route Wire(string input, string output, int transpose = 0) =>
        new() { Input = input, Output = output, Transpose = transpose };

    [Fact]
    public void Capture_copies_the_wires_with_their_ids()
    {
        var routes = new List<Route> { Wire("Casio", "SMK-37"), Wire("SMK-37", "FM-1") };
        var scene = Scenes.Capture("Song A", routes);
        Assert.Equal("Song A", scene.Name);
        Assert.Equal(routes.Select(r => r.Id), scene.Routes.Select(r => r.Id));
        Assert.NotSame(routes[0], scene.Routes[0]);

        routes[0].Transpose = 12; // editing the live wire doesn't change the saved scene
        Assert.Equal(0, scene.Routes[0].Transpose);
        Assert.False(Scenes.Matches(scene, routes));
    }

    [Fact]
    public void Unchanged_wires_keep_the_live_route_so_notes_carry_on()
    {
        var same = Wire("Casio", "SMK-37");
        var changed = Wire("SMK-37", "FM-1");
        var live = new List<Route> { same, changed };
        var scene = Scenes.Capture("B", live);
        changed.Transpose = 7;

        var result = Scenes.RoutesFor(scene, live);
        Assert.Same(same, result[0]);
        Assert.NotSame(changed, result[1]);
        Assert.Equal(0, result[1].Transpose);
        Assert.NotSame(scene.Routes[1], result[1]); // later edits must not change the scene
        Assert.True(Scenes.Matches(scene, result));
    }

    [Fact]
    public void Scene_with_no_wires_clears_the_board()
    {
        var empty = Scenes.Capture("Silence", Array.Empty<Route>());
        Assert.Empty(Scenes.RoutesFor(empty, new List<Route> { Wire("A", "B") }));
        Assert.True(Scenes.Matches(empty, new List<Route>()));
        Assert.False(Scenes.Matches(empty, new List<Route> { Wire("A", "B") }));
    }

    [Fact]
    public void Step_wraps_round_and_starts_at_the_ends()
    {
        var settings = new SceneSettings();
        Assert.Null(Scenes.Step(settings, 1));
        settings.List.AddRange(new[] { new Scene { Name = "1" }, new Scene { Name = "2" }, new Scene { Name = "3" } });
        Assert.Equal("1", Scenes.Step(settings, 1)!.Name);
        Assert.Equal("3", Scenes.Step(settings, -1)!.Name);
        settings.Current = settings.List[2].Id;
        Assert.Equal("1", Scenes.Step(settings, 1)!.Name);
        Assert.Equal("2", Scenes.Step(settings, -1)!.Name);
    }

    [Fact]
    public void Next_name_skips_used_names()
    {
        var settings = new SceneSettings();
        Assert.Equal("Scene 1", Scenes.NextName(settings));
        settings.List.Add(new Scene { Name = "Scene 2" });
        Assert.Equal("Scene 3", Scenes.NextName(settings));
    }

    [Fact]
    public void Scenes_are_saved_and_bad_values_are_dropped()
    {
        var config = new HubConfig();
        var scene = Scenes.Capture("Live", new[] { Wire("Casio", "FM-1", 5) });
        scene.Flow8Snapshot = 3;
        scene.Rc5Memory = 12;
        scene.Trigger = "SMK-37|C0|4";
        config.Scenes.List.Add(scene);
        config.Scenes.Current = scene.Id;
        config.Scenes.NextTrigger = "Pedal|B0|64";

        var back = HubConfig.FromJson(config.ToJson()).Scenes;
        var s = Assert.Single(back.List);
        Assert.Equal(scene.Id, back.Current);
        Assert.Equal(3, s.Flow8Snapshot);
        Assert.Equal(12, s.Rc5Memory);
        Assert.Equal("SMK-37|C0|4", s.Trigger);
        Assert.Equal(5, Assert.Single(s.Routes).Transpose);
        Assert.Equal("Pedal|B0|64", back.NextTrigger);

        var id = Guid.NewGuid();
        var bad = HubConfig.FromJson($$$"""
            {"scenes":{"current":"{{{Guid.NewGuid()}}}","list":[
              {"id":"{{{id}}}","name":"A","flow8Snapshot":20,"rc5Memory":0},
              {"id":"{{{id}}}","name":"B"}]}}
            """).Scenes;
        Assert.Null(bad.Current);
        Assert.Null(bad.List[0].Flow8Snapshot);
        Assert.Null(bad.List[0].Rc5Memory);
        Assert.NotEqual(bad.List[0].Id, bad.List[1].Id);
        Assert.Empty(HubConfig.FromJson("{}").Scenes.List);
        Assert.False(new HubConfig().IsModuleOn(HubModules.Scenes));
    }
}
