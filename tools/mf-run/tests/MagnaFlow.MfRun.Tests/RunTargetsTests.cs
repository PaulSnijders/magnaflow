using MagnaFlow.MfRun.Config;
using MagnaFlow.MfRun.Runtime;

namespace MagnaFlow.MfRun.Tests;

/// <summary>keep_running services are left out of "all" (docs/specs/run/mf-run.md#keep-running).</summary>
public class RunTargetsTests
{
    private static RunConfig WebAndProd() => new()
    {
        Services =
        [
            new ServiceConfig("web", "web.exe", [], null, null),
            new ServiceConfig("prod", "prod.exe", [], null, null, KeepRunning: true),
        ],
    };

    private static int Seed(TempProject project, FakeProcessSpawner spawner, string name)
    {
        var pid = spawner.Start($"{name}.exe", [], project.Root, Path.Combine(project.Root, ".magnaflow", "run", $"{name}.log"));
        PidFile.Write(PidFile.PathFor(project.Root, name), pid, spawner.GetProcess(pid)!.StartTimeUtc);
        return pid;
    }

    [Fact]
    public void NamelessSelectionSkipsKeepRunning()
    {
        var (targets, error) = RunTargets.Select(WebAndProd(), null, "/p");

        Assert.Null(error);
        Assert.Equal(["web"], targets!.Select(t => t.Name));
    }

    [Fact]
    public void NamelessStatusSelectionListsKeepRunningToo()
    {
        var (targets, _) = RunTargets.Select(WebAndProd(), null, "/p", includeKeepRunning: true);

        Assert.Equal(["web", "prod"], targets!.Select(t => t.Name));
    }

    [Fact]
    public void KeepRunningIsSelectableByName()
    {
        var (targets, error) = RunTargets.Select(WebAndProd(), "prod", "/p");

        Assert.Null(error);
        Assert.True(Assert.Single(targets!).KeepRunning);
    }

    [Fact]
    public async Task NamelessStartStopRestartTouchOnlyTheServicesAllCovers()
    {
        using var project = new TempProject();
        var web = project.WriteFile("web.exe", "stub");
        project.WriteFile("prod.exe", "stub");
        var config = new RunConfig
        {
            Services =
            [
                new ServiceConfig("web", web, [], null, null),
                new ServiceConfig("prod", Path.Combine(project.Root, "prod.exe"), [], null, null, KeepRunning: true),
            ],
        };
        var spawner = new FakeProcessSpawner();
        var manager = new ServiceManager(spawner, new FakeClock(), new FakePortProbe(), project.Root, _ => { });
        var prodPid = Seed(project, spawner, "prod");
        spawner.StartCalls.Clear();
        var (all, _) = RunTargets.Select(config, null, project.Root);

        Assert.All(await manager.StartAsync(all!), o => Assert.True(o.Success));
        Assert.All(manager.Stop(all!), o => Assert.True(o.Success));
        Assert.All(await manager.RestartAsync(all!), o => Assert.True(o.Success));

        Assert.All(spawner.StartCalls, c => Assert.Equal(web, c.Executable));
        Assert.DoesNotContain(prodPid, spawner.KillTreeCalls);
        Assert.NotNull(spawner.GetProcess(prodPid));
    }

    [Fact]
    public void StopByNameStopsAKeepRunningService()
    {
        using var project = new TempProject();
        var spawner = new FakeProcessSpawner();
        var manager = new ServiceManager(spawner, new FakeClock(), new FakePortProbe(), project.Root, _ => { });
        var prodPid = Seed(project, spawner, "prod");
        var (targets, _) = RunTargets.Select(WebAndProd(), "prod", project.Root);

        Assert.True(Assert.Single(manager.Stop(targets!)).Success);
        Assert.Equal([prodPid], spawner.KillTreeCalls);
    }

    [Fact]
    public void AllKeepRunningSelectsNothingAndStopSucceeds()
    {
        using var project = new TempProject();
        var config = new RunConfig { Services = [new ServiceConfig("prod", "prod.exe", [], null, null, KeepRunning: true)] };
        var manager = new ServiceManager(new FakeProcessSpawner(), new FakeClock(), new FakePortProbe(), project.Root, _ => { });

        var (targets, error) = RunTargets.Select(config, null, project.Root);

        Assert.Null(error);
        Assert.Empty(targets!);
        Assert.Empty(manager.Stop(targets!));
    }

    [Fact]
    public async Task NamelessStatusExitIgnoresAStoppedKeepRunningService()
    {
        using var project = new TempProject();
        var spawner = new FakeProcessSpawner();
        var manager = new ServiceManager(spawner, new FakeClock(), new FakePortProbe(), project.Root, _ => { });
        Seed(project, spawner, "web");
        var (targets, _) = RunTargets.Select(WebAndProd(), null, project.Root, includeKeepRunning: true);

        var statuses = await manager.StatusAsync(targets!);

        Assert.Equal(2, statuses.Count);
        Assert.Equal(true, statuses.Single(s => s.Name == "prod").KeepRunning);
        Assert.Null(statuses.Single(s => s.Name == "web").KeepRunning);
        Assert.Equal(0, RunTargets.StatusExitCode(statuses, named: false));
    }

    [Fact]
    public async Task StatusByNameExitsOneWhenTheKeepRunningServiceIsDown()
    {
        using var project = new TempProject();
        var manager = new ServiceManager(new FakeProcessSpawner(), new FakeClock(), new FakePortProbe(), project.Root, _ => { });
        var (targets, _) = RunTargets.Select(WebAndProd(), "prod", project.Root);

        var statuses = await manager.StatusAsync(targets!);

        Assert.Equal(1, RunTargets.StatusExitCode(statuses, named: true));
    }
}
