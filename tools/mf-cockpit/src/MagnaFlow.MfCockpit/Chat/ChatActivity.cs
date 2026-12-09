using System.Collections.Concurrent;

namespace MagnaFlow.MfCockpit.Chat;

/// <summary>
/// Which chats have a reply running right now, in this cockpit process
/// (docs/specs/cockpit/chat.md#history): a chat cannot be deleted while its reply runs, because
/// the reply's save would write the file back.
/// </summary>
public sealed class ChatActivity
{
    private readonly ConcurrentDictionary<string, int> _running = new(StringComparer.Ordinal);

    private static string Key(string projectRoot, string chatId) => Path.GetFullPath(projectRoot) + "\n" + chatId;

    /// <summary>Marks the chat as running until the returned value is disposed.</summary>
    public IDisposable Enter(string projectRoot, string chatId)
    {
        var key = Key(projectRoot, chatId);
        _running.AddOrUpdate(key, 1, (_, n) => n + 1);
        return new Exit(this, key);
    }

    public bool IsRunning(string projectRoot, string chatId) =>
        _running.TryGetValue(Key(projectRoot, chatId), out var n) && n > 0;

    private sealed class Exit(ChatActivity owner, string key) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 1)
                return;
            // Two tabs on one chat: the entry goes when the last reply ends.
            while (owner._running.TryGetValue(key, out var n))
            {
                if (n <= 1 ? owner._running.TryRemove(new KeyValuePair<string, int>(key, n)) : owner._running.TryUpdate(key, n - 1, n))
                    return;
            }
        }
    }
}
