using System.Runtime.InteropServices;
using MagnaFlow.MfRun.Runtime;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MagnaFlow.MfRun.Config;

/// <summary>
/// The project's own .magnaflow/config.yml — same file worker-controller reads, same parsing
/// approach as MagnaFlow.WorkerController.Config.ProjectConfig (ontwerp-v0.1.md "Config"). mf-run
/// only looks at the top-level `run:` key; every other section (build/test/agent/...) is ignored
/// via IgnoreUnmatchedProperties, same technique mf-watch's own separate config file uses. A
/// missing file, or a file with no `run:` block, is not an error — a console app simply has no
/// services (ontwerp-v0.1.md "Config").
/// </summary>
public sealed class RunConfig
{
    public IReadOnlyList<ServiceConfig> Services { get; init; } = [];

    /// <summary>The opt-in stable instance (docs/specs/run/mf-run.md#stable-instance); null when
    /// the project has no `run.stable` block.</summary>
    public StableConfig? Stable { get; init; }

    public static string ConfigPath(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "config.yml");

    public static (RunConfig? Config, string? Error) Load(string projectRoot, bool? isWindows = null)
    {
        var path = ConfigPath(projectRoot);
        if (!File.Exists(path))
            return (new RunConfig(), null);

        ConfigDto dto;
        try
        {
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build();
            dto = deserializer.Deserialize<ConfigDto>(File.ReadAllText(path)) ?? new ConfigDto();
        }
        catch (Exception ex)
        {
            return (null, $"invalid YAML in {path}: {ex.Message}");
        }

        var serviceDtos = dto.Run?.Services ?? [];
        var problems = new List<string>();
        var services = new List<ServiceConfig>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var serviceDto in serviceDtos)
        {
            if (string.IsNullOrWhiteSpace(serviceDto.Name))
            {
                problems.Add("run.services has an entry with no name");
                continue;
            }
            if (string.IsNullOrWhiteSpace(serviceDto.Command))
            {
                problems.Add($"run.services[{serviceDto.Name}] has no command");
                continue;
            }
            if (serviceDto.Name.Trim() == StableConfig.ServiceName)
            {
                problems.Add($"run.services may not use the name '{StableConfig.ServiceName}': it is reserved for run.stable");
                continue;
            }
            if (!seenNames.Add(serviceDto.Name.Trim()))
            {
                problems.Add($"run.services has more than one service named '{serviceDto.Name.Trim()}'");
                continue;
            }

            var keepRunning = false;
            if (!string.IsNullOrWhiteSpace(serviceDto.KeepRunning) && !bool.TryParse(serviceDto.KeepRunning.Trim(), out keepRunning))
            {
                problems.Add($"run.services[{serviceDto.Name.Trim()}].keep_running must be true or false (got '{serviceDto.KeepRunning.Trim()}')");
                continue;
            }

            services.Add(new ServiceConfig(
                Name: serviceDto.Name.Trim(),
                Command: serviceDto.Command.Trim(),
                Args: serviceDto.Args ?? [],
                Workdir: string.IsNullOrWhiteSpace(serviceDto.Workdir) ? null : serviceDto.Workdir.Trim(),
                Url: string.IsNullOrWhiteSpace(serviceDto.Url) ? null : serviceDto.Url.Trim(),
                KeepRunning: keepRunning));
        }

