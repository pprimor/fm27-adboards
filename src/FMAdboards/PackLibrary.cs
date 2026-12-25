using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FMAdboards;

// Pure logic: no Unity or IL2CPP types here, so it can be unit-tested with plain .NET.

/// <summary>IDs of the match whose boards are being built. 0 or negative means "unknown".</summary>
public sealed class MatchContext
{
    public int TeamId { get; }
    public int CompetitionId { get; }
    public int SubCompetitionId { get; }
    public int NationId { get; }
    public int StadiumId { get; }

    public MatchContext(int teamId, int competitionId, int subCompetitionId, int nationId, int stadiumId)
    {
        TeamId = teamId; CompetitionId = competitionId; SubCompetitionId = subCompetitionId; NationId = nationId; StadiumId = stadiumId;
    }

    /// <summary>Competition IDs to try, most specific first (sub-competition, then competition).</summary>
    public IEnumerable<int> CompetitionIds()
    {
        if (SubCompetitionId > 0) yield return SubCompetitionId;
        if (CompetitionId > 0 && CompetitionId != SubCompetitionId) yield return CompetitionId;
    }

    public override string ToString() =>
        $"Team {TeamId} · Competition {CompetitionId}" +
        (SubCompetitionId > 0 && SubCompetitionId != CompetitionId ? $" (sub {SubCompetitionId})" : "") +
        $" · Nation {NationId} · Stadium {StadiumId}";
}

/// <summary>Lower value = more specific = wins.</summary>
public enum MatchLevel
{
    ExclusiveCompetition = 1,
    TeamCompetition = 2,
    Team = 3,
    Stadium = 4,
    Competition = 5,
    Nation = 6,
    Default = 7,
}

public enum PackMode { Replace, Mix }

public sealed class Pack
{
    public string Folder { get; init; }      // folder name, used for sorting and logs
    public string Root { get; init; }        // absolute path
    public string Name { get; init; }
    public string Author { get; init; }
    public string Version { get; init; }
    public PackMode Mode { get; init; } = PackMode.Replace;
    public int? MixTeamShare { get; init; }   // percent of boards that go to the team set in mix mode
    public string Background { get; init; }   // "#RRGGBB", or null/"auto" = sample the image's corner
}

/// <summary>A resolved set of images for one match.</summary>
public sealed class Selection
{
    public Pack Pack { get; init; }
    public MatchLevel Level { get; init; }
    public string Folder { get; init; }
    public IReadOnlyList<string> Images { get; init; }

    /// <summary>Competition partner set mixed in with a team set (mix mode only).</summary>
    public Selection Partner { get; init; }

    /// <summary>
    /// Nation or default set that takes the team share when a competition set won and the team has no boards
    /// (mix mode only). This selection stays the competition's, so its pack's settings still apply.
    /// </summary>
    public Selection Filler { get; init; }

    public string Describe()
    {
        var s = DescribeSet(this);
        if (Partner != null) s += " + " + DescribeSet(Partner);
        if (Filler != null) s += " + " + DescribeSet(Filler);
        return s;
    }

    /// <summary>Messages for images in any of the sets whose .xN weight is out of range.</summary>
    public IEnumerable<string> WeightProblems()
    {
        foreach (var set in new[] { this, Partner, Filler })
            foreach (var image in set?.Images ?? Array.Empty<string>())
            {
                ImageWeight.Of(image, out var problem);
                if (problem != null) yield return set.Pack != null ? $"{DescribeSet(set)}: {problem}" : problem;
            }
    }

    static string DescribeSet(Selection s) =>
        $"pack '{s.Pack.Folder}' ({s.Level}: {Path.GetRelativePath(s.Pack.Root, s.Folder)})";
}

public static class PackLibrary
{
    static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg" };

