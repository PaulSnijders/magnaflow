using System.Net;
using System.Text.Json;

namespace MagnaFlow.MfCockpit.Release;

/// <summary>What one `GET &lt;url&gt;/health` gave (docs/specs/concepts/release.md "Health"). Status is
/// null without an HTTP answer; Body (the object as received, unmodelled) is null when unreachable.</summary>
public sealed record HealthResult(bool Reachable, int? Status, string? Reason, JsonElement? Body);

/// <summary>The release endpoint's only outside call: one environment's health.</summary>
public interface IHealthProbe
{
    Task<HealthResult> ProbeAsync(string baseUrl, CancellationToken cancellationToken = default);
}

/// <summary>
/// The HTTP probe, on a typed HttpClient. Reachable means 200 or 503 with a JSON object of at most
/// 4 KB as its body; anything else is unreachable with a short reason: `timeout`, `refused`,
/// `HTTP &lt;code&gt;` or `no JSON`. It keeps nothing between calls.
/// </summary>
public sealed class HttpHealthProbe(HttpClient http) : IHealthProbe
{
    public const int MaxBodyBytes = 4 * 1024;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Each probe's own limit; tests shorten it.</summary>
    public TimeSpan Timeout { get; init; } = DefaultTimeout;

    public async Task<HealthResult> ProbeAsync(string baseUrl, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        var url = baseUrl.TrimEnd('/') + "/health";
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)response.StatusCode;
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable))
                return new HealthResult(false, status, $"HTTP {status}", null);

            var body = await ReadAtMostAsync(response, limit.Token);
            var json = body is null ? null : ParseObject(body);
            return json is null
                ? new HealthResult(false, status, "no JSON", null)
                : new HealthResult(true, status, null, json);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new HealthResult(false, null, "timeout", null);
        }
        catch (HttpRequestException)
        {
            return new HealthResult(false, null, "refused", null);
        }
    }

    /// <summary>The body, or null when it is over the limit.</summary>
    private static async Task<byte[]?> ReadAtMostAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is > MaxBodyBytes)
            return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[MaxBodyBytes + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), ct)) > 0)
            total += read;
        return total > MaxBodyBytes ? null : buffer[..total];
    }

    private static JsonElement? ParseObject(byte[] body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
