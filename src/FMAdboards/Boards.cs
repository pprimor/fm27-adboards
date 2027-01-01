using System;
using System.IO;
using System.Linq;
using System.Text;
using FM.Graphics.StadiumBuilder;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;
using SCG = System.Collections.Generic;

namespace FMAdboards;

/// <summary>Unity-side work: swapping textures in the game's list, loading pack images, dumping templates.</summary>
internal static class Boards
{
    // Textures we created, so we can tell our boards from the game's.
    static readonly SCG.HashSet<IntPtr> Ours = new();
    // The game's own textures per list, so a list we already changed can be put back if a later match has no pack.
    static readonly SCG.Dictionary<IntPtr, Texture2D[]> OriginalsByList = new();
    // Loaded pack images, keyed by file + target size + modified time.
    static readonly SCG.Dictionary<string, Texture2D> Cache = new();
    static readonly SCG.HashSet<string> Dumped = new();
    // Problems with weights or competition.json already logged, so each is reported once per game session.
    static readonly SCG.HashSet<string> ProblemsWarned = new();

    // The current match's choice, made for the stand boards and reused for the pitch-side boards that are set up after them.
    static Selection _sel;
    static int _seed;
    // Boards filled since the game started: each match continues the sets from here, so every image gets its turn.
    static readonly TurnCounter Turns = new();

    // Set when a pack covers the coming match, so the game builds printed touchline boards instead of video ones.
    internal static bool SuppressVideo;
    // Logged once per match when the game's video ad changes are skipped (see AdboardPatches.BeforeOnAdChanged).
    internal static bool VideoBlockLogged;

    // Which steps the game has run for the current match, so the log shows the order and anything skipped.
    static bool _matchStarted, _standsDone, _pitchDone;

    /// <summary>True once the current match's touchline boards have been handled (by either hook).</summary>
    internal static bool PitchDone => _pitchDone;

    /// <summary>
    /// Called when the match details arrive, before any boards are built. Chooses the match's images here,
    /// so the touchline boards can use them even if the game sets those up before the stand boards.
    /// Returns true if a pack covers the match.
    /// </summary>
    internal static bool BeginMatch(MatchContext ctx)
    {
        if (_matchStarted && _sel != null && !_pitchDone && Plugin.PitchSide.Value)
            Plugin.Log.LogWarning("[pitch] The last match never set up its touchline boards (neither SetupBoards nor " +
                                  "AllAdsLoaded reached the plugin), so they kept the game's own images.");

        _matchStarted = true; _standsDone = false; _pitchDone = false; VideoBlockLogged = false;
        var packs = PackLibrary.Load(PacksDir(), null);
        _sel = packs.Count == 0 ? null : PackLibrary.Resolve(packs, ctx);
        _seed = HashCode.Combine(ctx.TeamId, ctx.CompetitionId, DateTime.Now.Ticks);
        Plugin.Log.LogInfo($"Match details: {ctx} · " + (_sel != null ? $"using {_sel.Describe()}" : "no pack matches"));
        return _sel != null;
    }

    internal static string PacksDir() =>
        string.IsNullOrWhiteSpace(Plugin.PacksPath.Value) ? Path.Combine(Plugin.PluginDir, "packs") : Plugin.PacksPath.Value;

