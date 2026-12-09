using System.ComponentModel;
using MagnaFlow.WorkerController.Agents;
using MagnaFlow.WorkerController.Execution;
using MagnaFlow.WorkerController.Infrastructure;
using Spectre.Console.Cli;

namespace MagnaFlow.WorkerController.Commands;

[Description("Set an interrupted run back: a command left running by a worker that is gone.")]
public sealed class RecoverCommand : AsyncCommand<RecoverCommand.Settings>
{
    public sealed class Settings : ProjectSettings
    {
        [CommandArgument(0, "<cmd-id>")]
        [Description("Command ID, e.g. 0001-add-export-button.")]
        public string CmdId { get; set; } = string.Empty;
    }

    protected override Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken) =>
        CommandInfrastructure.GuardEnvironmentAsync(async () =>
        {
            var root = settings.ResolveRoot();
            var (config, exit) = CommandInfrastructure.LoadConfigOrFail(root);
            if (config is null) return exit;

            // Plain stdout lines, not the console's markup: mf-watch and the cockpit read the
            // `refused:` line and the outcome line as they are, and a console wraps long lines.
            var processes = new CliWrapProcessRunner();
            var runner = new TaskRunner(config, new GitClient(processes, root), new ClaudeCodeRunner(processes, config),
                processes, root, Console.Out.WriteLine, CommandInfrastructure.Error);
            return await runner.RecoverAsync(settings.CmdId);
        });
}
