using System.Net;
using System.Net.Sockets;
using System.Text;
using MagnaFlow.MfCockpit.Release;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The health probe's rules (docs/specs/concepts/release.md "Health").</summary>
public class HealthProbeTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            return respond(request, cancellationToken);
        }
    }

    private static (HttpHealthProbe Probe, FakeHandler Handler) With(HttpStatusCode status, string body)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }));
        return (new HttpHealthProbe(new HttpClient(handler)), handler);
    }

    [Fact]
    public async Task A_200_with_a_json_object_is_reachable_and_passes_the_body_through()
    {
        var (probe, handler) = With(HttpStatusCode.OK, """{"environment":"test","commit":"3f2a9c1e00","schemaVersion":"7"}""");

        var r = await probe.ProbeAsync("http://localhost:7310/");

        Assert.Equal("http://localhost:7310/health", handler.LastUri!.ToString());
        Assert.Equal((true, 200, null), (r.Reachable, r.Status, r.Reason));
        Assert.Equal("3f2a9c1e00", r.Body!.Value.GetProperty("commit").GetString());
        Assert.Equal("7", r.Body!.Value.GetProperty("schemaVersion").GetString());
    }

    [Fact]
    public async Task A_503_with_a_json_object_is_reachable()
    {
        var r = await With(HttpStatusCode.ServiceUnavailable, """{"commit":"abc"}""").Probe.ProbeAsync("http://localhost:7311");

        Assert.Equal((true, 503, null), (r.Reachable, r.Status, r.Reason));
        Assert.NotNull(r.Body);
    }

    [Fact]
    public async Task Another_status_is_unreachable_with_its_code()
    {
        var r = await With(HttpStatusCode.NotFound, """{"commit":"abc"}""").Probe.ProbeAsync("http://localhost:7311");

        Assert.Equal((false, 404, "HTTP 404"), (r.Reachable, r.Status, r.Reason));
        Assert.Null(r.Body);
    }

    [Theory]
    [InlineData("<html>ok</html>")]
    [InlineData("[1, 2]")]
    [InlineData("")]
    public async Task A_body_that_is_no_json_object_is_unreachable(string body)
    {
        var r = await With(HttpStatusCode.OK, body).Probe.ProbeAsync("http://localhost:7311");

        Assert.Equal((false, 200, "no JSON"), (r.Reachable, r.Status, r.Reason));
        Assert.Null(r.Body);
    }

    [Fact]
    public async Task A_body_over_4_KB_is_no_json()
    {
        var body = "{\"commit\":\"" + new string('a', HttpHealthProbe.MaxBodyBytes) + "\"}";

        var r = await With(HttpStatusCode.OK, body).Probe.ProbeAsync("http://localhost:7311");

        Assert.Equal((false, 200, "no JSON"), (r.Reachable, r.Status, r.Reason));
    }

    [Fact]
    public async Task A_body_of_exactly_4_KB_is_read()
    {
        var pad = HttpHealthProbe.MaxBodyBytes - "{\"x\":\"\"}".Length;
        var body = "{\"x\":\"" + new string('a', pad) + "\"}";

        var r = await With(HttpStatusCode.OK, body).Probe.ProbeAsync("http://localhost:7311");

        Assert.True(r.Reachable);
    }

    [Fact]
    public async Task No_answer_in_time_is_a_timeout()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var probe = new HttpHealthProbe(new HttpClient(handler)) { Timeout = TimeSpan.FromMilliseconds(100) };

        var r = await probe.ProbeAsync("http://localhost:7311");

        Assert.Equal((false, (int?)null, "timeout"), (r.Reachable, r.Status, r.Reason));
    }

    [Fact]
    public async Task No_connection_is_refused()
    {
        var handler = new FakeHandler((_, _) =>
            throw new HttpRequestException("Connection refused", new SocketException((int)SocketError.ConnectionRefused)));

        var r = await new HttpHealthProbe(new HttpClient(handler)).ProbeAsync("http://localhost:7311");

        Assert.Equal((false, (int?)null, "refused"), (r.Reachable, r.Status, r.Reason));
    }
}
