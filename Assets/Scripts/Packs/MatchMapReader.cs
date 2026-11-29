using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal static class MatchMapReader
    {
        const float UnitsPerMeter = 100f;
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        static readonly IReadOnlyList<string> AllRoles = Array.AsReadOnly(
            new[] { "marksman", "fighter", "mage", "jungle", "tank", "support", "assassin" });
        static readonly IReadOnlyList<float> DefaultExperience = Array.AsReadOnly(
            new float[] { 170, 380, 620, 900, 1220, 1580, 1980, 2420, 2900 });

        internal static MatchMapData Read(CnsDocument document, IEnumerable<MatchUnit> source,
            Action<CnsDocument, int, string> warn)
        {
            var units = new Dictionary<string, MatchUnit>(Names);
            var lanes = new List<MatchLane>();
            var towers = new List<MatchTower>();
            var camps = new List<MatchCamp>();
            var brushes = new List<MatchBrush>();
            bool enabled = document.Find("Rules") != null || document.Find("Seat") != null ||
                document.Find("Wave") != null;
            foreach (var section in document.Sections)
            {
                if (HasPrefix(section, "Lane"))
                    lanes.Add(new MatchLane { Id = Suffix(section), Path = Coordinates(document, Required(document, section, "path")) });
                else if (HasPrefix(section, "Tower")) enabled = true;
                else if (HasPrefix(section, "Camp")) enabled = true;
            }
            if (!enabled && lanes.Count == 0) return null;
            foreach (var unit in source)
            {
                if (units.ContainsKey(unit.Id))
                    warn(document, 1, "地图单位 ID 重复，已忽略后来读取的单位：" + unit.Id);
                else units.Add(unit.Id, unit);
            }
            foreach (var section in document.Sections)
            {
                try
                {
                    if (HasPrefix(section, "Tower"))
                    {
                        var tower = ReadTower(document, section, units);
                        towers.Add(tower);
                    }
                    else if (HasPrefix(section, "Camp"))
                        camps.Add(ReadCamp(document, section, units, warn));
                    else if (HasPrefix(section, "Brush"))
                        brushes.Add(ReadBrush(document, section));
                }
                catch (PackReadException error)
                {
                    warn(document, error.Line, error.Message + "，已忽略 [" + section.Name + "]");
                }
            }

            return new MatchMapData
            {
                Rules = ReadRules(document),
                Seats = ReadSeats(document, lanes),
                Lanes = lanes.AsReadOnly(),
                Wave = ReadWave(document, lanes, units, warn),
                Towers = towers.AsReadOnly(),
                Camps = camps.AsReadOnly(),
                Brushes = brushes.AsReadOnly(),
                Units = new ReadOnlyDictionary<string, MatchUnit>(units),
                CrystalUnit = OptionalUnit(document, "Crystal", "unit", MatchUnitKind.Crystal, units, warn),
                TeamACrystalUnit = OptionalUnit(document, "Crystal", "teamAUnit", MatchUnitKind.Crystal, units, warn),
                TeamBCrystalUnit = OptionalUnit(document, "Crystal", "teamBUnit", MatchUnitKind.Crystal, units, warn)
            };
        }

        internal static MatchUnit ReadUnit(CnsDocument document, string defaultId, BattleBook battle,
            string modelPath, IReadOnlyDictionary<string, string> animations, float? modelScale = null)
        {
            var kindField = document.Get("Info", "kind");
            if (string.IsNullOrWhiteSpace(kindField.Value))
                throw document.Error(kindField.Line, "缺少 [Info] kind");
            var kind = Choice(document, kindField, MatchUnitKind.Monster, "tower、minion、monster 或 crystal");
            string id = document.Get("Info", "id").Value;
            if (string.IsNullOrWhiteSpace(id)) id = defaultId;
            string display = document.Get("Info", "name").Value;
            var skills = new List<MatchUnitSkill>();
            foreach (var section in document.Sections.Where(section => HasPrefix(section, "Skill")))
            {
                string skillId = Suffix(section);
                var damage = document.Get(section.Name, "damage");
                skills.Add(new MatchUnitSkill
                {
                    Id = skillId,
                    Skill = battle.Skills[skillId],
                    Trigger = Expression(document, document.Get(section.Name, "trigger")),
                    Damage = string.IsNullOrWhiteSpace(damage.Value) ? (float?)null : Number(document, damage, "damage")
                });
            }
            float statRange = battle.Stats.TryGetValue("attackRange", out float value) ? value : 200;
            var growthCaps = new Dictionary<string, float>(Names);
            var maximums = document.Find("GrowthCap");
            if (maximums != null)
                foreach (var pair in maximums.Fields)
                    if (BattleReader.IsStat(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value.Value))
                        growthCaps.Add(pair.Key, Number(document, pair.Value, pair.Key));
            return new MatchUnit
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(display) ? id : display,
                Kind = kind,
                Battle = battle,
                ModelPath = modelPath,
                ModelScale = modelScale ?? Number(document, "Info", "modelScale", 1, true),
                HasModelScaleOverride = modelScale.HasValue,
                TeamGlow = document.Get("Model", "teamGlow").Value?.ToLowerInvariant() switch
                {
                    "emission" => UnitTeamGlowMode.Emission,
                    "pale" => UnitTeamGlowMode.Pale,
                    _ => UnitTeamGlowMode.Off
                },
                ModelMotion = new UnitModelMotion(Number(document, "Motion", "bob", 0),
                    Number(document, "Motion", "period", 2.8f, true), Number(document, "Motion", "sway", 0),
                    Number(document, "Motion", "runLean", 0), Number(document, "Motion", "attackLean", 0),
                    Number(document, "Motion", "attackCrouch", 0), Number(document, "Motion", "attackLunge", 0) / UnitsPerMeter),
                AttackVisual = UnitAttackVisual.Read(document, battle),
                ModelYaw = Number(document, "Info", "modelYaw", 0),
                WaveAdvance = Number(document, "Info", "waveAdvance", 0) / UnitsPerMeter,
                Animations = animations,
                Sight = Number(document, "Range", "sight", 550) / UnitsPerMeter,
                AttackRange = Number(document, "Range", "attack", statRange) / UnitsPerMeter,
                Leash = Number(document, "Range", "leash", 850) / UnitsPerMeter,
                Mode = Choice(document, document.Get("AI", "mode"),
                    kind == MatchUnitKind.Monster ? MatchUnitMode.Passive : MatchUnitMode.Aggressive, "passive 或 aggressive"),
                Target = Choice(document, document.Get("AI", "target"), MatchUnitTarget.Nearest, "nearest、lowestHealth 或 attacker"),
                HelpCamp = Flag(document, "AI", "helpCamp", kind == MatchUnitKind.Monster),
                ReturnHeal = Flag(document, "AI", "returnHeal", kind == MatchUnitKind.Monster),
                Gold = Number(document, "Reward", "gold", 0),
                Exp = Number(document, "Reward", "exp", 0),
                GoldGrowth = Number(document, "Reward", "goldGrowth", 0),
                GoldCap = Number(document, "Reward", "goldCap", float.PositiveInfinity),
                TeamGold = Number(document, "Reward", "teamGold", 0),
                TeamExp = Number(document, "Reward", "teamExp", 0),
                TeamGoldGrowth = Number(document, "Reward", "teamGoldGrowth", 0),
                TeamGoldCap = Number(document, "Reward", "teamGoldCap", float.PositiveInfinity),
                GrowthCaps = new ReadOnlyDictionary<string, float>(growthCaps),
                TeamEffects = ResolveTeamEffects(document, battle),
                KillerEffect = ResolveEffect(document, battle, "killerEffect"),
                Skills = skills.AsReadOnly()
            };
        }

        internal static MatchRulesData ReadRules(CnsDocument document, MatchRulesData baseline = null)
        {
            int max = Whole(document, "Rules", "maxLevel", baseline?.MaxLevel ?? 10);
            var table = document.Get("Rules", "expTable");
            var laneShare = document.Get("Rules", "laneExpShare");
            var respawn = document.Get("Rules", "respawn");
            var experience = new List<float>();
            if (!string.IsNullOrWhiteSpace(table.Value))
            {
                foreach (var value in List(table)) experience.Add(Number(document, new CnsDocument.Field(value, table.Line), "expTable"));
                if (experience.Count == max && experience[0] == 0) experience.RemoveAt(0);
            }
            return new MatchRulesData
            {
                StartGold = Value("startGold", baseline?.StartGold ?? 180),
                GoldPerSecond = Value("goldPerSecond", baseline?.GoldPerSecond ?? 2),
                MaxLevel = max,
                ExpTable = experience.Count == 0 ? baseline?.ExpTable ?? DefaultExperience : experience.AsReadOnly(),
                HeroKillGold = Value("heroKillGold", baseline?.HeroKillGold ?? 90),
                HeroKillExp = Value("heroKillExp", baseline?.HeroKillExp ?? 120),
                HeroSight = Distance("heroSight", baseline?.HeroSight ?? 16),
                AssistWindow = Value("assistWindow", baseline?.AssistWindow ?? 8),
                LaneExperienceRange = Distance("laneExperienceRange", baseline?.LaneExperienceRange ?? 8.5f),
                FountainHealPercent = Value("fountainHealPercent", baseline?.FountainHealPercent ?? 9),
                FountainManaPercent = Value("fountainManaPercent", baseline?.FountainManaPercent ?? 12),
                FountainHealPerSecond = Value("fountainHealPerSecond", baseline?.FountainHealPerSecond ?? 0),
                FountainManaPerSecond = Value("fountainManaPerSecond", baseline?.FountainManaPerSecond ?? 0),
                FountainRadiusA = Distance("fountainRadiusA", baseline?.FountainRadiusA ?? 0),
                FountainRadiusB = Distance("fountainRadiusB", baseline?.FountainRadiusB ?? 0),
                TimedExp = Value("timedExp", baseline?.TimedExp ?? 0),
                TimedExpInterval = Number(document, "Rules", "timedExpInterval", baseline?.TimedExpInterval ?? 10, true),
                LaneExpShare = !string.IsNullOrWhiteSpace(laneShare.Value)
                    ? NumericList(document, laneShare, "laneExpShare")
                    : baseline?.LaneExpShare ?? Array.Empty<float>(),
                Respawn = string.IsNullOrWhiteSpace(respawn.Value) && baseline != null
                    ? baseline.Respawn : Expression(document, respawn, "4 + level * 1.5")
            };

            float Value(string key, float fallback) => Number(document, "Rules", key, fallback);
            float Distance(string key, float fallback)
            {
                var field = document.Get("Rules", key);
                return string.IsNullOrWhiteSpace(field.Value) ? fallback : Number(document, field, key) / UnitsPerMeter;
            }
        }

        static IReadOnlyList<MatchSeat> ReadSeats(CnsDocument document, IReadOnlyList<MatchLane> lanes)
        {
            var seats = new List<MatchSeat>();
            var positions = document.Find("Position");
            var routes = document.Find("Seat");
            var ids = new List<string>();
            if (positions != null) ids.AddRange(positions.Fields.Keys);
            if (routes != null)
                foreach (string key in routes.Fields.Keys)
                    if (!ids.Contains(key, Names)) ids.Add(key);
            if (ids.Count == 0) ids.Add("center");
            foreach (string id in ids)
            {
                string route = document.Get("Seat", id).Value;
                var roles = List(document.Get("Position", id));
                var spawnA = document.Get("Spawn teamA", id);
                var spawnB = document.Get("Spawn teamB", id);
                seats.Add(new MatchSeat
                {
                    Id = id,
                    Roles = roles.Count == 0 ? AllRoles : roles,
                    Route = string.IsNullOrWhiteSpace(route) ? lanes.FirstOrDefault()?.Id : route,
                    TeamASpawn = string.IsNullOrWhiteSpace(spawnA.Value) ? (Vector3?)null : Coordinate(document, spawnA),
                    TeamBSpawn = string.IsNullOrWhiteSpace(spawnB.Value) ? (Vector3?)null : Coordinate(document, spawnB)
                });
            }
            return seats.AsReadOnly();
        }

        static MatchWave ReadWave(CnsDocument document, IReadOnlyList<MatchLane> lanes,
            IReadOnlyDictionary<string, MatchUnit> units, Action<CnsDocument, int, string> warn)
        {
            if (document.Find("Wave") == null) return null;
            var laneList = document.Get("Wave", "lanes");
            var names = List(laneList);
            if (names.Count == 0) names = Array.AsReadOnly(lanes.Select(lane => lane.Id).ToArray());
            var valid = new List<string>();
            foreach (string id in names)
                if (lanes.Any(lane => Names.Equals(lane.Id, id))) valid.Add(id);
                else warn(document, laneList.Line, "兵线忽略不存在的路线：" + id);
            var members = document.Get("Wave", "units");
            var minions = ResolveMembers(document, members, MatchUnitKind.Minion, units, warn);
            if (valid.Count == 0 || minions.Count == 0) return null;
            return new MatchWave
            {
                Lanes = valid.AsReadOnly(),
                Units = minions,
                First = Number(document, "Wave", "first", 20),
                Interval = Number(document, "Wave", "interval", 24, true),
                SpawnDistance = Number(document, "Wave", "spawnDistance", 0) / UnitsPerMeter,
                Spacing = Number(document, "Wave", "spacing", 0) / UnitsPerMeter,
                Variants = ReadWaveVariants(document, units, warn)
            };
        }

        static IReadOnlyList<MatchWaveVariant> ReadWaveVariants(CnsDocument document,
            IReadOnlyDictionary<string, MatchUnit> units, Action<CnsDocument, int, string> warn)
        {
            var variants = new List<MatchWaveVariant>();
            foreach (var section in document.Sections.Where(section => HasPrefix(section, "Wave")))
            {
                var common = ResolveMembers(document, document.Get(section.Name, "units"), MatchUnitKind.Minion, units, warn);
                var teamA = ResolveMembers(document, document.Get(section.Name, "teamA"), MatchUnitKind.Minion, units, warn);
                var teamB = ResolveMembers(document, document.Get(section.Name, "teamB"), MatchUnitKind.Minion, units, warn);
                if (teamA.Count == 0) teamA = common;
                if (teamB.Count == 0) teamB = common;
                if (teamA.Count == 0 && teamB.Count == 0) continue;
                variants.Add(new MatchWaveVariant
                {
                    Every = Whole(document, section.Name, "every", 1),
                    When = Expression(document, document.Get(section.Name, "when")),
                    TeamAUnits = teamA,
                    TeamBUnits = teamB,
                    EnemyStructureDestroyed = Flag(document, section.Name, "enemyStructureDestroyed", false)
                });
            }
            return variants.AsReadOnly();
        }

        static MatchTower ReadTower(CnsDocument document, CnsDocument.Section section,
            IReadOnlyDictionary<string, MatchUnit> units)
        {
            var unit = Required(document, section, "unit");
            if (!HasUnit(units, unit.Value, MatchUnitKind.Tower))
                throw document.Error(unit.Line, "找不到塔单位：" + unit.Value);
            var team = Required(document, section, "team");
            if (!Names.Equals(team.Value, "teamA") && !Names.Equals(team.Value, "teamB"))
                throw document.Error(team.Line, "team 须写 teamA 或 teamB");
            return new MatchTower
            {
                Id = Suffix(section),
                Unit = unit.Value,
                Team = Names.Equals(team.Value, "teamA") ? 0 : 1,
                Position = Coordinate(document, Required(document, section, "position")),
                Yaw = Number(document, section.Name, "yaw", 0),
                GuardsCrystal = Flag(document, section.Name, "protectsCrystal", false),
                WaveDefense = Flag(document, section.Name, "waveDefense", false),
                Lane = document.Get(section.Name, "lane").Value,
                VisualWidth = Number(document, section.Name, "visualWidth", 0) / UnitsPerMeter
            };
        }

        static MatchBrush ReadBrush(CnsDocument document, CnsDocument.Section section)
        {
            var field = Required(document, section, "rects");
            var rects = new List<Rect>();
            Vector2 low = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 high = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (string piece in field.Value.Split('|'))
            {
                string[] numbers = piece.Split(',');
                if (numbers.Length != 4) throw document.Error(field.Line, "rects 须写为 x1,z1,x2,z2，各矩形用 | 分隔");
                float Read(int i) => Number(document, new CnsDocument.Field(numbers[i], field.Line), "草丛坐标");
                var min = new Vector2(Read(0), Read(1));
                var max = new Vector2(Read(2), Read(3));
                if (min.x >= max.x || min.y >= max.y)
                    throw document.Error(field.Line, "草丛矩形的右上角须大于左下角");
                rects.Add(Rect.MinMaxRect(min.x, min.y, max.x, max.y));
                low = Vector2.Min(min, low);
                high = Vector2.Max(max, high);
            }
            return new MatchBrush
            {
                Id = Suffix(section),
                Rectangles = rects.AsReadOnly(),
                Bounds = Rect.MinMaxRect(low.x, low.y, high.x, high.y)
            };
        }

        static MatchCamp ReadCamp(CnsDocument document, CnsDocument.Section section,
            IReadOnlyDictionary<string, MatchUnit> units, Action<CnsDocument, int, string> warn)
        {
            Vector3 center = Coordinate(document, Required(document, section, "position"));
            var field = document.Get(section.Name, "monsters");
            var positions = document.Get(section.Name, "positions");
            var points = string.IsNullOrWhiteSpace(positions.Value) ? Array.Empty<Vector3>() : Coordinates(document, positions);
            var ids = List(field);
            float yaw = Number(document, section.Name, "yaw", 0);
            var members = new List<MatchCampMember>();
            for (int index = 0; index < ids.Count; index++)
            {
                string id = ids[index];
                if (!HasUnit(units, id, MatchUnitKind.Monster))
                {
                    warn(document, field.Line, "营地已忽略无效成员：" + id);
                    continue;
                }
                Vector3 home = index < points.Count ? points[index] : center;
                if (index > 0 && index >= points.Count)
                {
                    float angle = (index - 1) * Mathf.PI * 2 / Math.Max(1, ids.Count - 1);
                    home += new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                }
                members.Add(new MatchCampMember { Unit = id, Position = home, Yaw = yaw });
            }

            return new MatchCamp
            {
                Id = Suffix(section),
                Position = center,
                FirstSpawn = Number(document, section.Name, "firstSpawn", 15),
                Respawn = Number(document, section.Name, "respawn", 40, true),
                Members = members.AsReadOnly()
            };
        }

        static string ResolveEffect(CnsDocument document, BattleBook battle, string key)
        {
            var effect = document.Get("Reward", key);
            if (string.IsNullOrWhiteSpace(effect.Value)) return null;
            if (battle.Effects.ContainsKey(effect.Value)) return effect.Value;
            throw document.Error(effect.Line, "找不到奖励效果：" + effect.Value);
        }

        static IReadOnlyList<string> ResolveTeamEffects(CnsDocument document, BattleBook battle)
        {
            var field = document.Get("Reward", "teamEffect");
            if (string.IsNullOrWhiteSpace(field.Value)) return Array.Empty<string>();
            if (battle.Effects.ContainsKey(field.Value)) return Array.AsReadOnly(new[] { field.Value });
            var effects = List(field);
            if (effects.Count == 0) throw document.Error(field.Line, "找不到奖励效果：" + field.Value);
            foreach (string effect in effects)
                if (!battle.Effects.ContainsKey(effect)) throw document.Error(field.Line, "找不到奖励效果：" + effect);
            return effects;
        }

        static IReadOnlyList<string> ResolveMembers(CnsDocument document, CnsDocument.Field field, MatchUnitKind kind,
            IReadOnlyDictionary<string, MatchUnit> units, Action<CnsDocument, int, string> warn)
        {
            var output = new List<string>();
            foreach (string id in List(field))
                if (HasUnit(units, id, kind)) output.Add(id);
                else warn(document, field.Line, "已忽略无效地图单位：" + id);
            return output.AsReadOnly();
        }

        static string OptionalUnit(CnsDocument document, string section, string key, MatchUnitKind kind,
            IReadOnlyDictionary<string, MatchUnit> units, Action<CnsDocument, int, string> warn)
        {
            var field = document.Get(section, key);
            if (string.IsNullOrWhiteSpace(field.Value) || HasUnit(units, field.Value, kind)) return field.Value;
            warn(document, field.Line, "已忽略无效地图单位：" + field.Value);
            return null;
        }

        static bool HasUnit(IReadOnlyDictionary<string, MatchUnit> units, string id, MatchUnitKind kind) =>
            units.TryGetValue(id, out var match) && match.Kind == kind;

        static bool HasPrefix(CnsDocument.Section section, string prefix) =>
            section.Name.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase);

        static string Suffix(CnsDocument.Section section) => section.Name.Substring(section.Name.IndexOf(' ') + 1).Trim();

        static CnsDocument.Field Required(CnsDocument document, CnsDocument.Section section, string key)
        {
            var field = document.Get(section.Name, key);
            if (string.IsNullOrWhiteSpace(field.Value)) throw document.Error(field.Line, "缺少 [" + section.Name + "] " + key);
            return field;
        }

        static IReadOnlyList<string> List(CnsDocument.Field field) => Array.AsReadOnly(
            (field.Value ?? "").Split(',').Select(value => value.Trim()).Where(value => value.Length != 0).ToArray());

        static IReadOnlyList<float> NumericList(CnsDocument document, CnsDocument.Field field, string key) =>
            Array.AsReadOnly(List(field).Select(value => Number(document, new CnsDocument.Field(value, field.Line), key)).ToArray());

        static IReadOnlyList<Vector3> Coordinates(CnsDocument document, CnsDocument.Field field) => Array.AsReadOnly(
            field.Value.Split(';').Select(value => value.Trim()).Where(value => value.Length != 0)
                .Select(value => Coordinate(document, new CnsDocument.Field(value, field.Line))).ToArray());

        static Vector3 Coordinate(CnsDocument document, CnsDocument.Field field)
        {
            var values = field.Value.Split(',');
            if (values.Length != 2 && values.Length != 3)
                throw document.Error(field.Line, "坐标须写成 x,z 或 x,y,z：" + field.Value);
            float Get(int index) => Number(document, new CnsDocument.Field(values[index], field.Line), "坐标") / UnitsPerMeter;
            return new Vector3(Get(0), values.Length == 3 ? Get(1) : 0, Get(values.Length - 1));
        }

        static float Number(CnsDocument document, string section, string key, float fallback, bool positive = false)
        {
            var field = document.Get(section, key);
            if (string.IsNullOrWhiteSpace(field.Value)) return fallback;
            float value = Number(document, field, key);
            if (positive && value <= 0) throw document.Error(field.Line, key + " 须为正数");
            return value;
        }

        static float Number(CnsDocument document, CnsDocument.Field field, string key)
        {
            if (!float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) ||
                float.IsInfinity(result) || float.IsNaN(result))
                throw document.Error(field.Line, key + " 须为数字：" + field.Value);
            return result;
        }

        static int Whole(CnsDocument document, string section, string key, int fallback)
        {
            var field = document.Get(section, key);
            if (string.IsNullOrWhiteSpace(field.Value)) return fallback;
            if (!int.TryParse(field.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < 1)
                throw document.Error(field.Line, key + " 须为正整数");
            return value;
        }

        static bool Flag(CnsDocument document, string section, string key, bool fallback)
        {
            var field = document.Get(section, key);
            if (string.IsNullOrWhiteSpace(field.Value)) return fallback;
            if (!bool.TryParse(field.Value, out bool value)) throw document.Error(field.Line, key + " 须写 true 或 false");
            return value;
        }

        internal static T Choice<T>(CnsDocument document, CnsDocument.Field field, T fallback, string allowed) where T : struct
        {
            if (string.IsNullOrWhiteSpace(field.Value)) return fallback;
            if (!Enum.TryParse(field.Value, true, out T value) || !Names.Equals(value.ToString(), field.Value))
                throw document.Error(field.Line, "须写 " + allowed + "：" + field.Value);
            return value;
        }

        static BattleExpression Expression(CnsDocument document, CnsDocument.Field field, string fallback = null)
        {
            string value = string.IsNullOrWhiteSpace(field.Value) ? fallback : field.Value;
            if (value == null) return null;
            try { return BattleExpression.Parse(value); }
            catch (FormatException error) { throw document.Error(field.Line, error.Message); }
        }
    }
}