        StableConfig? stable = null;
        var stableDto = dto.Run?.Stable;
        if (stableDto is not null)
        {
            if (string.IsNullOrWhiteSpace(stableDto.Publish))
                problems.Add("run.stable has no publish");
            if (string.IsNullOrWhiteSpace(stableDto.Command))
                problems.Add("run.stable has no command");
            if (stableDto.TimeoutMinutes is <= 0)
                problems.Add("run.stable.timeout_minutes must be at least 1");
            // The hook is a script in the project's own git, so unlike `publish` (which may be a
            // build product) a path that resolves to nothing is a typo: refused here, for every verb.
            string? afterPromote = null;
            if (!string.IsNullOrWhiteSpace(stableDto.AfterPromote))
            {
                afterPromote = stableDto.AfterPromote.Trim();
                var resolved = CommandResolver.Resolve(
                    StableConfig.ResolveUnderProjectRoot(projectRoot, afterPromote),
                    isWindows ?? RuntimeInformation.IsOSPlatform(OSPlatform.Windows));
                if (resolved.Path is null)
                    problems.Add($"run.stable.after_promote not found: tried {string.Join(", ", resolved.Attempted)}");
            }
            if (!string.IsNullOrWhiteSpace(stableDto.Publish) && !string.IsNullOrWhiteSpace(stableDto.Command))
                stable = new StableConfig(
                    Publish: stableDto.Publish.Trim(),
                    Command: stableDto.Command.Trim(),
                    Args: stableDto.Args ?? [],
                    Url: string.IsNullOrWhiteSpace(stableDto.Url) ? null : stableDto.Url.Trim(),
                    Link: string.IsNullOrWhiteSpace(stableDto.Link) ? null : stableDto.Link.Trim(),
                    Timeout: TimeSpan.FromMinutes(stableDto.TimeoutMinutes ?? 15),
                    AfterPromote: afterPromote);
        }

        if (problems.Count > 0)
            return (null, $"{path}: {string.Join("; ", problems)}");

        return (new RunConfig { Services = services, Stable = stable }, null);
    }

    private sealed class ConfigDto
    {
        public RunDto? Run { get; set; }
    }

    private sealed class RunDto
    {
        public List<ServiceDto>? Services { get; set; }
        public StableDto? Stable { get; set; }
    }

    private sealed class StableDto
    {
        public string? Publish { get; set; }
        public string? Command { get; set; }
        public List<string>? Args { get; set; }
        public string? Url { get; set; }
        public string? Link { get; set; }
        public int? TimeoutMinutes { get; set; }
        public string? AfterPromote { get; set; }
    }

    private sealed class ServiceDto
    {
        public string? Name { get; set; }
        public string? Command { get; set; }
        public List<string>? Args { get; set; }
        public string? Workdir { get; set; }
        public string? Url { get; set; }

        /// <summary>Read as text, not bool?: YamlDotNet would reject `maybe` as an anonymous YAML
        /// error, while the validation message has to name the service and the key.</summary>
        public string? KeepRunning { get; set; }
    }
}

/// <summary>KeepRunning takes the service out of "all": the nameless start/stop/restart skip it
/// (docs/specs/run/mf-run.md#keep-running).</summary>
public sealed record ServiceConfig(string Name, string Command, IReadOnlyList<string> Args, string? Workdir, string? Url, bool KeepRunning = false);

/// <summary>`run.stable` (docs/specs/run/mf-run.md#stable-instance). `Publish` resolves against the
/// project root like a service command; `Command` resolves inside the published folder, which is
/// also the process's workdir. `AfterPromote` is the optional hook script, resolved against the
/// project root, that a successful promote runs last.</summary>
public sealed record StableConfig(string Publish, string Command, IReadOnlyList<string> Args, string? Url, string? Link, TimeSpan Timeout, string? AfterPromote = null)
{
    public const string ServiceName = "stable";

    public static string StableDirectory(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "stable");

    public static string ResolveUnderProjectRoot(string projectRoot, string relativeOrAbsolute) =>
        Path.IsPathRooted(relativeOrAbsolute)
            ? relativeOrAbsolute
            : Path.GetFullPath(Path.Combine(projectRoot, relativeOrAbsolute));

    public static string CurrentDirectory(string projectRoot) => Path.Combine(StableDirectory(projectRoot), "current");

    /// <summary>The stable process as an ordinary service, so ServiceManager's start/stop/PID-guard
    /// rules apply unchanged: `.magnaflow/run/stable.{pid,log}`, workdir and command under current/.</summary>
    public ServiceConfig ToService(string projectRoot)
    {
        var current = CurrentDirectory(projectRoot);
        return new ServiceConfig(ServiceName, Path.Combine(current, Command), Args, current, Url);
    }
}
