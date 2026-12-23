using System.Collections.Generic;
using System.Linq;
using FMAdboards;
using Xunit;

public sealed class TouchlineStripTests
{
    // Texture keys stand in for the game's texture pointers; 0 means the piece has no such texture.
    const long A = 1, B = 2, C = 3, D = 4, E = 5;

    static List<(long, long)> Pieces(params (long, long)[] p) => p.ToList();

    [Fact]
    public void An_ad_that_straddles_a_join_keeps_one_slot_on_both_pieces()
    {
        // Each piece shows the end of one ad and the start of the next; the next piece carries on from there.
        var s = TouchlineStrip.Number(Pieces((A, B), (B, C), (C, D), (D, E)));
        Assert.Equal(new[] { 0, 1, 2, 3 }, s.BaseSlot);
        Assert.Equal(new[] { 1, 2, 3, 4 }, s.TwoSlot);
        Assert.Equal(5, s.Ads);
    }

    [Fact]
    public void The_same_game_texture_on_both_halves_of_a_piece_is_still_two_ads()
    {
        // The game picks its textures at random, so it can put one texture on two neighbouring ads.
        // Merging them made one image run across two ads (seen in game, 23 Dec).
        var s = TouchlineStrip.Number(Pieces((A, B), (B, B), (B, C)));
        Assert.Equal(new[] { 0, 1, 2 }, s.BaseSlot);
        Assert.Equal(new[] { 1, 2, 3 }, s.TwoSlot);
        Assert.Equal(4, s.Ads);
    }

    [Fact]
    public void A_piece_with_one_ad_has_no_second_slot()
    {
        var s = TouchlineStrip.Number(Pieces((A, 0), (A, B), (B, 0)));
        Assert.Equal(new[] { 0, 0, 1 }, s.BaseSlot);
        Assert.Equal(new[] { -1, 1, -1 }, s.TwoSlot);
        Assert.Equal(2, s.Ads);
    }

    [Fact]
    public void The_games_textures_repeating_along_the_strip_become_new_slots()
    {
        // The game cycles its five textures; every ad along the strip needs its own slot, not one per texture.
        var tex = new[] { A, B, C, D, E };
        var pieces = Enumerable.Range(0, 12).Select(i => (tex[i % 5], tex[(i + 1) % 5])).ToList();
        var s = TouchlineStrip.Number(pieces);
        Assert.Equal(13, s.Ads);
        Assert.Equal(Enumerable.Range(0, 12), s.BaseSlot);
        Assert.Equal(Enumerable.Range(1, 12), s.TwoSlot);
    }

    [Fact]
    public void A_break_in_the_strip_starts_a_new_ad()
    {
        var s = TouchlineStrip.Number(Pieces((A, B), (C, D), (D, E)));
        Assert.Equal(new[] { 0, 2, 3 }, s.BaseSlot);
        Assert.Equal(new[] { 1, 3, 4 }, s.TwoSlot);
        Assert.Equal(5, s.Ads);
    }

    [Fact]
    public void Pieces_without_a_texture_get_no_slot_and_break_the_strip()
    {
        var s = TouchlineStrip.Number(Pieces((A, B), (0, 0), (B, C), (C, 0)));
        Assert.Equal(new[] { 0, -1, 2, 3 }, s.BaseSlot);
        Assert.Equal(new[] { 1, -1, 3, -1 }, s.TwoSlot);
        Assert.Equal(4, s.Ads);
    }

    [Fact]
    public void Two_images_alternate_along_the_whole_strip()
    {
        // The reported bug: five game textures and a two-image set put the same image on neighbouring ads.
        var tex = new[] { A, B, C, D, E };
        var pieces = Enumerable.Range(0, 45).Select(i => (tex[i / 2 % 5], tex[(i + 1) / 2 % 5])).ToList();
        var s = TouchlineStrip.Number(pieces);
        var plan = TouchlineStrip.AvoidRepeats(Enumerable.Range(0, s.Ads).Select(i => i % 2 == 0 ? "a" : "b").ToList(), out int left);
        Assert.Equal(0, left);
        var shown = Shown(pieces.Count, s, plan);
        for (int i = 1; i < shown.Count; i++) Assert.NotEqual(shown[i - 1], shown[i]);
    }

    [Fact]
    public void Repeats_are_moved_apart_and_every_image_keeps_its_turns()
    {
        var plan = new List<string> { "a", "a", "b", "b", "c", "c" };
        var fixedPlan = TouchlineStrip.AvoidRepeats(plan, out int left);
        Assert.Equal(0, left);
        for (int i = 1; i < fixedPlan.Count; i++) Assert.NotEqual(fixedPlan[i - 1], fixedPlan[i]);
        Assert.Equal(plan.OrderBy(x => x), fixedPlan.OrderBy(x => x));
    }

    [Fact]
    public void A_plan_without_repeats_is_left_as_it_is()
    {
        var plan = new List<string> { "a", "b", "c", "a", "b" };
        Assert.Equal(plan, TouchlineStrip.AvoidRepeats(plan, out int left));
        Assert.Equal(0, left);
    }

    [Fact]
    public void Repeats_that_cannot_be_avoided_are_counted()
    {
        Assert.Equal(new[] { "a", "a", "a" }, TouchlineStrip.AvoidRepeats(new List<string> { "a", "a", "a" }, out int one));
        Assert.Equal(2, one);
        var heavy = TouchlineStrip.AvoidRepeats(new List<string> { "a", "a", "a", "b" }, out int left);
        Assert.Equal(1, left); // a b a a is the best possible
        Assert.Equal(3, heavy.Count(x => x == "a"));
    }

    [Fact]
    public void A_mixed_set_with_one_club_image_still_alternates_where_it_can()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fmadboards-strip-" + System.Guid.NewGuid().ToString("N"));
        try
        {
            void Img(string rel)
            {
                var p = System.IO.Path.Combine(root, rel);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p));
                System.IO.File.WriteAllBytes(p, new byte[] { 1 });
            }
            Img("P/team/1/club.png");
            Img("P/competition/9/x.png"); Img("P/competition/9/y.png"); Img("P/competition/9/z.png");
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "P/pack.json"), "{\"mode\":\"mix\"}");
            var sel = PackLibrary.Resolve(PackLibrary.Load(root, null), new MatchContext(1, 9, 0, 0, 0));
            Assert.NotNull(sel.Partner);
            var plan = TouchlineStrip.AvoidRepeats(SlotFiller.Fill(sel, 20, 50, false, 0), out int left);
            Assert.Equal(0, left);
            for (int i = 1; i < plan.Count; i++) Assert.NotEqual(plan[i - 1], plan[i]);
        }
        finally { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
    }

    // The images seen along the strip, one per ad stretch: base then (if a new ad) two, piece by piece.
    static List<string> Shown(int count, TouchlineStrip.Slots s, List<string> plan)
    {
        var seen = new List<string>();
        int last = -1;
        for (int i = 0; i < count; i++)
            foreach (var slot in new[] { s.BaseSlot[i], s.TwoSlot[i] })
                if (slot >= 0 && slot != last) { seen.Add(plan[slot]); last = slot; }
        return seen;
    }
}
