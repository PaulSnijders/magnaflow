using System.Diagnostics;
using System.Text.Json;
using MagnaFlow.MfCockpit.Chat;
using MagnaFlow.MfCockpit.Config;
using MagnaFlow.MfCockpit.Infrastructure;
using MagnaFlow.MfCockpit.Models;
using MagnaFlow.MfCockpit.Prompts;

namespace MagnaFlow.MfCockpit.Api;

/// <summary>
/// The chat API (docs/specs/cockpit/chat.md): POST .../chat spawns the read-only chat agent and
/// streams every raw output line as SSE; GET .../chats and .../chats/{chatId} read the stored
/// history; POST .../chat/command resumes the chat's session with the cockpit's fixed command
/// prompt and writes the reply as a draft command. Every chat is stored by <see cref="ChatStore"/>.
/// </summary>
public static class ChatEndpoints
{
    private static readonly JsonSerializerOptions FrameJson = new(JsonSerializerDefaults.Web);

    public static void MapChatApi(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/projects/{name}/chat", async (string name, ChatRequest request, HttpContext ctx,
            CockpitConfig config, ProjectRegistry registry, IChatRunner runner, ChatStore store) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            if (!config.Chat.Enabled)
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (string.IsNullOrWhiteSpace(request.Message)
                || (!string.IsNullOrEmpty(request.ChatId) && !ChatStore.IsValidId(request.ChatId)))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var stopwatch = Stopwatch.StartNew();
            var chatId = string.IsNullOrEmpty(request.ChatId) ? ChatStore.NewId() : request.ChatId;
            var stored = store.Load(project.Path, chatId);
            var chat = stored
                ?? store.New(chatId, string.IsNullOrWhiteSpace(request.Title) ? request.Message : request.Title);