    /// <summary>Reads every pack folder under <paramref name="packsDir"/>, sorted by folder name.</summary>
    public static List<Pack> Load(string packsDir, Action<string> warn)
    {
        var packs = new List<Pack>();
        if (string.IsNullOrEmpty(packsDir) || !Directory.Exists(packsDir)) return packs;

        foreach (var dir in Directory.GetDirectories(packsDir).OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
        {
            var folder = Path.GetFileName(dir);
            if (folder.StartsWith(".") || folder.StartsWith("_")) continue; // "_disabled" convention

            var pack = new Pack { Folder = folder, Root = dir, Name = folder };
            var manifest = Path.Combine(dir, "pack.json");
            if (File.Exists(manifest))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifest),
                        new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    var r = doc.RootElement;
                    pack = new Pack
                    {
                        Folder = folder,
                        Root = dir,
                        Name = Str(r, "name") ?? folder,
                        Author = Str(r, "author"),
                        Version = Str(r, "version"),
                        Mode = string.Equals(Str(r, "mode"), "mix", StringComparison.OrdinalIgnoreCase) ? PackMode.Mix : PackMode.Replace,
                        MixTeamShare = r.TryGetProperty("mixTeamShare", out var m) && m.TryGetInt32(out var mv) ? Math.Clamp(mv, 0, 100) : null,
                        Background = Str(r, "background"),
                    };
                }
                catch (Exception e)
                {
                    warn?.Invoke($"Pack '{folder}': pack.json is invalid ({e.Message}); using defaults.");
                }
            }
            packs.Add(pack);
        }
        return packs;
    }

    /// <summary>
    /// Picks the most specific image set for the match across all packs.
    /// Ties at the same level go to the pack whose folder sorts first. Returns null if nothing matches.
    /// </summary>
    public static Selection Resolve(IReadOnlyList<Pack> packs, MatchContext ctx)
    {
        Selection best = null;
        foreach (var pack in packs)
        {
            var sel = ResolveInPack(pack, ctx);
            if (sel != null && (best == null || sel.Level < best.Level)) best = sel;
        }
        if (best == null) return null;

        if (best.Pack.Mode == PackMode.Mix && best.Level is MatchLevel.TeamCompetition or MatchLevel.Team)
        {
            // Partner set: the competition set from the same pack first, otherwise from any pack.
            var partner = CompetitionSet(best.Pack, ctx, exclusiveOnly: false)
                          ?? packs.Where(p => p != best.Pack).Select(p => CompetitionSet(p, ctx, false)).FirstOrDefault(s => s != null);
            if (partner != null)
                return new Selection { Pack = best.Pack, Level = best.Level, Folder = best.Folder, Images = best.Images, Partner = partner };
        }
        if (best.Pack.Mode == PackMode.Mix && best.Level == MatchLevel.Competition)
        {
            // The team has no boards: its share goes to the nation's set, or to a default set.
            // At each level, the same pack first, then any other pack.
            var order = packs.Where(p => p == best.Pack).Concat(packs.Where(p => p != best.Pack)).ToList();
            var filler = order.Select(p => NationSet(p, ctx)).FirstOrDefault(s => s != null)
                         ?? order.Select(DefaultSet).FirstOrDefault(s => s != null);
            if (filler != null)
                return new Selection { Pack = best.Pack, Level = best.Level, Folder = best.Folder, Images = best.Images, Filler = filler };
        }
        return best;
    }

    static Selection ResolveInPack(Pack pack, MatchContext ctx)
    {
        // 1. Exclusive competition takes over the ground.
        var exclusive = CompetitionSet(pack, ctx, exclusiveOnly: true);
        if (exclusive != null) return exclusive;

        if (ctx.TeamId > 0)
        {
            var teamDir = Path.Combine(pack.Root, "team", ctx.TeamId.ToString());
            // 2. Team + competition.
            foreach (var c in ctx.CompetitionIds())
            {
                var s = Set(pack, MatchLevel.TeamCompetition, Path.Combine(teamDir, "competition", c.ToString()));
                if (s != null) return s;
            }
            // 3. Team.
            var t = Set(pack, MatchLevel.Team, teamDir);
            if (t != null) return t;
        }

        // 4. Stadium.
        if (ctx.StadiumId > 0)
        {
            var s = Set(pack, MatchLevel.Stadium, Path.Combine(pack.Root, "stadium", ctx.StadiumId.ToString()));
            if (s != null) return s;
        }

        // 5. Competition.
        var comp = CompetitionSet(pack, ctx, exclusiveOnly: false);
        if (comp != null) return comp;

        // 6. Nation, then 7. Default.
        return NationSet(pack, ctx) ?? DefaultSet(pack);
    }

    /// <summary>
    /// Boards for clubs from the match's nation. A nation and its men's national team share an ID, so when the home
    /// team is the nation itself this is skipped: the national team shouldn't get boards meant for clubs.
    /// </summary>
    static Selection NationSet(Pack pack, MatchContext ctx) =>
        ctx.NationId <= 0 || ctx.NationId == ctx.TeamId
            ? null
            : Set(pack, MatchLevel.Nation, Path.Combine(pack.Root, "nation", ctx.NationId.ToString()));

    static Selection DefaultSet(Pack pack) => Set(pack, MatchLevel.Default, Path.Combine(pack.Root, "default"));

    static Selection CompetitionSet(Pack pack, MatchContext ctx, bool exclusiveOnly)
    {
        foreach (var c in ctx.CompetitionIds())
        {
            var dir = Path.Combine(pack.Root, "competition", c.ToString());
            var exclusive = IsExclusive(dir);
            if (exclusiveOnly && !exclusive) continue;
            var s = Set(pack, exclusive ? MatchLevel.ExclusiveCompetition : MatchLevel.Competition, dir);
            if (s != null) return s;
        }
        return null;
    }

    static bool IsExclusive(string dir)
    {
        var f = Path.Combine(dir, "competition.json");
        if (!File.Exists(f)) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.TryGetProperty("exclusive", out var e) && e.ValueKind == JsonValueKind.True;
        }
        catch { return false; }
    }

    static Selection Set(Pack pack, MatchLevel level, string dir)
    {
        var images = Images(dir);
        return images.Count == 0 ? null : new Selection { Pack = pack, Level = level, Folder = dir, Images = images };
    }

    /// <summary>Images directly inside <paramref name="dir"/> (not subfolders), in filename order (numbers by value: 2 before 10).</summary>
    public static List<string> Images(string dir)
    {
        if (!Directory.Exists(dir)) return new List<string>();
        return Directory.GetFiles(dir)
            .Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()) && !Path.GetFileName(f).StartsWith("."))
            .OrderBy(f => Path.GetFileName(f), NaturalOrder.Instance)
            .ToList();
    }

    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>Case-insensitive name order that compares runs of digits by value, so "2.png" sorts before "10.png".</summary>