    internal static void Apply(Il2CppGeneric.IList<Texture2D> list, MatchContext ctx, AdboardsGenerator gen)
    {
        int count = list.Cast<Il2CppGeneric.ICollection<Texture2D>>().Count;
        var current = new Texture2D[count];
        for (int i = 0; i < count; i++) current[i] = list[i];

        // If this list still holds our textures from an earlier match, start again from the game's own.
        var listPtr = list.Pointer;
        Texture2D[] originals;
        if (current.Any(t => t != null && Ours.Contains(t.Pointer)) &&
            OriginalsByList.TryGetValue(listPtr, out var saved) && saved.Length == count)
            originals = saved;
        else
            OriginalsByList[listPtr] = originals = current;

        var size = originals.FirstOrDefault(t => t != null);
        Plugin.Log.LogInfo($"Match: {ctx} · {count} static boards" +
                           (size != null ? $" of {size.width}x{size.height}" : "") +
                           $" · animated={gen.UseAnimatedAds}");

        if (Plugin.DumpTemplates.Value) DumpTemplates(originals, gen);

        var packs = PackLibrary.Load(PacksDir(), Plugin.Log.LogWarning);
        var sel = packs.Count == 0 ? null : PackLibrary.Resolve(packs, ctx);
        if (!_matchStarted) _seed = HashCode.Combine(ctx.TeamId, ctx.CompetitionId, DateTime.Now.Ticks);
        _sel = sel;
        _standsDone = true;
        if (sel == null)
        {
            Restore(list, originals);
            Plugin.Log.LogInfo(packs.Count == 0
                ? "No packs installed; the game's own boards are used."
                : "No pack matches this match; the game's own boards are used.");
            return;
        }

        foreach (var problem in sel.Problems())
            if (ProblemsWarned.Add(problem)) Plugin.Log.LogWarning(problem);

        if (Plugin.ReplaceVideoBoards.Value && Plugin.PitchSide.Value && gen.UseAnimatedAds)
        {
            gen.UseAnimatedAds = false;
            Plugin.Log.LogInfo("Switched this ground's touchline video ads to printed boards so the pack can use them.");
        }

        Plugin.Log.LogInfo($"Rows: {sel.DescribeRows(Plugin.MixTeamShare.Value)}");
        int share = sel.TeamShare(BoardRow.Stands, Plugin.MixTeamShare.Value);
        var plan = SlotFiller.Fill(sel, count, share, Plugin.Shuffle.Value, _seed, Turns.Take(sel, BoardRow.Stands, count));

        int applied = 0;
        for (int i = 0; i < count; i++)
        {
            var orig = originals[i];
            var tex = Load(plan[i], orig, sel.Pack.Background);
            if (tex == null) { list[i] = orig; continue; }
            list[i] = tex;
            applied++;
        }
        Plugin.Log.LogInfo($"Applied {applied}/{count} boards from {sel.Describe()}.");
    }

    /// <summary>
    /// Pitch-side boards: one material per board piece, showing game textures in _BaseMap and _AdTexture2.
    /// The ads run as a continuous strip across the pieces, so an ad that straddles a join is drawn half by
    /// each piece. The game reuses a few textures along the whole strip, so the ads are numbered by position
    /// (TouchlineStrip) and each gets its own image, with no image next to itself; both halves of a straddling
    /// ad get the same one. The images continue the plan after the stand boards, so the two rows differ.
    /// </summary>
    internal static void ApplyPitchSide(Il2CppGeneric.List<Material> mats, string source)
    {
        _pitchDone = true;
        int count = mats?.Count ?? 0;
        Plugin.Log.LogInfo($"[pitch] {source}: {count} board materials · match details seen={_matchStarted} · " +
                           $"stand boards done={_standsDone}");
        if (!Plugin.PitchSide.Value) { Plugin.Log.LogInfo("[pitch] PitchSide is off in the config; touchline left alone."); return; }
        if (_sel == null) { Plugin.Log.LogInfo("[pitch] No pack covers this match; touchline left alone."); return; }
        if (count == 0) { Plugin.Log.LogWarning("[pitch] The game passed no touchline materials; nothing to replace."); return; }
        int n = count;
        int baseId = Shader.PropertyToID("_BaseMap"), twoId = Shader.PropertyToID("_AdTexture2");

        // The game's distinct textures, in first-use order.
        var distinct = new SCG.List<IntPtr>();
        var names = new SCG.List<string>();
        int noProps = 0, video = 0;
        for (int i = 0; i < n; i++)
        {
            var m = mats[i];
            if (m == null || (!m.HasProperty(baseId) && !m.HasProperty(twoId))) { noProps++; continue; }
            foreach (var id in new[] { baseId, twoId })
            {
                var t = m.HasProperty(id) ? m.GetTexture(id) : null;
                if (t == null || Ours.Contains(t.Pointer) || distinct.Contains(t.Pointer)) continue;
                if (t.TryCast<Texture2D>() == null) { video++; continue; } // a render texture: video boards
                distinct.Add(t.Pointer); names.Add(t.name);
            }
        }
        if (noProps > 0)
            Plugin.Log.LogWarning($"[pitch] {noProps}/{n} materials have neither _BaseMap nor _AdTexture2 " +
                                  $"(shader: {mats[0]?.shader?.name ?? "?"}); those boards are left alone.");
        if (video > 0)
            Plugin.Log.LogWarning($"[pitch] {video} touchline textures are video (render textures); those boards are left alone.");
        if (distinct.Count == 0)
        {
            Plugin.Log.LogWarning("[pitch] Found no printed touchline images to replace.");
            return;
        }

        // Number the ads along the strip, so each gets its own image (#6). If that fails, fall back to
        // one image per game texture, which keeps the joins matching but repeats the game's few textures.
        int[] baseSlot = new int[n], twoSlot = new int[n];
        int slots;
        bool strip = false;
        try
        {
            var pieces = new SCG.List<(long, long)>(n);
            int hasTwoId = AdboardsGenerator.s_hasTwoAdsProperty;
            for (int i = 0; i < n; i++)
            {
                var m = mats[i];
                // A piece that shows one ad keeps a stale second texture; it is not the next ad.
                bool one = m != null && m.HasProperty(hasTwoId) && m.GetFloat(hasTwoId) < 0.5f;
                pieces.Add((Key(m, baseId), one ? 0 : Key(m, twoId)));
            }
            var s = TouchlineStrip.Number(pieces);
            if (Plugin.DiagnosePitchSide.Value) LogStrip(mats, baseId, twoId, s);
            if (s.Ads == 0) throw new InvalidOperationException("no ads found along the strip");
            baseSlot = s.BaseSlot; twoSlot = s.TwoSlot; slots = s.Ads; strip = true;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[pitch] Could not follow the touchline strip ({e.Message}); " +
                                  "using one image per game texture instead.");
            for (int i = 0; i < n; i++)
            {
                baseSlot[i] = distinct.IndexOf((IntPtr)Key(mats[i], baseId));
                twoSlot[i] = distinct.IndexOf((IntPtr)Key(mats[i], twoId));
            }
            slots = distinct.Count;
        }

