using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    public enum MatchDifficulty { Easy, Normal, Hard }

    public sealed class MatchPlayerSelection
    {
        public int Team { get; }
        public string SeatId { get; }
        public HeroPack Hero { get; }
        public SkinPack Skin { get; }
        public bool IsPlayer { get; }

        public MatchPlayerSelection(int team, string seatId, HeroPack hero, SkinPack skin = null, bool isPlayer = false)
        {
            Team = team;
            SeatId = seatId;
            Hero = hero;
            Skin = skin;
            IsPlayer = isPlayer;
        }
    }

    public sealed class MatchPlayer
    {
        public BattleActor Actor { get; }
        public HeroPack Hero { get; }
        public SkinPack Skin { get; }
        public int Team => Actor.Team;
        public string SeatId { get; }
        public string Route { get; }
        public bool IsPlayer { get; }
        public ShopInventory Inventory { get; }
        public int Gold => Inventory.Gold;
        public int Kills { get; internal set; }
        public int Deaths { get; internal set; }
        public int Assists { get; internal set; }
        public int Level { get; internal set; } = 1;
        public int SkillPoints { get; internal set; }
        public float Exp { get; internal set; }
        public long GoldEarned { get; internal set; }
        public double DamageDealt { get; internal set; }
        public float RespawnSeconds => Actor.Alive ? 0 : Mathf.Max(0, RespawnAt - Actor.Now * BattleSession.TickSeconds);

        internal readonly Vector2 Spawn;
        internal readonly MatchBot Bot;
        internal float RespawnAt = float.PositiveInfinity;
        internal float LastHeroClash = float.NegativeInfinity;
        internal double GoldCarry;

        internal MatchPlayer(MatchPlayerSelection selection, BattleActor actor, Vector2 spawn, string route,
            ShopCatalog shop, int startGold, MatchDifficulty difficulty)
        {
            Actor = actor;
            Hero = selection.Hero;
            Skin = selection.Skin;
            SeatId = selection.SeatId;
            Route = route;
            IsPlayer = selection.IsPlayer;
            Spawn = spawn;
            Inventory = new ShopInventory(shop, Hero.Id, startGold);
            GoldEarned = Inventory.Gold;
            if (!IsPlayer) Bot = new MatchBot(difficulty);
        }
    }

    public sealed partial class MatchSession
    {
        readonly List<MatchPlayer> roster = new List<MatchPlayer>();
        readonly Dictionary<BattleActor, MatchPlayer> participants = new Dictionary<BattleActor, MatchPlayer>();
        readonly Func<Vector2, Vector2, Vector2> nextPath;
        readonly Func<Vector2, Vector2, bool> clearSight;
        readonly Action<string> log;
        readonly Vector2[] bases = new Vector2[2];
        readonly Dictionary<(int team, int actor), bool> visibility = new Dictionary<(int team, int actor), bool>();
        readonly int[] teamKills = new int[2];
        readonly MatchRulesData rules;
        int surrenderWinner = -1;
        BattleResult modeResult;
        int modeWinner = -1;

        public MapPack Map { get; }
        public ModePack Mode { get; }
        public MatchRulesData Rules => rules;
        public ShopCatalog Shop { get; }
        public BattleSession Battle { get; }
        public IReadOnlyList<MatchPlayer> Roster => roster;
        public MatchPlayer Player { get; }
        public float TimeSeconds => Battle.Tick * BattleSession.TickSeconds;
        public BattleResult Result => Surrendered ? BattleResult.Win : modeResult != BattleResult.None ? modeResult : Battle.Result;
        public int WinningTeam => Surrendered ? surrenderWinner : modeResult != BattleResult.None ? modeWinner : Battle.WinningTeam;
        public bool Surrendered => surrenderWinner >= 0;

        public MatchSession(MapPack map, ShopCatalog shop, IReadOnlyList<MatchPlayerSelection> seats,
            MatchDifficulty difficulty, Func<BattleActor, Vector2, Vector2, Vector2> moveBody = null,
            Func<Vector2, Vector2, Vector2> nextPath = null, Func<Vector2, Vector2, bool> clearSight = null,
            Action<string> log = null, Func<Vector2, Vector2, bool> canReach = null, ModePack mode = null)
        {
            Map = map ?? throw new ArgumentNullException(nameof(map));
            Mode = mode;
            var mapRules = map.Match?.Rules ?? throw new ArgumentException("地图缺少对局数据。", nameof(map));
            rules = mode?.ApplyRules(mapRules) ?? mapRules;
            Shop = shop ?? ShopCatalog.Empty;
            this.nextPath = nextPath;
            this.clearSight = clearSight;
            this.log = log;
            Battle = new BattleSession(moveBody, log)
            {
                TargetAllowed = AllowsTarget, DamageAllowed = AllowsDamage, SelectionAllowed = AllowsSelection,
                CrystalVictory = mode == null || mode.Win == ModeWin.Crystal
            };
            bases[0] = PackPoint(map.TeamASpawn);
            bases[1] = PackPoint(map.TeamBSpawn);

            foreach (var selection in seats ?? Array.Empty<MatchPlayerSelection>())
            {
                if (selection == null || selection.Hero == null || selection.Team < 0 || selection.Team >= bases.Length)
                    continue;
                MatchSeat seat = map.Match.Seats.FirstOrDefault(item => BattleActor.Names.Equals(item.Id, selection.SeatId));
                Vector3? location = selection.Team == 0 ? seat?.TeamASpawn : seat?.TeamBSpawn;
                Vector2 spawn = location.HasValue ? PackPoint(location.Value) : bases[selection.Team];
                var actor = Battle.AddHero(selection.Hero, selection.Team, spawn);
                Vector2 facing = (bases[1 - selection.Team] - spawn).normalized;
                if (facing.sqrMagnitude > 0) actor.Facing = facing;
                var player = new MatchPlayer(selection, actor, spawn, seat?.Route, Shop, WholeGold(rules.StartGold), difficulty);
                // 开局 QWER 都是 0 级，1 级给 1 个技能点，只能先学一个技能。
                foreach (string skillSlot in LevelledSlots)
                    if (actor.Skill(skillSlot) != null) actor.SetSkillRank(skillSlot, 0);
                player.SkillPoints = 1;
                roster.Add(player);
                participants.Add(actor, player);
                if (player.IsPlayer && Player == null) Player = player;
            }

            PrepareWorld(canReach);
        }

        public static Vector2 PackPoint(Vector3 world) => new Vector2(world.x, world.z) * 100;

        public int Kills(int team) => team >= 0 && team < teamKills.Length ? teamKills[team] : 0;
        public Vector2 BasePosition(int team) => team >= 0 && team < bases.Length ? bases[team] : Vector2.zero;
        public Vector2 NextPath(Vector2 from, Vector2 goal) => nextPath != null ? nextPath(from, goal) : goal;

        public bool Surrender()
        {
            if (Player == null || Result != BattleResult.None) return false;
            surrenderWinner = 1 - Player.Team;
            return true;
        }

        public bool CanShop(MatchPlayer player)
        {
            if (player == null || !participants.ContainsKey(player.Actor) || Result != BattleResult.None)
                return false;
            return !player.Actor.Alive || Within(player.Actor.Position, bases[player.Team], Mathf.Max(0, Map.ShopRadius));
        }

        public bool TryBuy(MatchPlayer player, string idOrKey, out string reason)
        {
            if (!CanShop(player))
            {
                reason = "在己方泉水附近或死亡时可以买装备";
                return false;
            }
            if (!player.Inventory.TryBuy(idOrKey, out reason)) return false;
            Battle.SyncEquipment(player.Actor, player.Inventory.Slots);
            return true;
        }

        public bool TrySell(MatchPlayer player, int zeroBasedSlot, out string reason)
        {
            if (!CanShop(player))
            {
                reason = "在己方泉水附近或死亡时可以卖装备";
                return false;
            }
            if (!player.Inventory.TrySell(zeroBasedSlot, out reason)) return false;
            Battle.SyncEquipment(player.Actor, player.Inventory.Slots);
            return true;
        }

        internal static readonly string[] LevelledSlots = { "Q", "W", "E", "R" };
        public const int SkillMaxRank = 5, UltimateMaxRank = 3;

        // 加点规则：普通技能最高 5 级，学第 N 级要英雄等级 2N−1（1、3、5、7、9）；
        // 大招 R 最高 3 级，要 6、11、16 级。
        public static int RequiredLevel(string slot, int nextRank) =>
            slot == "R" ? 1 + 5 * nextRank : 2 * nextRank - 1;

        public bool CanLevelSkill(MatchPlayer player, string slot)
        {
            if (player == null || !participants.ContainsKey(player.Actor) || player.SkillPoints <= 0 ||
                string.IsNullOrWhiteSpace(slot) || player.Actor.Skill(slot) == null || Result != BattleResult.None)
                return false;
            int next = player.Actor.SkillRank(slot) + 1;
            return next <= (slot == "R" ? UltimateMaxRank : SkillMaxRank) && player.Level >= RequiredLevel(slot, next);
        }

        public bool TryLevelSkill(MatchPlayer player, string slot)
        {
            if (!CanLevelSkill(player, slot)) return false;
            player.Actor.SetSkillRank(slot, player.Actor.SkillRank(slot) + 1);
            player.SkillPoints--;
            return true;
        }

        public bool TryGetUnit(BattleActor actor, out MatchUnit unit)
        {
            unit = actor != null && units.TryGetValue(actor, out var runtime) ? runtime.Spec : null;
            return unit != null;
        }

        public MatchLane LaneOf(BattleActor actor)
        {
            if (actor == null) return null;
            if (units.TryGetValue(actor, out var unit)) return unit.Lane;
            return participants.TryGetValue(actor, out var player) ? FindLane(player.Route) : null;
        }

        bool AllowsSelection(BattleActor source, BattleActor target)
        {
            if (source == null || target == null || source.Team == target.Team) return true;
            if (source.Team < 0) return HasLocalSight(source.Position, target.Position);
            return IsVisible(source.Team, target);
        }

        public void Step()
        {
            if (Result != BattleResult.None) return;
            AdvanceWards();
            float next = (Battle.Tick + 1) * BattleSession.TickSeconds;
            AdvancePlayers(next);
            AdvanceWaves(next);
            AdvanceCamps(next);
            InvalidateSight();

            foreach (var unit in units.Values) if (unit.Actor.Alive) UpdateUnit(unit, next);
            foreach (var player in roster) if (player.Actor.Alive) player.Bot?.Tick(this, player);
            Battle.Step();
            CaptureDeathRecap();
            ReadItemUses();
            RecordDamage();
            UpdateTeamFight();
            RecordDeaths();
            CheckModeVictory();
            RemoveDeadFieldUnits();
            InvalidateSight();
        }

        void CheckModeVictory()
        {
            if (Mode == null) return;
            if (Mode.Win == ModeWin.Kills)
            {
                bool a = teamKills[0] >= Mode.KillLimit;
                bool b = teamKills[1] >= Mode.KillLimit;
                if (!a && !b) return;
                SetModeWinner(a == b ? -1 : a ? 0 : 1);
            }
            else if (Mode.Win == ModeWin.Time && TimeSeconds >= Mode.TimeLimit)
            {
                SetModeWinner(teamKills[0] == teamKills[1] ? -1 : teamKills[0] > teamKills[1] ? 0 : 1);
            }
        }

        void SetModeWinner(int team)
        {
            modeWinner = team;
            modeResult = team < 0 ? BattleResult.Draw : BattleResult.Win;
        }

        void ReadItemUses()
        {
            foreach (var use in Battle.ItemUses)
            {
                if (!participants.TryGetValue(use.Actor, out var player) || !use.Item.Consumable) continue;
                var slot = player.Inventory.Slots[use.Slot - 1];
                if (slot == null || !BattleActor.Names.Equals(slot.Item.Key, use.ItemKey) || !player.Inventory.TryConsume(use.Slot - 1))
                    continue;
                Battle.SyncEquipment(player.Actor, player.Inventory.Slots);
            }
        }

        MatchLane FindLane(string id) => id == null ? null : Map.Match.Lanes.FirstOrDefault(lane => BattleActor.Names.Equals(lane.Id, id));
        MatchUnit FindUnit(string id) => id != null && Map.Match.Units.TryGetValue(id, out var unit) ? unit : null;
        bool SightLine(Vector2 from, Vector2 to) => clearSight == null || clearSight(from, to);
        static bool Within(Vector2 from, Vector2 to, float range) => (to - from).sqrMagnitude <= range * range;
        static int WholeGold(double gold) => gold <= 0 ? 0 : gold >= int.MaxValue ? int.MaxValue : (int)Math.Floor(gold);
        void Report(string message) => log?.Invoke(Map.SourceFile + " — " + message);
    }
}