public sealed class NaturalOrder : IComparer<string>
{
    public static readonly NaturalOrder Instance = new();

    public int Compare(string a, string b)
    {
        if (a == null || b == null) return a == null ? (b == null ? 0 : -1) : 1;
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var na = a.Substring(si, i - si).TrimStart('0');
                var nb = b.Substring(sj, j - sj).TrimStart('0');
                if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                int c = string.CompareOrdinal(na, nb);
                if (c != 0) return c;
                // Same value: fewer leading zeros first ("2" before "02").
                if (i - si != j - sj) return (i - si).CompareTo(j - sj);
            }
            else
            {
                int c = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                if (c != 0) return c;
                i++; j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}

/// <summary>How many turns an image gets per cycle: "sponsor.x3.png" gets three, a name without .xN gets one.</summary>
public static class ImageWeight
{
    public const int Max = 10;
    static readonly Regex Suffix = new(@"\.x([0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary><paramref name="problem"/> says what was wrong when the weight had to be corrected, otherwise null.</summary>
    public static int Of(string path, out string problem)
    {
        problem = null;
        var m = Suffix.Match(Path.GetFileNameWithoutExtension(path));
        if (!m.Success) return 1;
        // Too many digits for an int is just a very large weight.
        int asked = int.TryParse(m.Groups[1].Value, out var n) ? n : int.MaxValue;
        int weight = Math.Clamp(asked, 1, Max);
        if (weight != asked)
            problem = $"'{Path.GetFileName(path)}': the weight after .x must be 1 to {Max}; using {weight}.";
        return weight;
    }
}

public static class SlotFiller
{
    /// <summary>
    /// Assigns an image to each of the game's <paramref name="slots"/> board slots.
    /// Replace mode cycles through the set. Mix mode spreads the team and partner sets evenly
    /// with <paramref name="teamShare"/> percent going to the team set (or to the set filling in for it).
    /// <paramref name="offset"/> is how many slots earlier calls already filled: the sets continue from there,
    /// so a set with more images than slots takes turns across matches instead of always showing its first images.
    /// </summary>
    public static List<string> Fill(Selection sel, int slots, int teamShare, bool shuffle, int seed, long offset = 0)
    {
        var result = new List<string>(slots);
        if (sel == null || slots <= 0) return result;
        offset = Math.Max(0, offset);

        // When a nation or default set fills in for the team, the winning competition set is the partner.
        var teamSet = sel.Filler ?? sel;
        var partnerSet = sel.Filler != null ? sel : sel.Partner;
        var team = Order(teamSet.Images, shuffle, seed);
        if (partnerSet == null)
        {
            for (int i = 0; i < slots; i++) result.Add(team[(int)((offset + i) % team.Count)]);
            return result;
        }

        var partner = Order(partnerSet.Images, shuffle, seed + 1);
        double share = Math.Clamp(teamShare, 0, 100) / 100.0;
        // After n slots the team set has had TeamSlots(n) of them (Bresenham-style spread, so the sets alternate).
        long TeamSlots(long n) => share >= 1 ? n : share <= 0 ? 0 : (long)Math.Round(n * share);
        for (long i = offset; i < offset + slots; i++)
        {
            long t = TeamSlots(i);
            result.Add(TeamSlots(i + 1) > t ? team[(int)(t % team.Count)] : partner[(int)((i - t) % partner.Count)]);
        }
        return result;
    }