        int share = _sel.TeamShare(BoardRow.Touchline, Plugin.MixTeamShare.Value);
        // Continue after the stand boards (same seed, so a shuffled set keeps one order per match).
        var plan = SlotFiller.Fill(_sel, slots, share, Plugin.Shuffle.Value, _seed, Turns.Take(_sel, BoardRow.Touchline, slots));
        int repeats = 0;
        if (strip) plan = TouchlineStrip.AvoidRepeats(plan, out repeats);

        int applied = 0;
        for (int i = 0; i < n; i++)
        {
            var m = mats[i];
            if (m == null) continue;
            if (Swap(m, baseId, baseSlot[i], plan)) applied++;
            Swap(m, twoId, twoSlot[i], plan);
        }
        if (strip)
            Plugin.Log.LogInfo($"[pitch] Touchline strip: {slots} ads over {n} pieces, " +
                               $"{plan.Distinct().Count()} different images" +
                               (repeats > 0 ? $", {repeats} unavoidable repeats (one image is over half the set)" : "") +
                               ". Order: " + string.Join(", ", plan.Select(Path.GetFileNameWithoutExtension)));
        Plugin.Log.LogInfo($"Applied {applied}/{n} pitch-side boards ({distinct.Count} images: " +
                           string.Join(", ", names) + " replaced) from " + _sel.Describe() + ".");
    }

    /// <summary>Developer aid: each touchline piece's own game textures, shader layout values, and the slots we gave it.</summary>
    static void LogStrip(Il2CppGeneric.List<Material> mats, int baseId, int twoId, TouchlineStrip.Slots s)
    {
        try
        {
            string Name(Material m, int id) => m != null && m.HasProperty(id) ? m.GetTexture(id)?.name ?? "null" : "-";
            string F(Material m, int id) => m != null && m.HasProperty(id) ? m.GetFloat(id).ToString("0.###") : "-";
            var sb = new StringBuilder($"[diag] strip: {s.Ads} ads numbered over {mats.Count} pieces (piece: offset/indent/boardSize base | two -> slots)");
            for (int i = 0; i < mats.Count; i++)
            {
                var m = mats[i];
                sb.Append($"\n    [{i}] {F(m, AdboardsGenerator.s_offsetProperty)}/{F(m, AdboardsGenerator.s_indentProperty)}" +
                          $"/{F(m, AdboardsGenerator.s_boardSizeProperty)} {Name(m, baseId)} | {Name(m, twoId)} -> {s.BaseSlot[i]}/{s.TwoSlot[i]}");
            }
            Plugin.Log.LogInfo(sb.ToString());
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] strip: {e.Message}"); }
    }

    /// <summary>The game's printed texture in a material property, as a key (0 for none, video, or one of ours).</summary>
    static long Key(Material m, int prop)
    {
        if (m == null || !m.HasProperty(prop)) return 0;
        var t = m.GetTexture(prop);
        if (t == null || Ours.Contains(t.Pointer) || t.TryCast<Texture2D>() == null) return 0;
        return t.Pointer.ToInt64();
    }

    static bool Swap(Material m, int prop, int slot, SCG.List<string> plan)
    {
        if (slot < 0 || slot >= plan.Count || !m.HasProperty(prop)) return false;
        var orig = m.GetTexture(prop);
        if (orig == null || Ours.Contains(orig.Pointer)) return false;
        var path = plan[slot];
        var like = orig.TryCast<Texture2D>();
        if (like == null) return false; // a render texture: video boards, leave them alone
        if (Plugin.DumpTemplates.Value) DumpOne(like);
        var tex = Load(path, like, _sel.Pack.Background);
        if (tex == null) return false;
        m.SetTexture(prop, tex);
        return true;
    }

    static void DumpOne(Texture2D t)
    {
        try
        {
            if (Ours.Contains(t.Pointer)) return;
            var name = "pitch-" + (string.IsNullOrEmpty(t.name) ? $"{t.Pointer.ToInt64():x}" : t.name);
            foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            if (!Dumped.Add(name)) return;
            var dir = Path.Combine(Plugin.PluginDir, "templates");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), ReadBack(t));
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Could not save pitch-side template: {e.Message}"); }
    }

    static void Restore(Il2CppGeneric.IList<Texture2D> list, Texture2D[] originals)
    {
        for (int i = 0; i < originals.Length; i++)
            if (list[i]?.Pointer != originals[i]?.Pointer) list[i] = originals[i];
    }

    /// <summary>Loads a pack image sized to match the game's board texture it replaces. Null on any failure.</summary>
    static Texture2D Load(string path, Texture2D like, string background)
    {
        int tw = like != null ? like.width : 0, th = like != null ? like.height : 0;
        string key;
        try { key = $"{path}|{tw}x{th}|{File.GetLastWriteTimeUtc(path).Ticks}"; }
        catch { return null; }

        if (Cache.TryGetValue(key, out var cached))
        {
            if (cached != null && !cached.WasCollected && cached) return cached;
            Cache.Remove(key);
        }

        Texture2D tex = null;
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!ImageConversion.LoadImage(tex, bytes, false))
            {
                Plugin.Log.LogWarning($"Skipping '{path}': not a valid PNG/JPG.");
                UnityEngine.Object.Destroy(tex);
                return null;
            }

            if (tw > 0 && th > 0 && (tex.width != tw || tex.height != th))
            {
                Plugin.Log.LogWarning($"'{Path.GetFileName(path)}' is {tex.width}x{tex.height}; the board is {tw}x{th}. " +
                                      "Scaling it to fit (aspect ratio kept). Make it the board size for the sharpest result.");
                var fitted = Fit(tex, tw, th, background);
                UnityEngine.Object.Destroy(tex);
                tex = fitted;
            }

            tex.name = "FMAdboards:" + Path.GetFileName(path);
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (like != null)
            {
                tex.wrapMode = like.wrapMode;
                tex.filterMode = like.filterMode;
                tex.anisoLevel = Math.Max(like.anisoLevel, 4); // boards are seen at a grazing angle
            }
            tex.Apply(true, true);

            Cache[key] = tex;
            Ours.Add(tex.Pointer);
            return tex;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Skipping '{path}': {e.Message}");
            if (tex != null) UnityEngine.Object.Destroy(tex);
            return null;
        }
    }

    static Texture2D Fit(Texture2D src, int tw, int th, string background)
    {
        int sw = src.width, sh = src.height;
        var px = src.GetPixels32();
        var raw = new byte[sw * sh * 4];
        for (int i = 0; i < px.Length; i++)
        {
            var c = px[i];
            raw[i * 4] = c.r; raw[i * 4 + 1] = c.g; raw[i * 4 + 2] = c.b; raw[i * 4 + 3] = c.a;
        }

        var bg = ImageFit.Background(background, raw, sw, sh);
        var outRaw = ImageFit.Contain(raw, sw, sh, tw, th, bg);

        var outPx = new Il2CppStructArray<Color32>(tw * th);
        for (int i = 0; i < tw * th; i++)
            outPx[i] = new Color32(outRaw[i * 4], outRaw[i * 4 + 1], outRaw[i * 4 + 2], outRaw[i * 4 + 3]);

        var dst = new Texture2D(tw, th, TextureFormat.RGBA32, true);
        dst.SetPixels32(outPx);
        return dst;
    }

    /// <summary>Writes the game's original boards and a TEMPLATE.txt describing their size.</summary>
    static void DumpTemplates(Texture2D[] originals, AdboardsGenerator gen)
    {
        try
        {
            var dir = Path.Combine(Plugin.PluginDir, "templates");
            Directory.CreateDirectory(dir);
            int written = 0;
            var sizes = new SCG.SortedDictionary<string, int>();

            foreach (var t in originals)
            {
                if (t == null || Ours.Contains(t.Pointer)) continue;
                var sizeKey = $"{t.width}x{t.height}";
                sizes[sizeKey] = sizes.TryGetValue(sizeKey, out var n) ? n + 1 : 1;

                var name = string.IsNullOrEmpty(t.name) ? $"board-{t.Pointer.ToInt64():x}" : t.name;
                foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
                if (!Dumped.Add(name)) continue;

                File.WriteAllBytes(Path.Combine(dir, name + ".png"), ReadBack(t));
                written++;
            }

            var sb = new StringBuilder();
            sb.AppendLine("FM Adboards: board template");
            sb.AppendLine($"Written {DateTime.Now:yyyy-MM-dd HH:mm} by FM Adboards {Plugin.Build}.");
            sb.AppendLine();
            sb.AppendLine("Board image sizes seen (width x height in pixels : count):");
            foreach (var kv in sizes) sb.AppendLine($"  {kv.Key} : {kv.Value}");
            sb.AppendLine();
            sb.AppendLine($"Static ad size (game units)      : {gen.m_staticAdSize}");
            sb.AppendLine($"Static hoarding size (game units): {gen.m_staticHoardingSize}");
            sb.AppendLine($"Boards per match (TotalNumberOfStaticAds): {AdboardsGenerator.TotalNumberOfStaticAds}");
            sb.AppendLine();
            sb.AppendLine("Make your boards exactly this size, as PNG (or JPG), in the same orientation as the PNGs here.");
            sb.AppendLine("Other sizes work too: they are scaled to fit, keeping their aspect ratio.");
            File.WriteAllText(Path.Combine(dir, "TEMPLATE.txt"), sb.ToString());

            if (written > 0) Plugin.Log.LogInfo($"Saved {written} original boards and TEMPLATE.txt to {dir}");
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Could not save templates: {e}");
        }
    }

    /// <summary>PNG bytes of any texture, readable or not, via a render texture.</summary>
    internal static byte[] ReadBack(Texture src)
    {
        int w = src.width, h = src.height;
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var prev = RenderTexture.active;
        try
        {
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            copy.Apply();
            var px = copy.GetPixels32();
            UnityEngine.Object.Destroy(copy);
            var raw = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                var c = px[i];
                raw[i * 4] = c.r; raw[i * 4 + 1] = c.g; raw[i * 4 + 2] = c.b; raw[i * 4 + 3] = c.a;
            }
            return Png.Encode(raw, w, h);
        }
        finally
        {
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
