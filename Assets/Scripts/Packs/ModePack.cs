using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StarPlan
{
    public enum ModePick { Choose, Random }
    public enum ModeWin { Crystal, Kills, Time }

    public sealed class ModePack : ContentPack
    {
        readonly CnsDocument rules;

        public string Description { get; }
        public string CoverPath { get; }
        public IReadOnlyList<string> AllowedMapIds { get; }
        public string MapTag { get; }
        public ModePick Pick { get; }
        public ModeWin Win { get; }
        public int KillLimit { get; }
        public float TimeLimit { get; }

        ModePack(string id, string name, int format, CnsDocument document, string packageRoot, string cover,
            IReadOnlyList<string> allowedMaps, string tag, ModePick pick, ModeWin win, int kills, float time)
            : base(id, name, format, document.File, packageRoot)
        {
            Description = document.Get("Info", "desc").Value ?? "";
            CoverPath = cover;
            AllowedMapIds = allowedMaps;
            MapTag = tag;
            Pick = pick;
            Win = win;
            KillLimit = kills;
            TimeLimit = time;
            if (document.Find("Rules") != null) rules = document;
        }

        public bool CanUseMap(MapPack map) => map != null &&
            (AllowedMapIds.Count == 0 || AllowedMapIds.Contains(map.Id, PackFiles.NameComparer)) &&
            (MapTag == null || map.Tags.Contains(MapTag, PackFiles.NameComparer));

        internal MatchRulesData ApplyRules(MatchRulesData mapRules) =>
            rules == null ? mapRules : MatchMapReader.ReadRules(rules, mapRules);

        internal static ModePack Read(CnsDocument document, string id, string name, int format, string packageRoot, string cover)
        {
            var pick = MatchMapReader.Choice(document, document.Get("Pick", "mode"), ModePick.Choose, "choose 或 random");
            var win = MatchMapReader.Choice(document, document.Get("Win", "by"), ModeWin.Crystal, "crystal、kills 或 time");
            int kills = 0;
            float time = 0;
            if (win == ModeWin.Kills)
            {
                var field = document.Get("Win", "kills");
                if (!int.TryParse(field.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out kills) || kills <= 0)
                    throw document.Error(field.Line, "[Win] kills 须为正整数");
            }
            if (win == ModeWin.Time)
            {
                var field = document.Get("Win", "time");
                if (!float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out time) ||
                    time <= 0 || float.IsInfinity(time) || float.IsNaN(time))
                    throw document.Error(field.Line, "[Win] time 须为正数（秒）");
            }

            // Validate with the same rule parser during catalog loading, before the mode can be selected.
            if (document.Find("Rules") != null) MatchMapReader.ReadRules(document);
            string tag = document.Get("Maps", "tag").Value;
            return new ModePack(id, name, format, document, packageRoot, cover,
                ReadList(document.Get("Maps", "allow")), string.IsNullOrWhiteSpace(tag) ? null : tag,
                pick, win, kills, time);
        }

        internal static IReadOnlyList<string> ReadList(CnsDocument.Field field) => string.IsNullOrWhiteSpace(field.Value)
            ? Array.Empty<string>()
            : Array.AsReadOnly(field.Value.Split(',').Select(part => part.Trim()).Where(part => part.Length > 0)
                .Distinct(PackFiles.NameComparer).ToArray());
    }
}