    static List<string> Order(IReadOnlyList<string> images, bool shuffle, int seed)
    {
        var list = images.ToList();
        if (!shuffle) return Spread(list);
        var rng = new Random(seed);
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return Spread(list);
    }

    /// <summary>
    /// One full cycle of the set, with each image appearing as often as its weight and its turns spread out.
    /// The cycle repeats, so its last and first images count as neighbours too: an image only follows itself
    /// when it is more than half of the cycle. Without weights this is just the list.
    /// </summary>
    public static List<string> Spread(IReadOnlyList<string> images)
    {
        var weights = images.Select(p => ImageWeight.Of(p, out _)).ToArray();
        int total = weights.Sum();
        var cycle = new string[total];
        // Heaviest first, while there is still room to space it evenly; the rest fill the gaps in list order.
        foreach (var i in Enumerable.Range(0, images.Count).OrderByDescending(i => weights[i]))
        {
            int start = Array.IndexOf(cycle, null);
            for (int k = 0; k < weights[i]; k++)
            {
                int at = (start + k * total / weights[i]) % total;
                while (cycle[at] != null) at = (at + 1) % total;
                cycle[at] = images[i];
            }
        }
        // Several heavy images can still push one next to itself; swap those apart where a swap helps.
        while (Repeats(cycle) > 0 && SwapOneRepeat(cycle)) { }
        return cycle.ToList();
    }

