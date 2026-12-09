using MagnaFlow.WorkerController.Commands;
using Spectre.Console;

namespace MagnaFlow.WorkerController.Tests;

public class CliTests
{
    [Theory]
    [InlineData("run", "--bogus", "0001-x")]
    [InlineData("run", "0001-x", "extra")]
    [InlineData("run")]
    [InlineData("frobnicate")]
    [InlineData("next", "--force")]
    [InlineData("run-all", "stray")]
    [InlineData("recover")]
    [InlineData("recover", "0001-x", "extra")]
    [InlineData("recover", "0001-x", "--force")]
    [InlineData("action")]
    [InlineData("action", "hello", "--trigger", "cron")]
    [InlineData("action", "hello", "extra")]
    public async Task UsageErrors_ExitTwoWithTheMessageOnStderr(params string[] args)
    {
        var stderr = new StringWriter();

        var exit = await WorkerCli.RunAsync(args, stderr, QuietConsole(new StringWriter()));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.StartsWith("mf-worker: ", stderr.ToString());
        Assert.Contains("usage: mf-worker run <cmd-id>", stderr.ToString());
        Assert.Contains("mf-worker recover <cmd-id> [--project <path>]", stderr.ToString());
    }

    [Theory]
    [InlineData("manual", true)]
    [InlineData("schedule", true)]
    [InlineData("conflict", true)]
    [InlineData("cron", false)]
    public void ActionTrigger_AcceptsManualScheduleAndConflict(string trigger, bool valid)
    {
        var result = new ActionCommand.Settings { Name = "hello", Trigger = trigger }.Validate();

        Assert.Equal(valid, result.Successful);
        if (!valid)
            Assert.Contains("manual, schedule or conflict", result.Message);
    }

    [Fact]
    public async Task Help_ExitsZeroAndDescribesCommandsInLaneTerms()
    {
        var stdout = new StringWriter();

        var exit = await WorkerCli.RunAsync(["--help"], new StringWriter(), QuietConsole(stdout));

        Assert.Equal(ExitCodes.Success, exit);
        var help = stdout.ToString();
        Assert.Contains("first ready command in ID order", help);
        Assert.Contains("recover", help);
        Assert.DoesNotContain("pending task", help);
        Assert.DoesNotContain("folder-name", help);
    }

    private static IAnsiConsole QuietConsole(TextWriter writer) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Ansi = AnsiSupport.No,
        ColorSystem = ColorSystemSupport.NoColors,
        Out = new AnsiConsoleOutput(writer),
    });
}
