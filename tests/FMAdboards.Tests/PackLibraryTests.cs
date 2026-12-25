using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FMAdboards;
using Xunit;

public sealed class PackLibraryTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "fmadboards-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    string Img(string relative)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, new byte[] { 1 });
        return path;
    }

    void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }

    static MatchContext Ctx(int team = 2430, int comp = 100, int sub = 0, int stadium = 77, int nation = 0) => new(team, comp, sub, nation, stadium);

    Selection Resolve(MatchContext ctx) => PackLibrary.Resolve(PackLibrary.Load(_root, null), ctx);

    [Fact]
    public void No_packs_folder_means_no_selection()
    {
        Assert.Empty(PackLibrary.Load(Path.Combine(_root, "missing"), null));
        Assert.Null(PackLibrary.Resolve(new List<Pack>(), Ctx()));
    }

    [Fact]
    public void Priority_order_team_comp_then_team_then_stadium_then_comp_then_default()
    {
        Img("P/default/a.png");
        Assert.Equal(MatchLevel.Default, Resolve(Ctx()).Level);
        Img("P/competition/100/a.png");
        Assert.Equal(MatchLevel.Competition, Resolve(Ctx()).Level);
        Img("P/stadium/77/a.png");
        Assert.Equal(MatchLevel.Stadium, Resolve(Ctx()).Level);
        Img("P/team/2430/a.png");
        Assert.Equal(MatchLevel.Team, Resolve(Ctx()).Level);
        Img("P/team/2430/competition/100/a.png");
        Assert.Equal(MatchLevel.TeamCompetition, Resolve(Ctx()).Level);
        Write("P/competition/100/competition.json", "{ \"exclusive\": true }");
        Assert.Equal(MatchLevel.ExclusiveCompetition, Resolve(Ctx()).Level);
    }

    [Fact]
    public void Team_folder_does_not_include_its_competition_subfolders()
    {
        Img("P/team/2430/01.png");
        Img("P/team/2430/competition/999/x.png");
        var sel = Resolve(Ctx(comp: 100));
        Assert.Equal(MatchLevel.Team, sel.Level);
        Assert.Single(sel.Images);
    }

    [Fact]
    public void Sub_competition_is_tried_before_competition()
    {
        Img("P/competition/100/a.png");
        Img("P/competition/101/b.png");
        var sel = Resolve(Ctx(comp: 100, sub: 101));
        Assert.EndsWith("b.png", sel.Images.Single());
    }

    [Fact]
    public void Most_specific_wins_across_packs_and_ties_go_to_first_folder()
    {
        Img("A/competition/100/a.png");
        Img("B/team/2430/b.png");
        Img("C/team/2430/c.png");
        var sel = Resolve(Ctx());
        Assert.Equal("B", sel.Pack.Folder);
        Assert.Equal(MatchLevel.Team, sel.Level);
    }

    [Fact]
    public void Folders_starting_with_underscore_are_ignored()
    {
        Img("_off/team/2430/a.png");
        Assert.Null(Resolve(Ctx()));
    }

    [Fact]
    public void Empty_folders_and_non_images_do_not_match()
    {
        Directory.CreateDirectory(Path.Combine(_root, "P/team/2430"));
        Write("P/team/2430/readme.txt", "x");
        Img("P/default/a.jpg");
        Assert.Equal(MatchLevel.Default, Resolve(Ctx()).Level);
    }

    [Fact]
    public void Mix_mode_pairs_team_set_with_competition_partners()
    {
        Write("P/pack.json", "{ \"name\": \"x\", \"mode\": \"mix\", \"mixTeamShare\": 50 }");
        Img("P/team/2430/t1.png");
        Img("P/competition/100/c1.png");
        var sel = Resolve(Ctx());
        Assert.Equal(MatchLevel.Team, sel.Level);
        Assert.NotNull(sel.Partner);
        Assert.Equal(50, sel.Pack.MixTeamShare);
    }

    [Fact]
    public void Mix_mode_partner_can_come_from_another_pack()
    {
        Write("Club/pack.json", "{ \"mode\": \"mix\" }");
        Img("Club/team/2430/t1.png");
        Img("League/competition/100/c1.png");
        var sel = Resolve(Ctx());
        Assert.Equal("League", sel.Partner.Pack.Folder);
    }

    [Fact]
    public void Replace_mode_has_no_partner()
    {
        Img("P/team/2430/t1.png");
        Img("P/competition/100/c1.png");
        Assert.Null(Resolve(Ctx()).Partner);
    }

    void Mix(string pack) => Write(pack + "/pack.json", "{ \"mode\": \"mix\", \"mixTeamShare\": 50 }");

    [Fact]
    public void Nation_sits_between_competition_and_default()
    {
        Img("P/default/a.png");
        Assert.Equal(MatchLevel.Default, Resolve(Ctx(nation: 765)).Level);
        Img("P/nation/765/a.png");
        Assert.Equal(MatchLevel.Nation, Resolve(Ctx(nation: 765)).Level);
        Img("P/competition/100/a.png");
        Assert.Equal(MatchLevel.Competition, Resolve(Ctx(nation: 765)).Level);
    }

    [Fact]
    public void National_team_skips_nation_boards()
    {
        Img("P/nation/765/a.png");
        Img("P/default/a.png");
        Assert.Equal(MatchLevel.Default, Resolve(Ctx(team: 765, nation: 765)).Level);
    }

    [Fact]
    public void Unknown_nation_is_ignored()
    {
        Img("P/nation/0/a.png");
        Img("P/default/a.png");
        Assert.Equal(MatchLevel.Default, Resolve(Ctx()).Level);
    }

    [Fact]
    public void Mix_competition_is_filled_from_nation_before_default()
    {
        Mix("P");
        Img("P/competition/100/c.png");
        Img("P/nation/765/n.png");
        Img("P/default/d.png");
        var sel = Resolve(Ctx(nation: 765));
        Assert.Equal(MatchLevel.Competition, sel.Level);
        Assert.Equal(MatchLevel.Nation, sel.Filler.Level);
        Assert.Null(sel.Partner);
    }

    [Fact]
    public void Mix_competition_is_filled_from_default_without_nation()
    {
        Mix("P");
        Img("P/competition/100/c.png");
        Img("P/default/d.png");
        Assert.Equal(MatchLevel.Default, Resolve(Ctx(nation: 765)).Filler.Level);
    }

    [Fact]
    public void Mix_national_team_is_filled_from_default()
    {
        Mix("P");
        Img("P/competition/100/c.png");
        Img("P/nation/765/n.png");
        Img("P/default/d.png");
        Assert.Equal(MatchLevel.Default, Resolve(Ctx(team: 765, nation: 765)).Filler.Level);
    }

    [Fact]
    public void Nation_in_another_pack_beats_default_in_the_same_pack()
    {
        Mix("A");
        Img("A/competition/100/c.png");
        Img("A/default/d.png");
        Img("B/nation/765/n.png");
        var sel = Resolve(Ctx(nation: 765));
        Assert.Equal("B", sel.Filler.Pack.Folder);
        // The competition's pack stays in charge of the share.
        Assert.Equal("A", sel.Pack.Folder);
        Assert.Equal(50, sel.Pack.MixTeamShare);
    }

    [Fact]
    public void Filler_comes_from_the_competitions_own_pack_first()
    {
        Img("A/default/a.png");
        Mix("B");
        Img("B/competition/100/c.png");
        Img("B/default/b.png");
        var sel = Resolve(Ctx());
        Assert.Equal("B", sel.Pack.Folder);
        Assert.Equal("B", sel.Filler.Pack.Folder);
    }

    [Fact]
    public void Mix_stadium_and_nation_sets_are_not_filled()
    {
        Mix("P");
        Img("P/default/d.png");
        Img("P/nation/765/n.png");
        var nation = Resolve(Ctx(nation: 765));
        Assert.Equal(MatchLevel.Nation, nation.Level);
        Assert.Null(nation.Filler);
        Img("P/stadium/77/s.png");
        var stadium = Resolve(Ctx(nation: 765));
        Assert.Equal(MatchLevel.Stadium, stadium.Level);
        Assert.Null(stadium.Filler);
    }

    [Fact]
    public void Describe_names_the_filler()
    {
        Mix("P");
        Img("P/competition/100/c.png");
        Img("P/default/d.png");
        Assert.Equal("pack 'P' (Competition: " + Path.Combine("competition", "100") + ") + pack 'P' (Default: default)", Resolve(Ctx()).Describe());
    }

    [Fact]
    public void Weight_problems_name_each_folder()
    {
        Mix("P");
        Img("P/team/2430/01.x20.png");
        Img("P/competition/100/01.x20.png");
        var problems = Resolve(Ctx()).WeightProblems().ToList();
        Assert.Equal(2, problems.Distinct().Count());
        Assert.Contains(Path.Combine("team", "2430"), problems[0]);
        Assert.Contains(Path.Combine("competition", "100"), problems[1]);
    }

    [Fact]
    public void Shuffle_changes_the_order()
    {
        var sel = new Selection { Images = new[] { "a", "b", "c", "d", "e" } };
        Assert.Contains(Enumerable.Range(0, 10), seed => !SlotFiller.Fill(sel, 5, 60, true, seed).SequenceEqual(sel.Images));
    }

    [Fact]
    public void Replace_competition_has_no_filler()
    {
        Img("P/competition/100/c.png");
        Img("P/default/d.png");
        Assert.Null(Resolve(Ctx()).Filler);
    }

    [Fact]
    public void Exclusive_competition_has_no_filler()
    {
        Mix("P");
        Img("P/competition/100/c.png");
        Write("P/competition/100/competition.json", "{ \"exclusive\": true }");
        Img("P/default/d.png");
        var sel = Resolve(Ctx());
        Assert.Equal(MatchLevel.ExclusiveCompetition, sel.Level);
        Assert.Null(sel.Filler);
    }

    [Fact]
    public void Fill_gives_the_filler_the_team_share()
    {
        var sel = new Selection { Images = new[] { "c" }, Filler = new Selection { Images = new[] { "n" } } };
        var slots = SlotFiller.Fill(sel, 100, 60, false, 0);
        Assert.Equal(60, slots.Count(s => s == "n"));
        Assert.Equal(40, slots.Count(s => s == "c"));
    }

    [Fact]
    public void Broken_pack_json_falls_back_to_defaults()
    {
        var warnings = new List<string>();
        Write("P/pack.json", "{ not json");
        Img("P/default/a.png");
        var packs = PackLibrary.Load(_root, warnings.Add);
        Assert.Single(warnings);
        Assert.Equal(PackMode.Replace, packs[0].Mode);
    }

    [Fact]
    public void Fill_cycles_in_filename_order()
    {
        var sel = new Selection { Images = new[] { "a", "b", "c" } };
        Assert.Equal(new[] { "a", "b", "c", "a", "b" }, SlotFiller.Fill(sel, 5, 60, false, 0));
    }

    [Fact]
    public void Images_sort_numbers_by_value()
    {
        foreach (var n in new[] { "10.png", "2.png", "1.png", "b.png", "a.png", "02-x.png" }) Img("P/default/" + n);
        var names = PackLibrary.Images(Path.Combine(_root, "P/default")).Select(Path.GetFileName);
        Assert.Equal(new[] { "1.png", "2.png", "02-x.png", "10.png", "a.png", "b.png" }, names);
    }

    [Fact]
    public void Fill_continues_from_offset()
    {
        var sel = new Selection { Images = new[] { "a", "b", "c", "d", "e" } };
        Assert.Equal(new[] { "a", "b", "c" }, SlotFiller.Fill(sel, 3, 60, false, 0, offset: 0));
        Assert.Equal(new[] { "d", "e", "a" }, SlotFiller.Fill(sel, 3, 60, false, 0, offset: 3));
        Assert.Equal(new[] { "b", "c", "d" }, SlotFiller.Fill(sel, 3, 60, false, 0, offset: 6));
    }

    [Fact]
    public void Fill_mix_continues_each_set_from_offset()
    {
        var sel = new Selection { Images = new[] { "t1", "t2", "t3", "t4" }, Partner = new Selection { Images = new[] { "p1", "p2", "p3" } } };
        var r0 = SlotFiller.Fill(sel, 5, 60, false, 0, offset: 0);
        var r1 = SlotFiller.Fill(sel, 5, 60, false, 0, offset: 5);
        Assert.Equal(new[] { "t1", "t2", "t3" }, r0.Where(s => s[0] == 't'));
        Assert.Equal(new[] { "p1", "p2" }, r0.Where(s => s[0] == 'p'));
        Assert.Equal(new[] { "t4", "t1", "t2" }, r1.Where(s => s[0] == 't'));
        Assert.Equal(new[] { "p3", "p1" }, r1.Where(s => s[0] == 'p'));
    }

    [Fact]
    public void Fill_split_matches_one_continuous_fill()
    {
        var sel = new Selection { Images = new[] { "t1", "t2", "t3", "t4", "t5", "t6", "t7" }, Partner = new Selection { Images = new[] { "p1", "p2", "p3" } } };
        var whole = SlotFiller.Fill(sel, 23, 60, false, 0, offset: 4);
        var split = SlotFiller.Fill(sel, 5, 60, false, 0, offset: 4).Concat(SlotFiller.Fill(sel, 18, 60, false, 0, offset: 9));
        Assert.Equal(whole, split);
    }

    [Fact]
    public void Fill_mix_respects_share()
    {
        var partner = new Selection { Images = new[] { "p" } };
        var sel = new Selection { Images = new[] { "t" }, Partner = partner };
        var slots = SlotFiller.Fill(sel, 100, 60, false, 0);
        Assert.Equal(60, slots.Count(s => s == "t"));
        Assert.Equal(40, slots.Count(s => s == "p"));
        // Spread out, not 60 then 40.
        Assert.Contains("p", slots.Take(5));
    }

    [Fact]
    public void Fill_mix_extremes()
    {
        var sel = new Selection { Images = new[] { "t" }, Partner = new Selection { Images = new[] { "p" } } };
        Assert.All(SlotFiller.Fill(sel, 10, 100, false, 0), s => Assert.Equal("t", s));
        Assert.All(SlotFiller.Fill(sel, 10, 0, false, 0), s => Assert.Equal("p", s));
    }

    [Fact]
    public void Fit_letterboxes_wide_image_into_taller_canvas()
    {
        // 4x1 red image into 4x4 canvas on blue background.
        var src = Enumerable.Repeat(new byte[] { 255, 0, 0, 255 }, 4).SelectMany(x => x).ToArray();
        var dst = ImageFit.Contain(src, 4, 1, 4, 4, (0, 0, 255, 255));
        int Px(int x, int y) => (y * 4 + x) * 4;
        Assert.Equal(0, dst[Px(0, 0)]);       // bottom row is background
        Assert.Equal(255, dst[Px(0, 0) + 2]);
        Assert.Equal(255, dst[Px(0, 1)]);     // middle row is the image
    }

    [Fact]
    public void Fit_stretches_when_aspect_is_close()
    {
        var src = Enumerable.Repeat(new byte[] { 10, 20, 30, 255 }, 100 * 10).SelectMany(x => x).ToArray();
        var dst = ImageFit.Contain(src, 100, 10, 101, 10, (0, 0, 0, 255));
        Assert.All(Enumerable.Range(0, 101 * 10), i => Assert.Equal(10, dst[i * 4]));
    }

    [Fact]
    public void Background_parses_hex_or_samples_top_left()
    {
        Assert.Equal(((byte)0x12, (byte)0x34, (byte)0x56, (byte)255), ImageFit.Background("#123456", null, 0, 0));
        // 1x2 image, bottom-up rows: row 0 = bottom (black), row 1 = top (white-ish).
        var src = new byte[] { 0, 0, 0, 255, 200, 201, 202, 255 };
        Assert.Equal(((byte)200, (byte)201, (byte)202, (byte)255), ImageFit.Background("auto", src, 1, 2));
    }
}
