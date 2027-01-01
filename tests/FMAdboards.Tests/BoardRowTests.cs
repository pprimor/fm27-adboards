using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FMAdboards;
using Xunit;

/// <summary>Which set each row shows (#4), and the team share a competition can set (#8).</summary>
public sealed class BoardRowTests : IDisposable
{
    const int Config = 60;
    readonly string _root = Path.Combine(Path.GetTempPath(), "fmadboards-tests-" + Guid.NewGuid().ToString("N"));
    readonly List<string> _warnings = new();

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }

    void Img(string relative) => Write(relative, "x");

    Selection Resolve() => PackLibrary.Resolve(PackLibrary.Load(_root, _warnings.Add), new MatchContext(2430, 100, 0, 765, 77));

    void TeamAndCompetition(string packJson)
    {
        Write("P/pack.json", packJson);
        Img("P/team/2430/t.png");
        Img("P/competition/100/c.png");
    }

    [Fact]
    public void Each_row_shows_the_set_the_pack_gives_it()
    {
        TeamAndCompetition("{ \"mode\": \"mix\", \"touchline\": \"Competition\", \"stands\": \"team\" }");
        var sel = Resolve();
        Assert.Equal(0, sel.TeamShare(BoardRow.Touchline, Config));
        Assert.Equal(100, sel.TeamShare(BoardRow.Stands, Config));
        Assert.Empty(_warnings);
    }

    [Fact]
    public void A_row_without_a_setting_keeps_the_packs_share()
    {
        TeamAndCompetition("{ \"mode\": \"mix\", \"mixTeamShare\": 30, \"touchline\": \"competition\" }");
        Assert.Equal(30, Resolve().TeamShare(BoardRow.Stands, Config));
    }

    [Fact]
    public void Without_any_share_the_config_decides()
    {
        TeamAndCompetition("{ \"mode\": \"mix\" }");
        Assert.Equal(Config, Resolve().TeamShare(BoardRow.Touchline, Config));
    }

    [Fact]
    public void Team_row_shows_the_set_filling_in_for_the_club()
    {
        Write("P/pack.json", "{ \"mode\": \"mix\", \"touchline\": \"competition\", \"stands\": \"team\" }");
        Img("P/competition/100/c.png");
        Img("P/nation/765/n.png");
        var sel = Resolve();
        string Only(BoardRow row) => Path.GetFileName(
            SlotFiller.Fill(sel, 5, sel.TeamShare(row, Config), false, 0).Distinct().Single());
        Assert.Equal("n.png", Only(BoardRow.Stands));
        Assert.Equal("c.png", Only(BoardRow.Touchline));
    }

    [Theory]
    [InlineData("P/team/2430/t.png")]
    [InlineData("P/competition/100/c.png")]
    public void A_single_set_fills_both_rows(string image)
    {
        Write("P/pack.json", "{ \"mode\": \"mix\", \"touchline\": \"competition\", \"stands\": \"team\" }");
        Img(image);
        var sel = Resolve();
        foreach (var row in new[] { BoardRow.Stands, BoardRow.Touchline })
        {
            Assert.Equal(RowSet.Mix, sel.SetFor(row));
            Assert.Equal(5, SlotFiller.Fill(sel, 5, sel.TeamShare(row, Config), false, 0).Count);
        }
    }

    [Fact]
    public void Unknown_row_value_warns_and_means_mix()
    {
        TeamAndCompetition("{ \"mode\": \"mix\", \"touchline\": \"sponsors\", \"stands\": 5 }");
        var sel = Resolve();
        Assert.Equal(RowSet.Mix, sel.SetFor(BoardRow.Touchline));
        Assert.Equal(RowSet.Mix, sel.SetFor(BoardRow.Stands));
        Assert.Contains(_warnings, w => w.Contains("touchline"));
        Assert.Contains(_warnings, w => w.Contains("stands"));
    }

    [Fact]
    public void Row_settings_in_a_replace_pack_warn()
    {
        TeamAndCompetition("{ \"touchline\": \"competition\" }");
        Assert.Equal(RowSet.Mix, Resolve().SetFor(BoardRow.Touchline));
        Assert.Contains("mix", Assert.Single(_warnings));
    }

    [Fact]
    public void Competition_share_beats_the_packs()
    {
        TeamAndCompetition("{ \"mode\": \"mix\", \"mixTeamShare\": 30 }");
        Write("P/competition/100/competition.json", "{ \"mixTeamShare\": 80 }");
        Assert.Equal(80, Resolve().TeamShare(BoardRow.Touchline, Config));
    }

    [Fact]
    public void Competition_share_from_another_pack_applies()
    {
        Write("A/pack.json", "{ \"mode\": \"mix\", \"mixTeamShare\": 30 }");
        Img("A/team/2430/t.png");
        Img("B/competition/100/c.png");
        Write("B/competition/100/competition.json", "{ \"mixTeamShare\": 80 }");
        Assert.Equal(80, Resolve().TeamShare(BoardRow.Stands, Config));
    }

    [Fact]
    public void Competition_share_applies_when_a_default_set_fills_in()
    {
        Write("P/pack.json", "{ \"mode\": \"mix\" }");
        Img("P/competition/100/c.png");
        Img("P/default/d.png");
        Write("P/competition/100/competition.json", "{ \"mixTeamShare\": 80 }");
        Assert.Equal(80, Resolve().TeamShare(BoardRow.Stands, Config));
    }

    [Fact]
    public void Competition_share_is_kept_within_0_to_100()
    {
        TeamAndCompetition("{ \"mode\": \"mix\" }");
        Write("P/competition/100/competition.json", "{ \"mixTeamShare\": 250 }");
        Assert.Equal(100, Resolve().TeamShare(BoardRow.Stands, Config));
    }

    [Fact]
    public void Bad_competition_share_is_reported_and_ignored()
    {
        TeamAndCompetition("{ \"mode\": \"mix\", \"mixTeamShare\": 30 }");
        Write("P/competition/100/competition.json", "{ \"mixTeamShare\": \"80\" }");
        var sel = Resolve();
        Assert.Equal(30, sel.TeamShare(BoardRow.Stands, Config));
        Assert.Contains("mixTeamShare", Assert.Single(sel.Problems()));
    }

    [Fact]
    public void Bad_competition_share_does_not_undo_exclusive()
    {
        TeamAndCompetition("{ \"mode\": \"mix\" }");
        Write("P/competition/100/competition.json", "{ \"exclusive\": true, \"mixTeamShare\": \"80\" }");
        Assert.Equal(MatchLevel.ExclusiveCompetition, Resolve().Level);
    }

    [Fact]
    public void Rows_with_their_own_set_move_on_by_their_own_boards()
    {
        TeamAndCompetition("{ \"mode\": \"mix\", \"touchline\": \"competition\", \"stands\": \"team\" }");
        var sel = Resolve();
        var turns = new TurnCounter();
        Assert.Equal(0, turns.Take(sel, BoardRow.Stands, 5));
        Assert.Equal(0, turns.Take(sel, BoardRow.Touchline, 40));
        Assert.Equal(5, turns.Take(sel, BoardRow.Stands, 5));
        Assert.Equal(40, turns.Take(sel, BoardRow.Touchline, 40));
    }

    [Fact]
    public void Rows_showing_the_same_set_share_its_turns()
    {
        TeamAndCompetition("{ \"mode\": \"mix\", \"touchline\": \"team\", \"stands\": \"team\" }");
        var sel = Resolve();
        var turns = new TurnCounter();
        turns.Take(sel, BoardRow.Stands, 5);
        Assert.Equal(5, turns.Take(sel, BoardRow.Touchline, 40));
    }

    [Fact]
    public void Mixed_rows_continue_from_each_other()
    {
        TeamAndCompetition("{ \"mode\": \"mix\" }");
        var sel = Resolve();
        var turns = new TurnCounter();
        turns.Take(sel, BoardRow.Stands, 5);
        Assert.Equal(5, turns.Take(sel, BoardRow.Touchline, 40));
        Assert.Equal(45, turns.Take(sel, BoardRow.Stands, 5));
    }

    [Fact]
    public void Describe_rows_names_each_rows_set_and_share()
    {
        TeamAndCompetition("{ \"mode\": \"mix\", \"touchline\": \"competition\" }");
        Assert.Equal("stands: mix, 60% team · touchline: competition", Resolve().DescribeRows(Config));
    }

    [Fact]
    public void Describe_rows_says_when_there_is_only_one_set()
    {
        Img("P/default/d.png");
        Assert.Equal("stands and touchline: the only set", Resolve().DescribeRows(Config));
    }
}
