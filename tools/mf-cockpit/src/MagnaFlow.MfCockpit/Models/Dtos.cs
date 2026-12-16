using System.Text.Json.Serialization;
using MagnaFlow.MfCockpit.Infrastructure;
using MagnaFlow.MfCockpit.Prompts;

namespace MagnaFlow.MfCockpit.Models;

/// <summary>The fast half (no git subprocesses — file I/O only): counts/attention/watcher, what
/// matters most for "who needs attention?" at a glance. Git info is a separate, slower request
/// (ProjectGitInfoDto) so a project with an expensive git status never blocks this one.</summary>
public sealed record ProjectSummaryDto(
    string Name,
    string Path,
    bool Exists,
    CommandCounts Counts,
    IReadOnlyList<AttentionItem> Attention,
    bool WatcherAlive,
    LatestCommand? Latest,
    LatestCommand? Running,
    string? Indicator);

/// <summary>GET /api/overview (docs/prompts/0010): the one request every project-scoped page makes
/// for its shared chrome — chat gating, the switcher's project names, and this project's summary,
/// in place of three separate calls. Projects is names only; Project is null when no ?project= was
/// given or the name is unknown, since the nav must still render.</summary>
public sealed record OverviewDto(bool ChatEnabled, IReadOnlyList<string> Projects, ProjectSummaryDto? Project);

/// <summary>The highest-id lane command (ontwerp-v0.5.md item 6): index.html's "Latest" column and
/// the item-2 top bar's "latest command when idle" text both render this, so the two never
/// disagree. Null when the lane is empty. Status is "malformed" for an unparseable cmd file.</summary>
public sealed record LatestCommand(string Id, string Title, string Status);

/// <summary>The slow half: branch/dirty/commits/default-commit-message, all of which cost at
/// least one `git` subprocess spawn and can be seconds-to-minutes on a repo with a large
/// untracked tree. Fetched separately from ProjectSummaryDto so the fast data can render first.</summary>
public sealed record ProjectGitInfoDto(
    bool Available,
    string? Branch,
    bool Dirty,
    IReadOnlyList<GitCommit> Commits,
    string? DefaultCommitMessage,
    int? Ahead = null,
    int? Behind = null);

public sealed record CommandSummaryDto(
    string Id,
    string Title,
    string Status,
    int Attempts,
    int? MaxAttempts,
    string? Branch,
    string? Group,
    bool HasPln,
    bool HasQa,
    bool HasRst,
    bool Malformed,
    string? Error,
    string BaseNumber,
    bool IsFollowUp,
    // The rst's one-line frontmatter summary (docs/decisions/0015-rst-summary-line.md); null when
    // there is no report yet or it predates the convention — the lane then renders nothing.
    string? Summary,
    // First claude.log header to last evidence write (to now while running, unless the run is
    // interrupted); null when unknown.
    int? DurationSeconds,
    // Only for a `running` command: "live", "interrupted" or "unclaimed" (RunHolder). Else null.
    string? RunState = null);

/// <summary>The command page's run line (docs/specs/cockpit/command.md#run-line), only for a
/// `running` command. State is "live", "interrupted" or "unclaimed"; the rest comes from
/// state.yml and the logs and is empty for an unclaimed run. LastOutput is the latest write of
/// the three logs. LastStep is set only for a live run in the phases `plan` and `agent`. Now is
/// the server's clock, so the page's ticking times do not depend on the browser's.</summary>
public sealed record RunLineDto(
    string State,
    int? Pid,
    string? Phase,
    int Attempt,
    int MaxAttempts,
    DateTimeOffset? PhaseSince,
    DateTimeOffset? LastOutput,
    string? LastStep,
    DateTimeOffset Now);

/// <summary>POST .../commands/{id}/recover: what `mf-worker recover` said. DirtyTree marks the
/// one refusal the page links to the changes page for.</summary>
public sealed record RecoverResponse(int ExitCode, string Output, bool TimedOut, bool DirtyTree);