    static int Repeats(string[] cycle)
    {
        int n = 0;
        for (int i = 0; i < cycle.Length; i++) if (cycle[i] == cycle[(i + 1) % cycle.Length]) n++;
        return n;
    }

    static bool SwapOneRepeat(string[] cycle)
    {
        int n = cycle.Length, before = Repeats(cycle);
        for (int i = 0; i < n; i++)
        {
            int a = (i + 1) % n;
            if (cycle[i] != cycle[a]) continue;
            for (int d = 1; d < n; d++)
            {
                int b = (a + d) % n;
                (cycle[a], cycle[b]) = (cycle[b], cycle[a]);
                if (Repeats(cycle) < before) return true;
                (cycle[a], cycle[b]) = (cycle[b], cycle[a]);
            }
        }
        return false;
    }
}

/// <summary>
/// The touchline is one strip of ads drawn across board pieces. Each piece shows two of the game's textures
/// (_BaseMap, then _AdTexture2), and an ad that straddles a join is the second texture of one piece and the
/// first of the next. The game reuses a handful of textures along the whole strip, so planning one image per
/// texture repeats them; this numbers the ads along the strip instead, so each gets its own image.
/// </summary>
public static class TouchlineStrip
{
    /// <summary>The ad slot each piece's first and second texture shows (-1 for none), and the number of ads.</summary>
    public sealed class Slots
    {
        public Slots(int[] baseSlot, int[] twoSlot, int ads) { BaseSlot = baseSlot; TwoSlot = twoSlot; Ads = ads; }
        public int[] BaseSlot { get; }
        public int[] TwoSlot { get; }
        public int Ads { get; }
    }

    /// <summary>
    /// <paramref name="pieces"/> are the board pieces in the game's order, each with keys of its two textures
    /// (0 = none; pass 0 for the second when the piece shows one ad). A piece's first texture continues the
    /// previous piece's ad when the keys match; its second texture is always the next ad, even when the game
    /// gave both the same texture (it picks textures at random, so neighbouring ads can share one).
    /// </summary>
    public static Slots Number(IReadOnlyList<(long baseTex, long twoTex)> pieces)
    {
        int n = pieces.Count, ads = 0;
        var bs = new int[n];
        var ts = new int[n];
        long prevTex = 0;
        int prevSlot = -1;
        for (int i = 0; i < n; i++)
        {
            var (b, t) = pieces[i];
            bs[i] = b == 0 ? -1 : prevTex != 0 && b == prevTex ? prevSlot : ads++;
            ts[i] = t == 0 ? -1 : ads++;
            if (t != 0) { prevTex = t; prevSlot = ts[i]; }
            else if (b != 0) { prevTex = b; prevSlot = bs[i]; }
            else { prevTex = 0; prevSlot = -1; }
        }
        return new Slots(bs, ts, ads);
    }

