using System.IO;
using MacroMaster.Core.Models;
using MacroMaster.Core.Parsers;
using Xunit;
using static MacroMaster.Tests.EngineHarness;

namespace MacroMaster.Tests;

/// <summary>Saving when another program has the file open, and macros whose steps fail.</summary>
public class SaveAndErrorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mm-save-").FullName;
    private string ProfilesFile => Path.Combine(_dir, "profiles.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static List<MacroProfile> Profiles(string name) => new() { new MacroProfile { Name = name } };

    [Fact]
    public void A_save_waits_for_a_file_that_another_program_has_open_for_a_moment()
    {
        // A virus scanner / OneDrive reading the file used to make the save throw (a crash dialog)
        MacroJsonSerializer.SaveProfiles(Profiles("old"), ProfilesFile);
        var locked = new FileStream(ProfilesFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var unlock = Task.Delay(150).ContinueWith(_ => locked.Dispose());

        MacroJsonSerializer.SaveProfiles(Profiles("new"), ProfilesFile);

        unlock.Wait();
        Assert.Equal("new", MacroJsonSerializer.LoadProfiles(ProfilesFile).Profiles!.Single().Name);
    }

    [Fact]
    public void A_file_that_stays_locked_is_reported_to_the_caller_and_left_intact()
    {
        MacroJsonSerializer.SaveProfiles(Profiles("old"), ProfilesFile);
        using (new FileStream(ProfilesFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => MacroJsonSerializer.SaveProfiles(Profiles("new"), ProfilesFile));
        }
        Assert.Equal("old", MacroJsonSerializer.LoadProfiles(ProfilesFile).Profiles!.Single().Name);
    }

    [Fact]
    public void Loading_waits_for_a_file_another_program_has_open_for_a_moment()
    {
        // Counted as broken: the older backup was loaded, and the next save replaced the newer file with it
        MacroJsonSerializer.SaveProfiles(Profiles("older"), ProfilesFile);
        MacroJsonSerializer.SaveProfiles(Profiles("newest"), ProfilesFile);
        var locked = new FileStream(ProfilesFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var unlock = Task.Delay(250).ContinueWith(_ => locked.Dispose());

        var load = MacroJsonSerializer.LoadProfiles(ProfilesFile);

        unlock.Wait();
        Assert.Equal("newest", load.Profiles!.Single().Name);
        Assert.Equal(MacroJsonSerializer.ProfileProblem.None, load.Problem);
    }

    [Fact]
    public void A_file_that_stays_locked_is_left_alone_and_kept_before_the_next_save()
    {
        MacroJsonSerializer.SaveProfiles(Profiles("older"), ProfilesFile);
        MacroJsonSerializer.SaveProfiles(Profiles("newest"), ProfilesFile);
        using (new FileStream(ProfilesFile, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            var load = MacroJsonSerializer.LoadProfiles(ProfilesFile, waitForLockMs: 200);
            Assert.Equal("older", load.Profiles!.Single().Name);
            Assert.Equal(MacroJsonSerializer.ProfileProblem.Locked, load.Problem);
            Assert.ThrowsAny<IOException>(() => MacroJsonSerializer.KeepCopy(ProfilesFile)); // no save yet either
        }
        Assert.True(File.Exists(ProfilesFile)); // not moved away as "broken"

        MacroJsonSerializer.KeepCopy(ProfilesFile);
        MacroJsonSerializer.SaveProfiles(Profiles("changed"), ProfilesFile);
        string kept = Assert.Single(Directory.GetFiles(_dir, "profiles.not-loaded-*.json"));
        Assert.Equal("newest", MacroJsonSerializer.LoadProfiles(kept).Profiles!.Single().Name);
    }

    [Fact]
    public void A_missing_file_is_restored_from_its_backup()
    {
        MacroJsonSerializer.SaveProfiles(Profiles("a"), ProfilesFile);
        MacroJsonSerializer.SaveProfiles(Profiles("b"), ProfilesFile);
        File.Delete(ProfilesFile);

        var load = MacroJsonSerializer.LoadProfiles(ProfilesFile);
        Assert.Equal("a", load.Profiles!.Single().Name);
        Assert.Equal(MacroJsonSerializer.ProfileProblem.Missing, load.Problem);

        File.Delete(ProfilesFile + ".bak");
        load = MacroJsonSerializer.LoadProfiles(ProfilesFile); // a new user
        Assert.Null(load.Profiles);
        Assert.Equal(MacroJsonSerializer.ProfileProblem.None, load.Problem);
    }

    [Fact]
    public void A_broken_file_is_moved_aside_and_the_backup_loaded()
    {
        MacroJsonSerializer.SaveProfiles(Profiles("a"), ProfilesFile);
        MacroJsonSerializer.SaveProfiles(Profiles("b"), ProfilesFile);
        File.WriteAllText(ProfilesFile, "[ { \"Name\": ");

        var load = MacroJsonSerializer.LoadProfiles(ProfilesFile);
        Assert.Equal("a", load.Profiles!.Single().Name);
        Assert.Equal(MacroJsonSerializer.ProfileProblem.Broken, load.Problem);
        Assert.True(File.Exists(load.BrokenFileBackup));
    }

    [Fact]
    public void Lists_a_file_leaves_out_are_filled_in()
    {
        // "ChordKeys": null threw on every key press
        const string macro = """{"Name":null,"Actions":[null,{"Type":2,"Key":null}],"Trigger":{"PrimaryKey":"l","ChordKeys":null},"ProcessFilter":null,"ArmingKey":null}""";
        const string profile = """[null,{"Name":"x","TargetProcesses":null,"Macros":[null,""" + macro + """]}]""";

        File.WriteAllText(ProfilesFile, profile);
        var loaded = MacroJsonSerializer.LoadProfiles(ProfilesFile).Profiles!;
        File.WriteAllText(ProfilesFile, profile.Replace("[null,{\"Name\":\"x\"", "[{\"Name\":\"x\""));
        var imported = MacroJsonSerializer.ImportProfiles(ProfilesFile);
        File.WriteAllText(ProfilesFile, "[" + macro + "]");
        var macros = MacroJsonSerializer.ImportMacros(ProfilesFile);
        macros[0].IsEnabled = true;

        foreach (var profiles in new[] { loaded, imported, new() { Profile("P", Array.Empty<string>(), macros[0]) } })
        {
            using var h = new EngineHarness(profiles.ToArray());
            Assert.Single(profiles.Single().Macros.Single().Actions);
            Assert.True(h.Tap(L));
        }
    }

    [Fact]
    public void A_step_that_fails_ends_the_run_says_so_and_lets_go_of_what_it_held()
    {
        var m = Macro("Broken", "l", actions: new[]
        {
            new MacroAction { Type = ActionType.MouseDown, MouseButton = MouseButtonType.Right },
            Type("x")
        });
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), m));
        bool fail = true;
        h.Sim.BeforeSend = what => { if (fail && what.StartsWith("mouse down")) { fail = false; throw new InvalidOperationException("driver said no"); } };

        h.Tap(L);

        Assert.True(WaitFor(() => h.Hud.Contains("Broken | Stopped on an error (see errors.log)")));
        Assert.Equal(0, h.Sim.Count("char x"));

        // Not stuck as "still playing": the hotkey works again
        h.Tap(L);
        Assert.True(WaitFor(() => h.Sim.Count("char x") == 1));
        Assert.True(WaitFor(() => h.Sim.Count("mouse up Right") == 1)); // and lets go once it ends
    }

    [Fact]
    public void Odd_but_possible_step_values_do_not_end_the_run_with_an_error()
    {
        // A "give or take" as large as the field allows overflowed; a media step without a command
        // (null in a hand-edited or imported file) threw
        var m = Macro("Odd", "l", actions: new[]
        {
            new MacroAction { Type = ActionType.Media, MediaCommand = null! },
            new MacroAction { Type = ActionType.Delay, DelayMs = 1, RandomJitterMs = int.MaxValue },
            Type("x")
        });
        using var h = new EngineHarness(Profile("P", Array.Empty<string>(), m));

        h.Tap(L);
        Thread.Sleep(200);
        h.Tap(F12); // the wait may come out long: cut it short

        Assert.DoesNotContain(h.Hud, s => s.Contains("Stopped on an error"));
    }
}
