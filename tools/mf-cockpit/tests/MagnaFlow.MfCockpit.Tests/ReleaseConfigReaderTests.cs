using MagnaFlow.MfCockpit.Config;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The `release:` section (docs/specs/concepts/release.md "The section").</summary>
public class ReleaseConfigReaderTests : IDisposable
{
    private readonly TempProject _project = new();

    public ReleaseConfigReaderTests()
    {
        _project.WriteFile(".magnaflow/actions.yml", """
            actions:
              prepare:
                script: scripts/prepare
                tree: none
              go-live:
                script: scripts/go-live
              rollback:
                script: scripts/rollback
              broken:
                every_minutes: 5
            """);
    }

    public void Dispose() => _project.Dispose();

    private const string Environments = """
        release:
          environments:
            - name: test
              label: Test
              url: http://localhost:7310
              link: http://host.tailnet.ts.net:7310/app/
            - name: prod-next
              label: Next version
              url: http://localhost:7313
            - name: prod
              label: Production
              url: http://localhost:7311
            - name: last-prod
              label: Previous version
              url: http://localhost:7312
        """;

    private const string ValidSteps = """
          steps:
            - action: prepare
              label: Prepare
              from: test
              to: prod-next
              confirm: "Test becomes the next version. Continue?"
            - action: go-live
              label: Go live
              from: prod-next
              to: prod
            - action: rollback
              label: Roll back
              from: last-prod
              to: prod
        """;

    private ReleaseConfig Parse(string yaml) => ReleaseConfigReader.Parse(yaml, _project.Root);

    /// <summary>The valid chain with one environment's YAML lines replaced.</summary>
    private ReleaseConfig WithEnvironment(int index, string lines)
    {
        var envs = new[]
        {
            "    - name: test\n      label: Test\n      url: http://localhost:7310\n",
            "    - name: prod-next\n      label: Next version\n      url: http://localhost:7313\n",
            "    - name: prod\n      label: Production\n      url: http://localhost:7311\n",
        };
        envs[index] = lines;
        return Parse("release:\n  environments:\n" + string.Concat(envs));
    }

    private ReleaseConfig WithStep(string step) => Parse(Environments + "\n  steps:\n" + step);

    [Fact]
    public void A_valid_chain_reads_in_order_with_its_defaults()
    {
        var r = Parse(Environments + "\n" + ValidSteps);

        Assert.True(r.Configured);
        Assert.Null(r.Error);
        Assert.Equal(["test", "prod-next", "prod", "last-prod"], r.Environments.Select(e => e.Name));
        Assert.All(r.Environments, e => Assert.Null(e.Error));
        Assert.Equal("http://host.tailnet.ts.net:7310/app/", r.Environments[0].Link);
        Assert.Equal("http://localhost:7313", r.Environments[1].Link); // link defaults to url
        Assert.All(r.Steps, s => Assert.Null(s.Error));
        Assert.Equal("Test becomes the next version. Continue?", r.Steps[0].Confirm);
        Assert.Equal("Go live: Next version → Production?", r.Steps[1].Confirm);
    }

    [Fact]
    public void A_step_against_the_order_is_a_neighbour_too()
    {
        var r = Parse(Environments + "\n" + ValidSteps);

        Assert.Equal(("last-prod", "prod", null), (r.Steps[2].From, r.Steps[2].To, r.Steps[2].Error));
        Assert.Equal("Roll back: Previous version → Production?", r.Steps[2].Confirm);
    }

    [Fact]
    public void No_release_key_or_no_file_is_not_configured()
    {
        Assert.False(Parse("build:\n  command: make\n").Configured);
        Assert.False(ReleaseConfigReader.Read(_project.Root).Configured);
        Assert.False(Parse("build: [unclosed\n").Configured);
    }

    [Theory]
    [InlineData("release: just text\n", "release: must be a mapping with environments and steps")]
    [InlineData("release:\n", "release: must be a mapping with environments and steps")]
    [InlineData("release:\n  environments: test\n", "release.environments must be a list")]
    [InlineData("release:\n  steps:\n    a: b\n", "release.steps must be a list")]
    public void A_malformed_section_is_one_error_with_empty_lists(string yaml, string error)
    {
        var r = Parse(yaml);

        Assert.True(r.Configured);
        Assert.Equal(error, r.Error);
        Assert.Empty(r.Environments);
        Assert.Empty(r.Steps);
    }

    [Fact]
    public void Both_lists_may_be_empty_or_missing()
    {
        var r = Parse("release:\n  environments: []\n");

        Assert.True(r.Configured);
        Assert.Null(r.Error);
        Assert.Empty(r.Environments);
        Assert.Empty(r.Steps);
    }