    /// <summary>
    /// Reorders <paramref name="plan"/> so no image follows itself, keeping every image's number of turns and
    /// otherwise the plan's order. <paramref name="left"/> counts the repeats that could not be avoided
    /// (one image making up more than half the plan).
    /// </summary>
    public static List<string> AvoidRepeats(List<string> plan, out int left)
    {
        left = 0;
        var rest = new List<string>(plan);
        var result = new List<string>(plan.Count);
        string last = null;
        while (rest.Count > 0)
        {
            // An image that needs every other remaining place must go now, or it will end up next to itself.
            var counts = new Dictionary<string, int>();
            foreach (var x in rest) counts[x] = counts.TryGetValue(x, out var c) ? c + 1 : 1;
            string forced = null;
            int most = 0;
            foreach (var kv in counts)
                if (kv.Key != last && kv.Value > rest.Count - kv.Value && kv.Value > most) { forced = kv.Key; most = kv.Value; }
            int pick = forced != null ? rest.IndexOf(forced) : -1;
            for (int i = 0; pick < 0 && i < rest.Count; i++) if (rest[i] != last) pick = i;
            if (pick < 0) { pick = 0; left++; }
            last = rest[pick];
            result.Add(last);
            rest.RemoveAt(pick);
        }
        return result;
    }
}

public static class ImageFit
{
    /// <summary>
    /// Scales an RGBA32 image (rows bottom-up, as Unity stores them) into a <paramref name="tw"/>×<paramref name="th"/>
    /// canvas, keeping its aspect ratio (unless within 2%, then stretched) and filling the rest with <paramref name="bg"/>. Bilinear sampling.
    /// </summary>
    public static byte[] Contain(byte[] src, int sw, int sh, int tw, int th, (byte r, byte g, byte b, byte a) bg)
    {
        // Aspect ratios within 2%: stretch to fill instead of leaving thin bars.
        bool stretch = !NeedsLetterbox(sw, sh, tw, th);
        var dst = new byte[tw * th * 4];
        for (int i = 0; i < dst.Length; i += 4) { dst[i] = bg.r; dst[i + 1] = bg.g; dst[i + 2] = bg.b; dst[i + 3] = bg.a; }

        double scale = Math.Min((double)tw / sw, (double)th / sh);
        double kx = stretch ? (double)tw / sw : scale, ky = stretch ? (double)th / sh : scale;
        int w = stretch ? tw : Math.Max(1, (int)Math.Round(sw * scale)), h = stretch ? th : Math.Max(1, (int)Math.Round(sh * scale));
        int ox = (tw - w) / 2, oy = (th - h) / 2;

        for (int y = 0; y < h; y++)
        {
            double sy = Math.Clamp((y + 0.5) / ky - 0.5, 0, sh - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, sh - 1);
            double fy = sy - y0;
            for (int x = 0; x < w; x++)
            {
                double sx = Math.Clamp((x + 0.5) / kx - 0.5, 0, sw - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, sw - 1);
                double fx = sx - x0;
                int d = ((y + oy) * tw + (x + ox)) * 4;
                for (int c = 0; c < 4; c++)
                {
                    double top = src[(y0 * sw + x0) * 4 + c] * (1 - fx) + src[(y0 * sw + x1) * 4 + c] * fx;
                    double bot = src[(y1 * sw + x0) * 4 + c] * (1 - fx) + src[(y1 * sw + x1) * 4 + c] * fx;
                    double v = top * (1 - fy) + bot * fy;
                    // Composite over the background so transparent logos sit on the board colour.
                    dst[d + c] = (byte)Math.Round(v);
                }
                byte a = dst[d + 3];
                if (a < 255)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        byte bgc = c == 0 ? bg.r : c == 1 ? bg.g : bg.b;
                        dst[d + c] = (byte)Math.Round((dst[d + c] * a + bgc * (255 - a)) / 255.0);
                    }
                    dst[d + 3] = 255;
                }
            }
        }
        return dst;
    }

    /// <summary>Parses "#RRGGBB"; otherwise returns the colour of the image's top-left pixel (opaque).</summary>
    public static (byte r, byte g, byte b, byte a) Background(string spec, byte[] src, int sw, int sh)
    {
        if (!string.IsNullOrEmpty(spec) && spec.StartsWith("#") && spec.Length == 7 &&
            int.TryParse(spec.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            return ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        if (src == null || src.Length < 4) return (255, 255, 255, 255);
        int i = ((sh - 1) * sw) * 4; // top-left (rows are bottom-up)
        return src[i + 3] < 128 ? ((byte)255, (byte)255, (byte)255, (byte)255) : (src[i], src[i + 1], src[i + 2], (byte)255);
    }

    /// <summary>True when the aspect ratios differ by more than 2% (small differences are just stretched).</summary>
    public static bool NeedsLetterbox(int sw, int sh, int tw, int th) =>
        Math.Abs((double)sw / sh - (double)tw / th) / ((double)tw / th) > 0.02;
}
