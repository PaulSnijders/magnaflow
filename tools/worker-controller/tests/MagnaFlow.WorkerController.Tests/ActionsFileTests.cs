using MagnaFlow.WorkerController.Actions;

namespace MagnaFlow.WorkerController.Tests;

public class ActionsFileTests
{
    private static ActionsFileResult Parse(string yaml) =>
        ActionsFile.Parse(yaml, "actions.yml");

    [Fact]
    public void Parses_actions_in_file_order_with_defaults()
    {
        var (actions, _, error) = Parse("""
            actions:
              check-board:
                description: Sync the board
                script: tools/check-board
                args: ["--assignee", "paul"]
                every_minutes: 10
              nightly:
                script: tools/update-deps
                at: "02:30"
                timeout_minutes: 5
              resolve-conflicts:
                prompt: |
                  Resolve it.
            """);

        Assert.Null(error);
        Assert.Equal(["check-board", "nightly", "resolve-conflicts"], actions!.Select(a => a.Name));
        var board = actions![0];
        Assert.Equal("Sync the board", board.Description);
        Assert.Equal(["--assignee", "paul"], board.Args);
        Assert.Equal(10, board.EveryMinutes);
        Assert.Null(board.At);
        Assert.Equal(TimeSpan.FromMinutes(30), board.Timeout);
        Assert.Equal(new TimeOnly(2, 30), actions[1].At);
        Assert.Equal(TimeSpan.FromMinutes(5), actions[1].Timeout);
        Assert.Equal("Resolve it.", actions[2].Prompt?.TrimEnd());
        Assert.Null(actions[2].Script);
        Assert.Empty(actions[2].Args);
        Assert.All(actions, a => Assert.Null(a.Condition));
        Assert.All(actions, a => Assert.Empty(a.ConditionArgs));
    }

    [Fact]
    public void Parses_a_condition_and_its_args()
    {
        var (actions, _, error) = Parse("""
            actions:
              dream-learn:
                at: "03:00"
                condition: scripts/actions/commits-since
                condition_args: ["16", "dream:", "lane:"]
                prompt: Dream.
              plain:
                every_minutes: 5
                condition: tools/check
                script: tools/run
            """);

        Assert.Null(error);
        Assert.Equal("scripts/actions/commits-since", actions![0].Condition);
        Assert.Equal(["16", "dream:", "lane:"], actions[0].ConditionArgs);
        Assert.Equal("tools/check", actions[1].Condition);
        Assert.Empty(actions[1].ConditionArgs);
    }

    [Theory]
    [InlineData("Bad_Name:\n    script: x", "action 'Bad_Name': name")]
    [InlineData("-lead:\n    script: x", "action '-lead': name")]
    [InlineData("a:\n    description: nothing", "action 'a': script/prompt is missing")]
    [InlineData("a:\n    script: x\n    prompt: y", "action 'a': script/prompt are both set")]
    [InlineData("a:\n    script: x\n    every_minutes: 5\n    at: \"01:00\"", "action 'a': schedule sets every_minutes, at; set at most one of every_minutes, at and cron")]
    [InlineData("a:\n    script: x\n    at: \"01:00\"\n    cron: \"0 4 * * 0\"", "action 'a': schedule sets at, cron; set at most one of every_minutes, at and cron")]
    [InlineData("a:\n    script: x\n    cron: \"0 4 * * 9\"", "action 'a': cron '0 4 * * 9': day-of-week 9 is out of range 0-7")]
    [InlineData("a:\n    script: x\n    every_minutes: 0", "action 'a': every_minutes must be a positive integer")]
    [InlineData("a:\n    script: x\n    at: \"25:00\"", "action 'a': at '25:00' is not a time")]
    [InlineData("a:\n    script: x\n    at: \"2:30\"", "action 'a': at '2:30' is not a time")]
    [InlineData("a:\n    script: x\n    timeout_minutes: -1", "action 'a': timeout_minutes must be a positive integer")]
    [InlineData("a:\n    script: x\n    every_minutes: 5\n    condition: \"  \"", "action 'a': condition must name a script")]
    [InlineData("a:\n    script: x\n    every_minutes: 5\n    condition_args: [\"1\"]", "action 'a': condition_args needs condition")]
    [InlineData("a:\n    script: x\n    condition: tools/check", "action 'a': condition needs every_minutes, at or cron (only a scheduled run evaluates it)")]
    public void Each_rule_names_the_action_and_the_field(string body, string expected)
    {
        var (actions, invalid, error) = Parse("actions:\n  ok:\n    prompt: fine\n  " + body + "\n");

        Assert.Null(error);
        Assert.Equal(["ok"], actions!.Select(a => a.Name));
        var (name, problems) = Assert.Single(invalid);
        Assert.Contains(expected, $"action '{name}': {string.Join("; ", problems)}");
    }