public sealed record LaneFileDto(bool Exists, string? Content);

public sealed record LogTailDto(IReadOnlyList<string> Lines, bool Truncated, bool Exists);

public sealed record CommandDetailDto(
    string Id,
    string Title,
    string Status,
    int Attempts,
    int? MaxAttempts,
    string? Branch,
    string? Base,
    string? Group,
    IReadOnlyList<string> Specs,
    string? Created,
    bool Malformed,
    string? Error,
    LaneFileDto Cmd,
    LaneFileDto Pln,
    LaneFileDto Qa,
    LaneFileDto Rst,
    LogTailDto ClaudeLog,
    LogTailDto BuildLog,
    LogTailDto TestLog,
    string? SessionId,
    // Rendered above the report body; see CommandSummaryDto.Summary.
    string? Summary,
    // Null unless the command is `running`.
    RunLineDto? Run = null);

public sealed record WatchDto(LogTailDto Log, bool LockPresent, bool Running);

public sealed record WatchActionResponseDto(bool Success, string? Error);

public sealed record CreateDraftRequest(string Title, string? Body, string? Group, IReadOnlyList<string>? Specs);

public sealed record CreateDraftResponse(string Id, string Path);

/// <summary>POST /api/projects/{name}/chat (docs/specs/cockpit/chat.md "Stream contract"). Profile,
/// History and Client are for an app's backend that calls the API itself; chat.html sends none.</summary>
public sealed record ChatRequest(string Message, string? ChatId, string? Title,
    string? Profile = null, List<ChatHistoryEntry>? History = null, string? Client = null);

/// <summary>One earlier message the caller hands over: role `user` or `agent`.</summary>
public sealed record ChatHistoryEntry(string? Role, string? Text);

public sealed record ChatCommandRequest(string? ChatId);

public sealed record FollowUpRequest(string Feedback, string? Slug);

public sealed record FollowUpResponse(string Id, string Path, bool ResumeSet, string? Warning);

public sealed record CockpitConfigDto(bool ChatEnabled, string ConfigPath, string RunCommand, string ChatCommand, string WorkerCommand);

/// <summary>ConfirmRunning answers the question Commit all asks while a command runs
/// (docs/specs/cockpit/project.md#git): without it the endpoint answers 409 in that state.</summary>
public sealed record CommitAllRequest(string Message, bool ConfirmRunning = false);

/// <summary>GET /api/projects/{name}/git/changes. Files is capped; Total, Added and Deleted are
/// over all changed files.</summary>
public sealed record GitChangesResponse(bool Available, string? Branch, int Total, int Added, int Deleted,
    IReadOnlyList<GitChangedFile> Files, string? DefaultCommitMessage, string? Error = null);

/// <summary>One file's diff for the changes page. Note explains a file that is shown without
/// lines (binary, too large, not a regular file); Error is git's own failure for this one path.</summary>
public sealed record GitDiffResponse(IReadOnlyList<GitDiffLine> Lines, int Total, bool Truncated,
    string? Note = null, string? Error = null);

/// <summary>GET /api/projects/{name}/git/commits/{sha}.</summary>
public sealed record GitCommitResponse(string Hash, IReadOnlyList<string> Parents, string Author, string Date,
    string Subject, string Body, int Total, int Added, int Deleted, IReadOnlyList<GitChangedFile> Files);

/// <summary>Push is null when nothing was committed or the repo has no remote; otherwise it is the
/// `git push` that followed the commit, rendered inline (same shape as a pull).</summary>
public sealed record CommitAllResponse(bool Committed, GitPullResponse? Push = null);

/// <summary>POST /api/projects/{name}/git/pull — write #8 (ontwerp-v0.5.md item 7). Success is
/// ExitCode==0 &amp;&amp; !TimedOut; Output is git's merged stdout+stderr, rendered inline whether the
/// pull succeeded, fast-forwarded nothing, or was refused by git itself.</summary>
public sealed record GitPullResponse(bool Success, int ExitCode, string Output, bool TimedOut);

