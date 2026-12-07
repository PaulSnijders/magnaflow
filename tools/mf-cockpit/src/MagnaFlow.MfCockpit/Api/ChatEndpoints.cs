using System.Diagnostics;
using System.Text.Json;
using MagnaFlow.MfCockpit.Chat;
using MagnaFlow.MfCockpit.Config;
using MagnaFlow.MfCockpit.Infrastructure;
using MagnaFlow.MfCockpit.Models;
using MagnaFlow.MfCockpit.Prompts;
using MagnaFlow.MfCockpit.Watch;

namespace MagnaFlow.MfCockpit.Api;

/// <summary>
/// The chat API (docs/specs/cockpit/chat.md): POST .../chat spawns the read-only chat agent and
/// streams every raw output line as SSE; GET .../chats and .../chats/{chatId} read the stored
/// history; POST .../chat/build resumes the chat's session with the cockpit's fixed build prompt
/// and writes the reply as a ready command. Every chat is stored by <see cref="ChatStore"/>.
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
            var chat = store.Load(project.Path, chatId)
                ?? store.New(chatId, string.IsNullOrWhiteSpace(request.Title) ? request.Message : request.Title);

            var stream = await StartStreamAsync(ctx, chatId);
            if (ctx.RequestAborted.IsCancellationRequested)
                return; // cancelled before the agent started: nothing to save

            chat.Messages.Add(ChatMessage.User(request.Message));
            var result = await ChatTurn.RunWithResumeFallbackAsync(
                runner, project.Path, request.Message, chat,
                text => stream.TryWrite(new { type = "notice", text }),
                text => stream.TryWrite(new { type = "line", text }),
                ctx.RequestAborted);
            var durationMs = stopwatch.ElapsedMilliseconds;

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

        app.MapPost("/api/projects/{name}/chat/build", async (string name, ChatBuildRequest request, HttpContext ctx,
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
                // No stored agent session (also: no stored chat at all) — nothing to build from.
                ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                return;
            }

            var stopwatch = Stopwatch.StartNew();
            var stream = await StartStreamAsync(ctx, chatId);
            if (ctx.RequestAborted.IsCancellationRequested)
                return;

            chat.Messages.Add(ChatMessage.User("Build this"));
            // No fresh-session fallback here: a fresh session knows nothing to build.
            var result = await runner.RunAsync(
                project.Path, ChatTurn.BuildPrompt, chat.SessionId,
                text => stream.TryWrite(new { type = "line", text }),
                ctx.RequestAborted);
            var durationMs = stopwatch.ElapsedMilliseconds;

            chat.Messages.Add(ChatMessage.Agent(result.FinalText, result.TimedOut, durationMs));
            if (result.SessionId is not null)
                chat.SessionId = result.SessionId;

            string? commandId = null;
            string? buildError = null;
            if (result.TimedOut)
                buildError = "the agent timed out";
            else if (ctx.RequestAborted.IsCancellationRequested)
                buildError = "cancelled";
            else if (result.FinalText is null)
                buildError = ChatTurn.ResumeFailedBuildError;
            else
            {
                var parsed = ChatTurn.ParseBuild(result.FinalText);
                if (parsed.Error is not null)
                    buildError = parsed.Error;
                else
                {
                    try
                    {
                        var created = await writer.CreateReadyAsync(project.Path, parsed.Title!, parsed.Body!);
                        commandId = created.Id;
                        chat.Commands.Add(created.Id);
                        MfWatchWakeFile.Write(project.Path);
                    }
                    catch (Exception ex) when (ex is GitException or ArgumentException or IOException)
                    {
                        buildError = OneLine(ex.Message);
                    }
                }
            }
            store.TrySave(project.Path, chat);

            stream.TryWrite(new
            {
                type = "done", chatId, sessionId = result.SessionId, finalText = result.FinalText,
                timedOut = result.TimedOut, exitCode = result.ExitCode, durationMs, commandId, buildError,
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