    [Theory]
    [InlineData("    - label: Next version\n      url: http://localhost:7313\n", "name is missing")]
    [InlineData("    - name: Prod_Next\n      label: Next version\n      url: http://localhost:7313\n", "name must match [a-z0-9][a-z0-9-]*")]
    [InlineData("    - name: test\n      label: Next version\n      url: http://localhost:7313\n", "name 'test' is used twice")]
    [InlineData("    - name: prod-next\n      url: http://localhost:7313\n", "label is missing")]
    [InlineData("    - name: prod-next\n      label: Next version\n", "url is missing")]
    [InlineData("    - name: prod-next\n      label: Next version\n      url: localhost:7313\n", "url 'localhost:7313' is not an absolute http or https URL")]
    [InlineData("    - name: prod-next\n      label: Next version\n      url: ftp://localhost/\n", "url 'ftp://localhost/' is not an absolute http or https URL")]
    [InlineData("    - name: prod-next\n      label: Next version\n      url: http://localhost:7313\n      link: /app/\n", "link '/app/' is not an absolute http or https URL")]
    [InlineData("    - just text\n", "an environment must be a mapping with name, label and url")]
    public void An_invalid_environment_keeps_its_place_and_the_others_stay_valid(string lines, string error)
    {
        var r = WithEnvironment(1, lines);

        Assert.Null(r.Error);
        Assert.Equal(3, r.Environments.Count);
        Assert.Equal(error, r.Environments[1].Error);
        Assert.Null(r.Environments[0].Error);
        Assert.Null(r.Environments[2].Error);
    }

    [Theory]
    [InlineData("    - label: Prepare\n      from: test\n      to: prod-next\n", "action is missing")]
    [InlineData("    - action: nope\n      label: Prepare\n      from: test\n      to: prod-next\n", "action 'nope' is not an action in .magnaflow/actions.yml")]
    [InlineData("    - action: broken\n      label: Prepare\n      from: test\n      to: prod-next\n", "action 'broken' is invalid in .magnaflow/actions.yml")]
    [InlineData("    - action: prepare\n      from: test\n      to: prod-next\n", "label is missing")]
    [InlineData("    - action: prepare\n      label: Prepare\n      to: prod-next\n", "from is missing")]
    [InlineData("    - action: prepare\n      label: Prepare\n      from: test\n", "to is missing")]
    [InlineData("    - action: prepare\n      label: Prepare\n      from: staging\n      to: prod-next\n", "from 'staging' is not an environment")]
    [InlineData("    - action: prepare\n      label: Prepare\n      from: test\n      to: test\n", "from and to must be two different environments")]
    [InlineData("    - action: prepare\n      label: Prepare\n      from: test\n      to: prod\n", "from 'test' and to 'prod' are not neighbours in environments")]
    [InlineData("    - just text\n", "a step must be a mapping with action, label, from and to")]
    public void An_invalid_step_carries_its_error_and_the_others_stay_valid(string step, string error)
    {
        var r = WithStep(step + "    - action: go-live\n      label: Go live\n      from: prod-next\n      to: prod\n");

        Assert.Null(r.Error);
        Assert.Equal(error, r.Steps[0].Error);
        Assert.Null(r.Steps[1].Error);
        Assert.All(r.Environments, e => Assert.Null(e.Error));
        Assert.False(string.IsNullOrEmpty(r.Steps[0].Confirm));
    }

    [Fact]
    public void A_step_on_an_invalid_environment_is_invalid()
    {
        var r = Parse("""
            release:
              environments:
                - name: test
                  label: Test
                  url: http://localhost:7310
                - name: prod-next
                  label: Next version
              steps:
                - action: prepare
                  label: Prepare
                  from: test
                  to: prod-next
            """);

        Assert.Equal("url is missing", r.Environments[1].Error);
        Assert.Equal("to 'prod-next' is an invalid environment", r.Steps[0].Error);
    }

    [Fact]
    public void Without_actions_yml_every_step_action_is_unknown()
    {
        File.Delete(Path.Combine(_project.MagnaflowDir, "actions.yml"));

        var r = Parse(Environments + "\n" + ValidSteps);

        Assert.All(r.Steps, s => Assert.Contains("is not an action in .magnaflow/actions.yml", s.Error));
    }

    [Fact]
    public void A_blank_confirm_gets_the_default_question()
    {
        var r = WithStep("    - action: prepare\n      label: Prepare\n      from: test\n      to: prod-next\n      confirm: \" \"\n");

        Assert.Equal("Prepare: Test → Next version?", r.Steps[0].Confirm);
    }
}
