// Authors: Turtle-12 & SlyVitality
// One small JSON file per finished run. Stored under the game's persistent data folder, in its own
// subfolder, so it stays out of the Steam cloud save folder. The game's own run history is in
// binary save slots, so these files sit beside it rather than inside it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using UnityEngine;

namespace DamageTracker
{
    internal static class History
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string Dir => Path.Combine(Application.persistentDataPath, "DamageTracker", "runs");

        public static void Save(Run r)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(Path.Combine(Dir, "run-" + r.Id + ".json"), Write(r));
                var files = Directory.GetFiles(Dir, "run-*.json");
                Array.Sort(files, StringComparer.Ordinal);
                for (int i = 0; i < files.Length - Settings.KeepRuns.Value; i++) File.Delete(files[i]);
            }
            catch (Exception e) { Plugin.L.LogWarning("Could not save run: " + e.Message); }
        }

        // Newest first.
        public static List<Run> LoadAll()
        {
            var list = new List<Run>();
            try
            {
                if (Directory.Exists(Dir))
                {
                    var files = Directory.GetFiles(Dir, "run-*.json");
                    Array.Sort(files, StringComparer.Ordinal);
                    for (int i = files.Length - 1; i >= 0; i--)
                    {
                        try { list.Add(Read(File.ReadAllText(files[i]))); }
                        catch (Exception e) { Plugin.L.LogWarning("Skipped " + Path.GetFileName(files[i]) + ": " + e.Message); }
                    }
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("Could not list runs: " + e.Message); }
            var last = Tracker.Last;
            if (last != null && !list.Exists(x => x.Id == last.Id)) list.Insert(0, last);
            return list;
        }

        private static string Write(Run r)
        {
            var sb = new StringBuilder(8192);
            sb.Append("{\"v\":1,\"id\":\"").Append(r.Id).Append("\",\"start\":\"").Append(r.Start.ToString("o", Inv)).Append('"');
            sb.Append(",\"dur\":").Append(r.Duration.ToString("0.0", Inv)).Append(",\"total\":").Append(r.Total.ToString("0", Inv));
            if (!string.IsNullOrEmpty(r.Mission)) sb.Append(",\"mis\":\"").Append(Esc(r.Mission)).Append('"');
            if (!string.IsNullOrEmpty(r.Biome)) sb.Append(",\"bio\":\"").Append(Esc(r.Biome)).Append('"');
            if (r.Hazard >= 0) sb.Append(",\"hz\":").Append(r.Hazard);
            if (r.EnvTotal > 0) sb.Append(",\"env\":").Append(r.EnvTotal.ToString("0", Inv));
            if (r.Resumed) sb.Append(",\"rs\":1");
            if (r.Result >= 0) sb.Append(",\"res\":").Append(r.Result);
            sb.Append(",\"threat\":").Append(r.MaxThreat).Append(",\"rolls\":").Append(r.Rolls).Append(",\"crits\":").Append(r.Crits).Append(",\"supers\":").Append(r.Supers).Append(",\"chs\":").Append(r.ChanceSum.ToString("0.###", Inv));
            sb.Append(",\"stat\":"); Arr(sb, r.StatusGlobal);
            sb.Append(",\"sp\":"); Arr(sb, r.Spread);
            sb.Append(",\"fz\":").Append(r.Frozen.ToString("0", Inv));
            if (r.Stats != null) WriteStats(sb, r.Stats);
            sb.Append(",\"sources\":[");
            for (int i = 0; i < r.Sources.Count; i++)
            {
                var s = r.Sources[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"n\":\"").Append(Esc(s.Name)).Append("\",\"k\":").Append((int)s.Kind).Append(",\"c\":\"#").Append(ColorUtility.ToHtmlStringRGB(s.Color)).Append('"');
                sb.Append(",\"t\":").Append(s.Total.ToString("0", Inv)).Append(",\"d\":").Append(s.Dps.ToString("0.0", Inv));
                sb.Append(",\"h\":").Append(s.Hits).Append(",\"cr\":").Append(s.Crits).Append(",\"su\":").Append(s.Supers);
                sb.Append(",\"sk\":").Append(s.Stacks.ToString("0", Inv)).Append(",\"st\":"); Arr(sb, s.Status);
                sb.Append(",\"ty\":"); Arr(sb, s.Dmg);
                if (s.Parts != null && s.Parts.Count > 0)
                {
                    sb.Append(",\"pa\":{");
                    bool first = true;
                    foreach (var p in s.Parts)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        sb.Append('"').Append(Esc(p.Key)).Append("\":").Append(p.Value.ToString("0", Inv));
                    }
                    sb.Append('}');
                }
                sb.Append(",\"fz\":").Append(s.Frozen.ToString("0", Inv)).Append('}');
            }
            sb.Append("],\"samples\":[");
            for (int i = 0; i < r.Samples.Count; i++)
            {
                var s = r.Samples[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"t\":").Append(s.T.ToString("0.0", Inv)).Append(",\"dp\":").Append(s.Depth).Append(",\"th\":").Append(s.Threat);
                if (s.Hp >= 0) sb.Append(",\"hp\":").Append(s.Hp.ToString("0.###", Inv));
                if (s.Gold >= 0) sb.Append(",\"g\":").Append(s.Gold);
                if (s.Nitra >= 0) sb.Append(",\"n\":").Append(s.Nitra);
                sb.Append(",\"c\":"); Arr(sb, s.Cum); sb.Append(",\"s\":"); Arr(sb, s.Stat); sb.Append('}');
            }
            sb.Append("],\"events\":[");
            for (int i = 0; i < r.Events.Count; i++)
            {
                var e = r.Events[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"t\":").Append(e.T.ToString("0.0", Inv)).Append(",\"k\":\"").Append(Esc(e.Kind)).Append("\",\"x\":\"").Append(Esc(e.Text)).Append("\"}");
            }
            return sb.Append("]}").ToString();
        }

        private static void WriteStats(StringBuilder sb, RunStats p)
        {
            sb.Append(",\"ps\":{\"tk\":").Append(p.Taken.ToString("0", Inv)).Append(",\"hn\":").Append(p.HitsTaken)
              .Append(",\"hl\":").Append(p.Healed.ToString("0", Inv)).Append(",\"rg\":").Append(p.Regen.ToString("0", Inv)).Append(",\"oh\":").Append(p.Overheal.ToString("0", Inv))
              .Append(",\"ar\":").Append(p.Armor.ToString("0", Inv)).Append(",\"dg\":").Append(p.Dodged).Append(",\"dd\":").Append(p.DodgedDmg.ToString("0", Inv))
              .Append(",\"bh\":").Append(p.BigHit.ToString("0", Inv)).Append(",\"bhb\":\"").Append(Esc(p.BigHitBy)).Append("\",\"bha\":").Append(p.BigHitAt.ToString("0.0", Inv))
              .Append(",\"bt\":").Append(p.BigTaken.ToString("0", Inv)).Append(",\"btb\":\"").Append(Esc(p.BigTakenBy)).Append("\",\"bta\":").Append(p.BigTakenAt.ToString("0.0", Inv))
              .Append(",\"lb\":").Append(p.Lootbugs).Append(",\"gl\":").Append(p.Golden).Append(",\"ex\":").Append(p.Baited).Append(",\"exo\":").Append(p.Exploded)
              .Append(",\"lo\":").Append(p.LowHp.ToString("0.###", Inv)).Append(",\"loa\":").Append(p.LowHpAt.ToString("0.0", Inv))
              .Append(",\"ok\":").Append(p.Overkill.ToString("0", Inv))
              .Append(",\"au\":").Append(p.Gold.ToString("0", Inv)).Append(",\"ni\":").Append(p.Nitra.ToString("0", Inv)).Append(",\"by\":{");
            bool first = true;
            foreach (var kv in p.TakenBy)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(Esc(kv.Key)).Append("\":").Append(kv.Value.ToString("0", Inv));
            }
            sb.Append("},\"bf\":[");
            for (int i = 0; i < p.Bosses.Count; i++)
            {
                var b = p.Bosses[i];
                if (i > 0) sb.Append(',');
                sb.Append('[').Append(b.Depth).Append(',').Append(b.Start.ToString("0.0", Inv)).Append(',').Append(b.End.ToString("0.0", Inv)).Append(']');
            }
            sb.Append("]}");
        }

        private static RunStats ReadStats(JsonElement e)
        {
            double D(string k) => e.TryGetProperty(k, out var v) ? v.GetDouble() : 0;
            long L(string k) => e.TryGetProperty(k, out var v) ? v.GetInt64() : 0;
            string S(string k) => e.TryGetProperty(k, out var v) ? v.GetString() ?? "" : "";
            var p = new RunStats
            {
                Taken = D("tk"), HitsTaken = L("hn"), Healed = D("hl"), Regen = D("rg"), Overheal = D("oh"), Armor = D("ar"), Dodged = L("dg"), DodgedDmg = D("dd"),
                BigHit = D("bh"), BigHitBy = S("bhb"), BigHitAt = (float)D("bha"), BigTaken = D("bt"), BigTakenBy = S("btb"), BigTakenAt = (float)D("bta"),
                Lootbugs = L("lb"), Golden = L("gl"), Baited = L("ex"), Exploded = L("exo"), Gold = D("au"), Nitra = D("ni"), Overkill = D("ok"),
                LowHp = e.TryGetProperty("lo", out var lo) ? (float)lo.GetDouble() : 1f, LowHpAt = (float)D("loa")
            };
            if (e.TryGetProperty("by", out var by)) foreach (var kv in by.EnumerateObject()) p.TakenBy[kv.Name] = kv.Value.GetDouble();
            if (e.TryGetProperty("bf", out var bf))
                foreach (var b in bf.EnumerateArray())
                    p.Bosses.Add(new BossFight { Depth = b[0].GetInt32(), Start = (float)b[1].GetDouble(), End = (float)b[2].GetDouble() });
            return p;
        }

        private static void Arr(StringBuilder sb, double[] a)
        {
            sb.Append('[');
            for (int i = 0; i < a.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(a[i].ToString("0", Inv));
            }
            sb.Append(']');
        }

        private static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        private static Run Read(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var e = doc.RootElement;
            var r = new Run
            {
                Id = e.GetProperty("id").GetString(),
                Start = DateTime.Parse(e.GetProperty("start").GetString(), Inv, DateTimeStyles.RoundtripKind),
                Duration = (float)e.GetProperty("dur").GetDouble(),
                Total = e.GetProperty("total").GetDouble(),
                MaxThreat = e.GetProperty("threat").GetInt32(),
                Rolls = e.GetProperty("rolls").GetInt64(),
                Crits = e.GetProperty("crits").GetInt64(),
                Supers = e.GetProperty("supers").GetInt64()
            };
            if (e.TryGetProperty("chs", out var chs)) r.ChanceSum = chs.GetDouble();
            if (e.TryGetProperty("mis", out var mis)) r.Mission = mis.GetString();
            if (e.TryGetProperty("bio", out var bio)) r.Biome = bio.GetString();
            if (e.TryGetProperty("hz", out var hz)) r.Hazard = hz.GetInt32();
            if (e.TryGetProperty("env", out var env)) r.EnvTotal = env.GetDouble();
            r.Resumed = e.TryGetProperty("rs", out var rs) && rs.GetInt32() == 1;
            if (e.TryGetProperty("res", out var res)) r.Result = res.GetInt32();
            Fill(e.GetProperty("stat"), r.StatusGlobal);
            if (e.TryGetProperty("sp", out var sp)) Fill(sp, r.Spread);
            // Runs saved before frozen was counted on its own kept it as the seventh status.
            r.Frozen = e.TryGetProperty("fz", out var fz) ? fz.GetDouble() : r.StatusGlobal[6];
            if (e.TryGetProperty("ps", out var ps)) r.Stats = ReadStats(ps);
            foreach (var s in e.GetProperty("sources").EnumerateArray())
            {
                ColorUtility.TryParseHtmlString(s.GetProperty("c").GetString(), out var col);
                var rec = new SourceRec
                {
                    Name = Names.Game(s.GetProperty("n").GetString()), Kind = (Kind)s.GetProperty("k").GetInt32(), Color = col, Type = Names.TypeFromColor(col),
                    Total = s.GetProperty("t").GetDouble(), Dps = s.GetProperty("d").GetDouble(),
                    Hits = s.GetProperty("h").GetInt64(), Crits = s.GetProperty("cr").GetInt64(), Supers = s.GetProperty("su").GetInt64(),
                    Stacks = s.GetProperty("sk").GetDouble()
                };
                Fill(s.GetProperty("st"), rec.Status);
                if (s.TryGetProperty("ty", out var ty)) Fill(ty, rec.Dmg);
                if (s.TryGetProperty("pa", out var pa))
                {
                    rec.Parts = new Dictionary<string, double>();
                    foreach (var p in pa.EnumerateObject()) rec.Parts[Names.Game(p.Name)] = p.Value.GetDouble();
                }
                rec.Frozen = s.TryGetProperty("fz", out var sfz) ? sfz.GetDouble() : rec.Status[6];
                r.Sources.Add(rec);
            }
            foreach (var s in e.GetProperty("samples").EnumerateArray())
            {
                var c = s.GetProperty("c");
                var smp = new Sample
                {
                    T = (float)s.GetProperty("t").GetDouble(), Depth = s.GetProperty("dp").GetInt32(), Threat = s.GetProperty("th").GetInt32(),
                    Cum = new double[c.GetArrayLength()], Stat = new double[7]
                };
                Fill(c, smp.Cum);
                if (s.TryGetProperty("hp", out var hp)) smp.Hp = (float)hp.GetDouble();
                if (s.TryGetProperty("g", out var g)) smp.Gold = g.GetInt32();
                if (s.TryGetProperty("n", out var ni)) smp.Nitra = ni.GetInt32();
                Fill(s.GetProperty("s"), smp.Stat);
                r.Samples.Add(smp);
            }
            foreach (var v in e.GetProperty("events").EnumerateArray())
                r.Events.Add(new Ev { T = (float)v.GetProperty("t").GetDouble(), Kind = v.GetProperty("k").GetString(), Text = v.GetProperty("x").GetString() });
            return r;
        }

        private static void Fill(JsonElement a, double[] into)
        {
            int i = 0;
            foreach (var v in a.EnumerateArray())
            {
                if (i >= into.Length) break;
                into[i++] = v.GetDouble();
            }
        }
    }
}
