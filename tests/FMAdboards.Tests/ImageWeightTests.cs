using System;
using System.Collections.Generic;
using System.Linq;
using FMAdboards;
using Xunit;

public sealed class ImageWeightTests
{
    static string Name(int i, int weight) => $"{(char)('a' + i)}" + (weight == 1 ? ".png" : $".x{weight}.png");

    static List<string> Names(params int[] weights) => weights.Select((w, i) => Name(i, w)).ToList();

    static string Letters(IEnumerable<string> images) => string.Concat(images.Select(n => n[0]));

    [Theory]
    [InlineData("a.png", 1, false)]
    [InlineData("a.x3.png", 3, false)]
    [InlineData("A.X3.PNG", 3, false)]
    [InlineData("a.x10.png", 10, false)]
    [InlineData("a.x0.png", 1, true)]
    [InlineData("a.x11.png", 10, true)]
    [InlineData("a.x99999999999999.png", 10, true)]
    [InlineData("logo-x3.png", 1, false)]
    [InlineData("a.x3b.png", 1, false)]
    public void Weight_from_name(string name, int weight, bool warns)
    {
        Assert.Equal(weight, ImageWeight.Of("/packs.x5/" + name, out var problem));
        Assert.Equal(warns, problem != null);
        if (warns) Assert.Contains(name, problem);
    }

    [Theory]
    [InlineData(new[] { 1, 1, 1 }, "abc")]
    [InlineData(new[] { 2, 1, 1 }, "abac")]
    [InlineData(new[] { 1, 2, 1 }, "babc")]
    [InlineData(new[] { 2, 2, 1 }, "ababc")]
    [InlineData(new[] { 3, 1, 1, 1, 1, 1, 1, 1 }, "abcadeafgh")]
    [InlineData(new[] { 3 }, "aaa")]
    public void Spread_order(int[] weights, string expected) =>
        Assert.Equal(expected, Letters(SlotFiller.Spread(Names(weights))));

    [Fact]
    public void Spread_only_repeats_when_unavoidable()
    {
        void Check(int[] w)
        {
            var cycle = Letters(SlotFiller.Spread(Names(w)));
            int total = w.Sum();
            Assert.Equal(total, cycle.Length);
            for (int i = 0; i < w.Length; i++) Assert.Equal(w[i], cycle.Count(c => c == 'a' + i));
            int repeats = Enumerable.Range(0, total).Count(i => cycle[i] == cycle[(i + 1) % total]);
            Assert.True(repeats == Math.Max(0, 2 * w.Max() - total), $"{string.Join(",", w)}: {cycle}");
        }
        for (int a = 1; a <= 10; a++)
        for (int b = 1; b <= 10; b++)
        {
            Check(new[] { a, b });
            for (int c = 1; c <= 10; c++)
            {
                Check(new[] { a, b, c });
                for (int d = 1; d <= 10; d++) Check(new[] { a, b, c, d });
            }
        }
    }

    [Fact]
    public void Weighted_fill_split_matches_one_continuous_fill()
    {
        var sel = new Selection { Images = Names(3, 1, 1) };
        var whole = SlotFiller.Fill(sel, 23, 60, false, 0, offset: 4);
        var split = SlotFiller.Fill(sel, 5, 60, false, 0, offset: 4).Concat(SlotFiller.Fill(sel, 18, 60, false, 0, offset: 9));
        Assert.Equal(whole, split);
        Assert.Equal(3, SlotFiller.Fill(sel, 5, 60, false, 0).Count(n => n[0] == 'a'));
    }

    [Fact]
    public void Weights_apply_within_each_mixed_set()
    {
        var sel = new Selection
        {
            Images = new[] { "t1.x3.png", "t2.png" },
            Partner = new Selection { Images = new[] { "p1.png", "p2.png" } },
        };
        var slots = SlotFiller.Fill(sel, 16, 50, false, 0);
        Assert.Equal(6, slots.Count(n => n == "t1.x3.png"));
        Assert.Equal(2, slots.Count(n => n == "t2.png"));
        Assert.Equal(4, slots.Count(n => n == "p1.png"));
        Assert.Equal(4, slots.Count(n => n == "p2.png"));
    }

    [Fact]
    public void Shuffle_keeps_weights()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var slots = Letters(SlotFiller.Fill(new Selection { Images = Names(3, 1, 1) }, 5, 60, true, seed));
            Assert.Equal("aaabc", string.Concat(slots.OrderBy(c => c)));
        }
    }

    [Fact]
    public void Weight_problems_cover_every_set()
    {
        var sel = new Selection
        {
            Images = new[] { "c.x0.png", "ok.x2.png" },
            Filler = new Selection { Images = new[] { "n.x50.png" } },
        };
        Assert.Equal(2, sel.WeightProblems().Count());
        var mixed = new Selection { Images = new[] { "t.png" }, Partner = new Selection { Images = new[] { "p.x0.png" } } };
        Assert.Single(mixed.WeightProblems());
    }
}