    [Fact]
    public void A_cron_action_parses_with_a_condition()
    {
        var (actions, invalid, error) = Parse("""
            actions:
              dream-inspiration:
                cron: "0 4 * * 0"
                condition: tools/check
                prompt: dream
            """);

        Assert.Null(error);
        Assert.Empty(invalid);
        var action = Assert.Single(actions!);
        Assert.NotNull(action.Cron);
        Assert.Null(action.At);
        Assert.Equal("tools/check", action.Condition);
    }

    [Fact]
    public void Every_problem_of_one_action_is_kept()
    {
        var (_, invalid, _) = Parse("actions:\n  a:\n    script: x\n    every_minutes: 0\n    timeout_minutes: 0\n");

        Assert.Equal(["every_minutes must be a positive integer", "timeout_minutes must be a positive integer"], invalid["a"]);
    }

    [Fact]
    public void Invalid_yaml_and_a_missing_section_are_errors()
    {
        Assert.Contains("invalid YAML", Parse("actions: [unclosed").Error);
        Assert.Contains("no 'actions:' section", Parse("other: 1").Error);
    }

    [Fact]
    public void A_prompt_action_may_name_a_profile()
    {
        var result = Parse("actions:\n  gate:\n    prompt: Judge.\n    profile: gate\n  plain:\n    prompt: x\n    timeout_minutes: 4\n");

        Assert.Empty(result.Invalid);
        Assert.Equal(("gate", false), (result.Actions![0].Profile, result.Actions[0].TimeoutWritten));
        Assert.Equal((null, true), (result.Actions[1].Profile, result.Actions[1].TimeoutWritten));
    }

    [Fact]
    public void A_profile_on_a_script_action_or_an_empty_one_is_invalid()
    {
        var result = Parse("actions:\n  a:\n    script: x\n    profile: gate\n  b:\n    prompt: x\n    profile: \"\"\n");

        Assert.Equal(["profile is only for a prompt action"], result.Invalid["a"]);
        Assert.Equal(["profile must name a profile"], result.Invalid["b"]);
    }

    [Fact]
    public void Tree_none_is_read_and_absent_means_the_tree_is_touched()
    {
        var result = Parse("actions:\n  a:\n    script: x\n    tree: none\n  b:\n    script: x\n  c:\n    prompt: x\n    profile: gate\n    tree: none\n");

        Assert.Empty(result.Invalid);
        Assert.Equal([true, false, true], result.Actions!.Select(x => x.TreeNone));
    }

    [Fact]
    public void Another_tree_value_or_a_prompt_without_a_profile_is_invalid()
    {
        var result = Parse("actions:\n  a:\n    script: x\n    tree: clean\n  b:\n    prompt: x\n    tree: none\n");

        Assert.Equal(["tree 'clean' must be none (or left out)"], result.Invalid["a"]);
        Assert.Equal(["tree none on a prompt action needs a profile with access: read"], result.Invalid["b"]);
    }

    [Fact]
    public void A_missing_file_is_an_error()
    {
        using var project = new TempProject();
        var (actions, _, error) = ActionsFile.Load(project.Root);
        Assert.Null(actions);
        Assert.Contains("no actions file", error);
    }
}