/// <summary>POST /api/projects/{name}/git/sync (docs/prompts/0025): the `git pull --rebase` in the
/// GitPullResponse shape, the conflicting files when the rebase stopped (and was aborted), and the
/// `git push` that followed a successful pull (null when it failed, or with no remote).</summary>
public sealed record GitSyncResponse(bool Success, int ExitCode, string Output, bool TimedOut,
    IReadOnlyList<string> Conflicts, GitPullResponse? Push);

/// <summary>GET /api/projects/{name}/git/branches — write #10 (docs/prompts/0014). Current is the
/// branch the working copy is on; Branches is what the dropdown offers and, for the checkout below,
/// the whitelist. FetchError is non-null only for ?fetch=true that failed (an offline worker, a
/// credentials prompt): the local list that follows is still perfectly usable, so this is rendered
/// beside it rather than raised as a request failure.</summary>
public sealed record GitBranchesResponse(string? Current, IReadOnlyList<GitBranch> Branches, string? FetchError);

public sealed record GitCheckoutRequest(string Branch);

/// <summary>POST /api/projects/{name}/git/checkout — write #10. Same shape as GitPullResponse (git's
/// own exit code and merged output, rendered inline whether the switch worked or git refused it),
/// plus the branch that was asked for, so a result line can name it without the page guessing.</summary>
public sealed record GitCheckoutResponse(bool Success, int ExitCode, string Output, bool TimedOut, string Branch);

/// <summary>Reason/PortListening mirror mf-run's own additive `status --json` fields (mf-run's
/// README "Status semantics"): Reason explains why Running is false (no-pid-file, process-gone,
/// starttime-mismatch); PortListening is an independent TCP-connect signal, null when the service
/// has no url to probe. Stable and the fields after it are set only on the stable instance's entry
/// (mf-run's `status --json`, docs/specs/run/mf-run.md#stable-instance), and omitted when null so
/// a project without `run.stable` gets the response it always got.</summary>
public sealed record RunServiceStatusDto(
    string Name, bool Running, int? Pid, string? Url, string? Reason = null, bool? PortListening = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Stable = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? State = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sha = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Dirty = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? At = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Message = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Link = null);

/// <summary>Configured=false means the project has no `run:` block at all (ontwerp-v0.3.md "API") —
/// the cockpit never shells out to mf-run for such a project. Error is set when mf-run itself could
/// not be reached or its status --json output didn't parse (a spawn failure, a stale mf-run binary
/// without --json support, ...); Services is empty in that case. Stable is mf-run's stable-instance
/// entry, split off the services; null when the project has no `run.stable`. Head is the checked-out
/// HEAD sha the stable row's Behind compares with, read only when there is a Stable entry and never
/// cached; null when there is none or the read failed (docs/specs/cockpit/project.md#run).</summary>
public sealed record RunStatusDto(bool Configured, IReadOnlyList<RunServiceStatusDto> Services, string? Error = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RunServiceStatusDto? Stable = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Head = null);

public sealed record RunActionResponseDto(bool Success, int ExitCode, string Output, bool TimedOut);

public sealed record ProjectConfigSummaryDto(
    IReadOnlyList<string> BuildCommands,
    IReadOnlyList<string> TestCommands,
    int MaxAttempts,
    IReadOnlyList<string> RunServices);

public sealed record ProjectConfigDto(string Content, string Hash, ProjectConfigSummaryDto Summary);

public sealed record ProjectConfigSaveRequest(string Content, string BaseHash);

public sealed record ProjectConfigSaveResponse(string Hash, IReadOnlyList<string> Warnings);

/// <summary>The per-project scratchpad (ontwerp-v0.5.md item 8): plain notes kept outside git.
/// SavedAt is null when the note has never been written.</summary>
public sealed record ScratchpadDto(string Content, string Hash, string? SavedAt);

public sealed record ScratchpadSaveRequest(string Content, string BaseHash);

public sealed record ScratchpadSaveResponse(string Hash, string SavedAt);