            // The fields an app's backend may send. Profile and client are fixed by the first
            // message of a chat; every refusal is a 400 that names its reason.
            var profile = string.IsNullOrWhiteSpace(request.Profile) ? null : request.Profile.Trim();
            var client = string.IsNullOrEmpty(request.Client) ? null : request.Client;
            string? refusal = null;
            if (client is not null && !ChatTurn.IsValidClient(client))
                refusal = "client must be 1-40 characters of [a-z0-9-]";
            else if (stored is not null && profile is not null && profile != stored.Profile)
                refusal = stored.Profile is null
                    ? $"this chat was started without a profile; it cannot change to '{profile}'"
                    : $"this chat runs under profile '{stored.Profile}'; it cannot change to '{profile}'";
            else if (stored is null && profile is not null)
                refusal = ChatTurn.ProfileProblem(project.Path, profile);
            if (refusal is not null)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = refusal });
                return;
            }
            if (stored is null)
            {
                chat.Profile = profile;
                chat.Client = client;
            }

            var stream = await StartStreamAsync(ctx, chatId);
            if (ctx.RequestAborted.IsCancellationRequested)
                return; // cancelled before the agent started: nothing to save

            // Stored as the user sent it: the history is the caller's, and only a run without a
            // session gets it.
            chat.Messages.Add(ChatMessage.User(request.Message));
            var result = await ChatTurn.RunWithResumeFallbackAsync(
                runner, project.Path, request.Message, chat,
                text => stream.TryWrite(new { type = "notice", text }),
                stream.LineWriter(),
                ctx.RequestAborted,
                ChatTurn.WithHistory(request.History, request.Message));
            var durationMs = stopwatch.ElapsedMilliseconds;

            if (result.ConfigError is not null)
            {
                // No agent ran: say why, in the conversation and in the stored chat.
                chat.Messages.Add(ChatMessage.Notice(result.ConfigError));
                stream.TryWrite(new { type = "notice", text = result.ConfigError });
            }
            chat.Messages.Add(ChatMessage.Agent(result.FinalText, result.TimedOut, durationMs));
            if (result.SessionId is not null)
                chat.SessionId = result.SessionId;
            store.TrySave(project.Path, chat);

            stream.TryWrite(new
            {
                type = "done", chatId, sessionId = result.SessionId, finalText = result.FinalText,
                timedOut = result.TimedOut, exitCode = result.ExitCode, durationMs,
            });
        });

        app.MapGet("/api/projects/{name}/chats", (string name, CockpitConfig config, ProjectRegistry registry, ChatStore store) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!config.Chat.Enabled)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            return Results.Ok(store.List(project.Path));
        });

        app.MapGet("/api/projects/{name}/chats/{chatId}", (string name, string chatId, CockpitConfig config, ProjectRegistry registry, ChatStore store) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!config.Chat.Enabled)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var chat = store.Load(project.Path, chatId);
            return chat is null ? Results.NotFound() : Results.Ok(chat);
        });

        app.MapPost("/api/projects/{name}/chat/command", async (string name, ChatCommandRequest request, HttpContext ctx,
            CockpitConfig config, ProjectRegistry registry, IChatRunner runner, ChatStore store, DraftWriter writer) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            if (!config.Chat.Enabled)
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (!ChatStore.IsValidId(request.ChatId))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            var chatId = request.ChatId!;
            var chat = store.Load(project.Path, chatId);
            if (chat?.SessionId is null)
            {
                // No stored agent session (also: no stored chat at all) — nothing to write a command from.
                ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                return;
            }

            var stopwatch = Stopwatch.StartNew();
            var stream = await StartStreamAsync(ctx, chatId);
            if (ctx.RequestAborted.IsCancellationRequested)
                return;

            chat.Messages.Add(ChatMessage.User("Make this a command"));
            // No fresh-session fallback here: a fresh session knows nothing to write.
            var result = await runner.RunAsync(
                project.Path, ChatTurn.CommandPrompt, chat.SessionId, chat.Profile,
                stream.LineWriter(),
                ctx.RequestAborted);
            var durationMs = stopwatch.ElapsedMilliseconds;

            chat.Messages.Add(ChatMessage.Agent(result.FinalText, result.TimedOut, durationMs));
            if (result.SessionId is not null)
                chat.SessionId = result.SessionId;

            string? commandId = null;
            string? commandError = null;
            if (result.ConfigError is not null)
                commandError = OneLine(result.ConfigError);
            else if (result.TimedOut)
                commandError = "the agent timed out";
            else if (ctx.RequestAborted.IsCancellationRequested)
                commandError = "cancelled";
            else if (result.FinalText is null)
                commandError = ChatTurn.ResumeFailedCommandError;
            else
            {
                var parsed = ChatTurn.ParseCommand(result.FinalText);
                if (parsed.Error is not null)
                    commandError = parsed.Error;
                else
                {
                    try
                    {
                        // A draft, as New draft writes it (decisions/0024): no wake, the human makes
                        // it ready on the command page.
                        var created = await writer.CreateDraftAsync(project.Path, parsed.Title!, parsed.Body!, group: null, specs: null);
                        commandId = created.Id;
                        chat.Commands.Add(created.Id);
                    }
                    catch (GitException ex)
                    {
                        // CreateDraftAsync only runs git for the commit, after the file is written.
                        commandError = $"written but not committed: {OneLine(ex.Message)}";
                    }
                    catch (Exception ex) when (ex is ArgumentException or IOException)
                    {
                        commandError = OneLine(ex.Message);
                    }
                }
            }
            store.TrySave(project.Path, chat);

            stream.TryWrite(new
            {
                type = "done", chatId, sessionId = result.SessionId, finalText = result.FinalText,
                timedOut = result.TimedOut, exitCode = result.ExitCode, durationMs, commandId, commandError,
            });
        });
    }

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static async Task<SseStream> StartStreamAsync(HttpContext ctx, string chatId)
    {
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        var stream = new SseStream(ctx);
        await stream.WriteAsync(new { type = "start", chatId });
        return stream;
    }

    /// <summary>One SSE response. TryWrite blocks until the frame is flushed — CliWrapProcessRunner
    /// invokes the line callback synchronously, one line at a time, so this is what makes the
    /// stream arrive incrementally — and swallows a write to a browser that went away, so the
    /// chat is still saved after a disconnect.</summary>
    private sealed class SseStream(HttpContext ctx)
    {
        public async Task WriteAsync(object payload)
        {
            var json = JsonSerializer.Serialize(payload, FrameJson);
            await ctx.Response.WriteAsync($"data: {json}\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }

        /// <summary>The callback for one run's raw agent lines: the unchanged `line` frame, then
        /// the readable `text` and `step` frames that line gives (see <see cref="ChatFrames"/>).</summary>
        public Action<string> LineWriter()
        {
            var frames = new ChatFrames();
            return line =>
            {
                TryWrite(new { type = "line", text = line });
                var (text, step) = frames.Read(line);
                if (text is not null)
                    TryWrite(new { type = "text", text });
                if (step is not null)
                    TryWrite(new { type = "step", text = step });
            };
        }

        public void TryWrite(object payload)
        {
            if (ctx.RequestAborted.IsCancellationRequested)
                return;
            try
            {
                WriteAsync(payload).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // The browser disconnected; the run is killed through RequestAborted.
            }
        }
    }
}
