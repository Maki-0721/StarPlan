using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StarPlan
{
    // The readers still decide what loads. These field lists let an author see
    // spelling and independent value errors even when the reader stops early.
    internal static class PackCheckFields
    {
        static readonly StringComparer Names = PackFiles.NameComparer;
        static readonly string[] Stats =
        {
            "maxHealth", "maxMana", "physicalAttack", "magicAttack", "moveSpeed", "attackSpeed", "attackRange",
            "armor", "magicResist", "healthRegen", "manaRegen", "physicalPenetration", "magicPenetration",
            "armorPen", "armorPenPercent", "magicPen", "magicPenPercent", "criticalChance", "criticalDamage",
            "cooldownReduction", "lifeSteal", "spellVamp", "damageTaken", "outgoingDamage", "physicalDamageTaken", "magicDamageTaken", "minHealth"
        };
        const string Meta = "id name format";
        const string Defense = "armor magicResist damageTaken physicalDamageTaken magicDamageTaken minHealth immune";
        const string Skill = "state aim range width radius target unitType cooldown cost condition castWhileControlled name desc icon";
        const string Effect = "type trigger chance delay repeat target unitType amount scale multiplier damage time speed range width " +
            "radius length interval count distance arc add set mul level onHit onDamage onKill onDeath onEnter onExit onEnd inside " +
            "kind pierce homing shape follow position direction status on slot unit state attack skill stat var anim " +
            "vfx vfxColor vfxAttach propAnim vfxTexture prop sound soundPitch soundVolume";
        const string Item = "id name icon price stack recipe tier desc";
        const string Model = "scale material hide weaponNode yaw portraitYaw";

        static readonly Dictionary<string, string> Character = Create(
            ("Role", "role"), ("Portrait", "splash splashFocus"), ("Model", Model),
            ("Animation", "idle run attack shoot slash cast skill1 skill2 skill3 skill4 hit death"),
            ("Defense", Defense), ("Skill", Skill), ("Attack", Skill),
            ("State", "effects time anim idle run show hide name desc icon " + Defense),
            ("Effect", Effect + " " + string.Join(" ", BattleVfxSpec.Numbers)),
            ("Summon", "model ai " + string.Join(" ", Stats)), ("Item", Item + " " + string.Join(" ", Stats)),
            ("Active", Skill + " effects " + Effect + " " + string.Join(" ", BattleVfxSpec.Numbers)),
            ("Passive", "effects " + Effect + " " + string.Join(" ", BattleVfxSpec.Numbers)),
            // 装备附伤与法力护盾（第 10.7 节）；读取在 ShopReader，检查器原先漏登记。
            ("Proc", "kind damage amount cooldown window group"),
            ("ManaGuard", "absorb reserve conversion returnRate"));

        static readonly Dictionary<string, string> Map = Create(
            ("Spawn", "teamA teamB"), ("Crystal", "teamA teamB health unit teamAUnit teamBUnit"),
            ("Camera", "min max yaw"), ("Shop", "radius"), ("Light", "preset skybox"), ("Flow", "node speed"),
            ("Music", "track"), ("Box", "center size walkable"), ("Model", "unitScale"),
            ("Rules", "startGold goldPerSecond maxLevel expTable heroKillGold heroKillExp heroSight assistWindow laneExperienceRange " +
                "fountainHealPercent fountainManaPercent fountainHealPerSecond fountainManaPerSecond fountainRadiusA fountainRadiusB " +
                "timedExp timedExpInterval laneExpShare respawn"),
            ("Lane", "path"), ("Wave", "lanes units first interval spawnDistance spacing"),
            ("WaveVariant", "units teamA teamB every when enemyStructureDestroyed"),
            ("Tower", "unit team position yaw protectsCrystal waveDefense lane visualWidth"),
            ("Camp", "position monsters positions yaw firstSpawn respawn"), ("Brush", "rects"));

        static readonly Dictionary<string, string> Unit = Create(
            ("Model", "scale teamGlow sharedModel"), ("Skill", Skill + " trigger damage"), ("Range", "sight attack leash"),
            ("Motion", "bob period sway runLean attackLean attackCrouch attackLunge"),
            ("AttackVisual", "launch impact arc flight"),
            ("AI", "mode target helpCamp returnHeal"),
            ("Reward", "gold exp goldGrowth goldCap teamGold teamExp teamGoldGrowth teamGoldCap teamEffect killerEffect"));

        static readonly Dictionary<string, string> Ai = Create(
            ("Behavior", "vision keepDistance retreatHealth dodge"), ("Strategy", "helpLane helpRange farm push objective"),
            ("SkillOrder", "order"), ("Build", "items"), ("Combo", "use trigger flankStatus flankSeconds"),
            ("UseWhen", "Q W E R"),
            ("Support", "slot healthPercent minInjured urgentPercent"));

        static readonly Dictionary<string, string> Mode = Create(
            ("Maps", "allow tag"), ("Pick", "mode"), ("Win", "by kills time"));

        static readonly HashSet<string> NamedSections = new HashSet<string>(
            "State Effect Skill Attack Summon Item Active Passive Proc ManaGuard Box Lane Tower Camp Brush Wave Combo Element Desktop".Split(' '), Names);
        const string Layout = "anchor x y w h fontSize visible text textColor color image";

        internal static string Group(string section)
        {
            int space = section.IndexOf(' ');
            if (space < 0) return section;
            string head = section.Substring(0, space);
            return Names.Equals(head, "Wave") ? "WaveVariant" : NamedSections.Contains(head) ? head : section;
        }

        // Null means the section permits user-defined keys, such as lane seats or texture names.
        // An empty list means the section itself is unknown.
        internal static string[] Known(CnsDocument document, string kind, string group)
        {
            bool Is(string name) => Names.Equals(group, name);
            string keys = null;
            if (Is("Info"))
            {
                keys = kind switch
                {
                    "hero" => Meta + " model portrait attack state",
                    "skin" => "name model portrait",
                    "map" => Meta + " scene collision tags",
                    "unit" => Meta + " kind model modelScale modelYaw waveAdvance attack state",
                    "mode" => Meta + " desc cover",
                    "equipment" => Meta + " " + Item,
                    _ => Meta
                };
            }
            else if (kind == "map" && (Is("Seat") || Is("Position") || Is("Spawn teamA") || Is("Spawn teamB"))) return null;
            else if (kind == "layout")
            {
                if (Is("Element") || Is("Desktop")) keys = Layout;
            }
            else if (kind == "ai")
            {
                if (Is("Difficulty"))
                    return new[] { "levels" }.Concat(List(document.Get("Difficulty", "levels").Value)
                        .SelectMany(level => new[] { level + ".reaction", level + ".mistake" })).ToArray();
                Ai.TryGetValue(group, out keys);
            }
            else if (kind == "map") Map.TryGetValue(group, out keys);
            else if (kind == "mode")
            {
                if (!Mode.TryGetValue(group, out keys) && Is("Rules")) Map.TryGetValue(group, out keys);
            }
            else
            {
                if ((kind == "hero" || kind == "skin") && (Is("Texture") || Is("Sound") || Is("Vfx")) ||
                    kind != "skin" && Is("Var")) return null;
                if (kind != "skin" && (Is("Stats") || Is("Growth") || Is("GrowthCap"))) return Stats;
                if (kind != "unit" || !Unit.TryGetValue(group, out keys))
                {
                    if (kind != "skin" || Is("Model") || Is("Animation") || Is("Portrait")) Character.TryGetValue(group, out keys);
                }
            }
            return keys?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        }

        internal static IEnumerable<string> Required(string kind, string group)
        {
            if (kind == "hero" && Names.Equals(group, "Role")) return new[] { "role" };
            if (kind == "unit" && Names.Equals(group, "Info")) return new[] { "kind" };
            if (kind == "map")
            {
                if (Names.Equals(group, "Spawn") || Names.Equals(group, "Crystal")) return new[] { "teamA", "teamB" };
                if (Names.Equals(group, "Tower")) return new[] { "unit", "team", "position" };
                if (Names.Equals(group, "Camp")) return new[] { "position" };
                if (Names.Equals(group, "Lane")) return new[] { "path" };
                if (Names.Equals(group, "Brush")) return new[] { "rects" };
            }
            return Array.Empty<string>();
        }

        internal static string RangeProblem(string kind, string section, string key, string text)
        {
            section = section.ToLowerInvariant();
            key = key.ToLowerInvariant();
            string range = null;
            if (section == "info" && key == "format" && kind != "skin") range = "one";
            if (section == "info" || section == "item")
            {
                if (key == "price") range = "atLeastZeroInt";
                if (key == "stack") range = "atLeastOneInt";
                if (kind == "unit" && key == "modelscale") range = "positive";
            }
            if (section == "model" && (key == "scale" || key == "unitscale") ||
                section == "motion" && key == "period" ||
                section == "wave" && key == "interval" ||
                section == "camp" && key == "respawn" ||
                section == "rules" && key == "timedexpinterval" ||
                (section == "element" || section == "desktop") && (key == "w" || key == "h" || key == "fontsize")) range = "positive";
            if (section == "shop" && key == "radius") range = "nonnegative";
            if (section == "wavevariant" && key == "every" || section == "rules" && key == "maxlevel") range = "atLeastOneInt";
            if (section == "effect" || section == "active" || section == "passive")
            {
                if (key == "chance") range = "percent";
                if (key == "soundvolume") range = "unit";
                if (key == "soundpitch") range = "positive";
            }
            if (kind == "ai")
            {
                if (key.EndsWith(".mistake", StringComparison.Ordinal) || key == "retreathealth" || key == "dodge" ||
                    key == "helplane" || key == "farm" || key == "push" || key == "objective" ||
                    key == "healthpercent" || key == "urgentpercent") range = "percent";
                if (key.EndsWith(".reaction", StringComparison.Ordinal) || key == "keepdistance" || key == "helprange" ||
                    key == "mininjured" || key == "flankseconds") range = "nonnegative";
            }
            if (range == null && (section == "stats" || section == "growth" || section == "growthcap" ||
                section == "var" || section == "range" || section == "motion" ||
                section == "camera" && key == "yaw" || section == "flow" && key == "speed" ||
                section == "crystal" && key == "health" || section == "state" && key == "time"))
                range = "finite";
            if (range == null) return null;
            bool numeric = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) &&
                !float.IsInfinity(number) && !float.IsNaN(number);
            bool integer = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole);
            return range switch
            {
                "finite" => numeric ? null : "须为有限数字",
                "positive" => numeric && number > 0 ? null : "须为大于 0 的有限数字",
                "nonnegative" => numeric && number >= 0 ? null : "须为非负的有限数字",
                "percent" => numeric && number >= 0 && number <= 100 ? null : "须为 0–100 的数字",
                "unit" => numeric && number >= 0 && number <= 1 ? null : "须为 0–1 的数字",
                "atLeastZeroInt" => integer && whole >= 0 ? null : "须为非负整数",
                "atLeastOneInt" => integer && whole >= 1 ? null : "须为正整数",
                _ => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int version) && version == 1 ? null : "须为 1"
            };
        }

        internal static string Suggest(string wrong, string[] known)
        {
            string best = null;
            int minimum = Math.Max(1, Math.Min(3, (wrong.Length + 1) / 3));
            foreach (string key in known)
            {
                int distance = Distance(wrong.ToLowerInvariant(), key.ToLowerInvariant());
                if (distance > minimum || distance == minimum && best != null) continue;
                minimum = distance;
                best = key;
            }
            return best;
        }

        static int Distance(string left, string right)
        {
            var costs = new int[left.Length + 1, right.Length + 1];
            for (int x = 0; x <= left.Length; x++) costs[x, 0] = x;
            for (int y = 0; y <= right.Length; y++) costs[0, y] = y;
            for (int x = 1; x <= left.Length; x++)
            for (int y = 1; y <= right.Length; y++)
            {
                int changed = left[x - 1] == right[y - 1] ? 0 : 1;
                costs[x, y] = Math.Min(costs[x - 1, y - 1] + changed, Math.Min(costs[x, y - 1], costs[x - 1, y]) + 1);
                if (x > 1 && y > 1 && left[x - 1] == right[y - 2] && left[x - 2] == right[y - 1])
                    costs[x, y] = Math.Min(costs[x, y], costs[x - 2, y - 2] + 1);
            }
            return costs[left.Length, right.Length];
        }

        internal static IEnumerable<string> List(string value) => string.IsNullOrWhiteSpace(value) ? Array.Empty<string>() :
            value.Split(',').Select(item => item.Trim()).Where(item => item.Length > 0);

        static Dictionary<string, string> Create(params (string Group, string Keys)[] sets) =>
            sets.ToDictionary(set => set.Group, set => set.Keys, Names);
    }
}