/// <summary>GET /api/new-project (ontwerp-v0.4.md "The dialog"): names only — template definitions
/// (command/args/source) never leave the server.</summary>
public sealed record NewProjectInfoDto(string? Root, IReadOnlyList<string> Templates, bool SpecKit, string Separator);

/// <summary>GET /api/browse (docs/specs/cockpit/index.md "Browse"): one folder's subfolders on the
/// cockpit's machine — directory names only, never files. Parent is null at a root.</summary>
public sealed record BrowseListingDto(string Path, string? Parent, IReadOnlyList<string> Roots, IReadOnlyList<BrowseDirDto> Dirs);

public sealed record BrowseDirDto(string Name, string Path, bool Git);

/// <summary>POST /api/projects — write #6 (ontwerp-v0.4.md "Creating a project"). Mode is "new" or
/// "existing"; Path is used by "existing" only, Template by "new" only.</summary>
public sealed record CreateProjectRequest(string Mode, string Name, string? Path, string? Template);

public sealed record CreateProjectResponse(string Name, string Path, IReadOnlyList<string> Warnings, string? SeededDraftId);

/// <summary>GET /api/projects/{name}/actions (docs/specs/cockpit/project.md#actions). Exists false
/// hides the card; Error is set instead of Actions when actions.yml does not parse; Ignored is
/// `git check-ignore` on the file (it would never travel).</summary>
public sealed record ActionsDto(bool Exists, string? Error, bool Ignored, IReadOnlyList<ActionDto> Actions);

public sealed record ActionDto(string Name, string? Description, string Kind, string Schedule, ActionLastDto? Last, bool Pending, string? Error = null);

public sealed record ActionLastDto(string? RunAt, string? Trigger, string? Result, int? DurationSeconds, string? RefusedAt, string? Refused,
    string? SkippedAt, string? Skipped);

/// <summary>One file in the scratchpad file drop (docs/specs/cockpit/scratchpad.md#files).</summary>
public sealed record ScratchpadFileDto(string Name, long Size, string UploadedAt);

/// <summary>GET /api/projects/{name}/release (docs/specs/concepts/release.md#endpoint). The field
/// names are a contract a project's own app reads. A project without `release:` gets only
/// `{ "configured": false }`, not this shape.</summary>
public sealed record ReleaseDto(bool Configured, string? Error, bool Watcher, bool Busy,
    IReadOnlyList<ReleaseEnvironmentDto> Environments, IReadOnlyList<ReleaseStepDto> Steps);

public sealed record ReleaseEnvironmentDto(string? Name, string? Label, string? Url, string? Link, string? Error, ReleaseHealthDto? Health);

public sealed record ReleaseHealthDto(bool Reachable, int? Status, string? Reason, System.Text.Json.JsonElement? Body);

public sealed record ReleaseStepDto(string? Action, string? Label, string? From, string? To, string Confirm, string? Error,
    bool Pending, ReleaseLastDto? Last, string? LastLine);

public sealed record ReleaseLastDto(string? RunAt, string? Trigger, string? Result, int? DurationSeconds);

/// <summary>GET /api/kit (docs/specs/cockpit/index.md#kit). Only projects with a kit stamp or a
/// `kit-update` action are listed; Watcher is the lock file's presence (file I/O only).</summary>
public sealed record KitDto(string? Latest, IReadOnlyList<KitProjectDto> Projects);

public sealed record KitProjectDto(string Name, string? Version, bool Behind, bool Action, bool Watcher, bool Pending, KitLastDto? Last);

/// <summary>`run_at` is the spec's field name, kept as written there.</summary>
public sealed record KitLastDto([property: JsonPropertyName("run_at")] string RunAt, string? Result);

/// <summary>POST /api/kit/update: never a 409 as a whole.</summary>
public sealed record KitUpdateDto(IReadOnlyList<string> Requested, IReadOnlyList<KitSkippedDto> Skipped);

public sealed record KitSkippedDto(string Name, string Reason);
