using System;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal static class SummonerSpells
    {
        internal const string Flash = "flash", Teleport = "teleport", Revive = "revive";
        internal const string FirstSlot = "$summoner1", SecondSlot = "$summoner2";
        internal static readonly string[] Ids =
            { Flash, Teleport, "sprint", "guard", "surge", "cleanse", "arcane", "barrage", "seal", Revive };
        internal static readonly Lazy<BattleBook> Definitions = new Lazy<BattleBook>(() =>
            BattleReader.Read(CnsDocument.ReadText(Resources.Load<TextAsset>("SummonerSpells").text,
                "SummonerSpells"), null, null, null));

        internal static string Slot(int index) => index == 0 ? FirstSlot : SecondSlot;
        internal static BattleSkill Skill(string id) => Definitions.Value.Skills[id];

        internal static void Normalize(ref string first, ref string second)
        {
            if (!Ids.Contains(first)) first = Flash;
            if (!Ids.Contains(second) || first == second) second = first == Teleport ? Flash : Teleport;
        }
    }

    public sealed partial class MatchSession
    {
        const int RecallTicks = 210, TeleportTicks = 120;
        BattleActor travelAnchor;
        Vector2 travelOrigin;
        float travelShield;
        long travelEnds;
        int revivalUses;
        (int Slot, Vector2 Point, BattleActor Target)? requestedSummoner;

        internal bool Traveling => travelEnds > 0;
        internal bool Recalling => Traveling && travelAnchor == null;
        internal float TravelSeconds => Mathf.Max(0, (travelEnds - Battle.Tick) * BattleSession.TickSeconds);
        internal BattleActor TeleportAnchor => travelAnchor;
        internal float TeleportProgress => travelAnchor == null ? 0 :
            Mathf.Clamp01(1 - (travelEnds - Battle.Tick) / (float)TeleportTicks);
        internal (Vector2 Position, long Tick)? LastTeleportArrival { get; private set; }
        internal int RelocationVersion { get; private set; }

        internal void EquipSummoners(string first, string second)
        {
            SummonerSpells.Normalize(ref first, ref second);
            var actor = Player.Actor;
            actor.Slots[SummonerSpells.FirstSlot] = first;
            actor.Slots[SummonerSpells.SecondSlot] = second;
            actor.SlotBooks[SummonerSpells.FirstSlot] = SummonerSpells.Definitions.Value;
            actor.SlotBooks[SummonerSpells.SecondSlot] = SummonerSpells.Definitions.Value;
        }

        internal bool BeginRecall()
        {
            if (Traveling || !TravelReady(Player.Actor)) return false;
            BeginTravel(null, RecallTicks);
            return true;
        }

        void BeginTravel(BattleActor anchor, int ticks)
        {
            travelAnchor = anchor;
            travelOrigin = Player.Actor.Position;
            travelShield = Player.Actor.Shield;
            travelEnds = Battle.Tick + ticks;
            Battle.QueueMove(Player.Actor, Vector2.zero);
        }

        internal void CancelTravel()
        {
            travelAnchor = null;
            travelEnds = 0;
        }

        static bool TravelReady(BattleActor actor) => actor.Alive && !actor.IsCasting &&
            !TravelControlled(actor) && actor.DashDistance <= 0;

        static bool TravelControlled(BattleActor actor) => actor.HasStatus("stun") || actor.HasStatus("root") ||
            actor.HasStatus("airborne") || actor.HasStatus("silence") || actor.HasStatus("taunt");

        internal bool AdvanceTravel(Func<Vector2, bool> standable)
        {
            if (!Traveling) return false;
            var actor = Player.Actor;
            if (!TravelReady(actor) || (travelOrigin - actor.Position).sqrMagnitude > 16 ||
                actor.Shield < travelShield || Battle.HealthFeedback.Any(hit =>
                    hit.Recipient == actor && hit.Kind != BattleFeedbackKind.Heal) ||
                travelAnchor != null && !travelAnchor.Alive)
            {
                CancelTravel();
                return false;
            }
            travelShield = actor.Shield;
            if (Battle.Tick < travelEnds) return false;
            var anchor = travelAnchor;
            CancelTravel();
            Vector2 landing = Player.Spawn;
            if (anchor != null && !AnchorLanding(anchor, standable, out landing)) return false;
            RelocatePlayer(landing);
            if (anchor != null) LastTeleportArrival = (landing, Battle.Tick);
            return true;
        }

        internal void QueueSummoner(int slot, Vector2 point, BattleActor target) =>
            requestedSummoner = (slot, point, target);

        internal string ApplySummoner(Func<Vector2, bool> standable)
        {
            if (!requestedSummoner.HasValue) return null;
            var request = requestedSummoner.Value;
            requestedSummoner = null;
            var actor = Player.Actor;
            string slot = SummonerSpells.Slot(request.Slot);
            var skill = actor.Skill(slot);
            if (skill == null) return null;

            if (skill.Name == SummonerSpells.Teleport && Traveling && !Recalling)
            {
                CancelTravel();
                return "传送已取消";
            }
            if (actor.Cooldown(slot) > 0) return skill.DisplayName + "还在冷却";

            if (skill.Name == SummonerSpells.Revive)
            {
                if (actor.Alive) return "阵亡时才能使用英灵召唤";
                Battle.ResetUnit(actor, Player.Spawn, true);
                Player.RespawnAt = float.PositiveInfinity;
                StartSummonerCooldown(actor, slot, skill.CooldownAt(1) * (1 + .2f * revivalUses++));
                return null;
            }

            if (!actor.Alive) return null;
            if (skill.Name != SummonerSpells.Flash && skill.Name != SummonerSpells.Teleport)
            {
                Battle.QueueSkill(actor, slot, request.Point, request.Target);
                return null;
            }
            if (!TravelReady(actor)) return "当前无法使用" + skill.DisplayName;
            if (skill.Name == SummonerSpells.Flash)
            {
                Vector2 landing = actor.Position + Vector2.ClampMagnitude(request.Point - actor.Position, skill.Range);
                if (!standable(landing) || Within(actor.Position, landing, 4)) return "闪现落点不可用";
                RelocatePlayer(landing);
                actor.Cooldowns.Remove(BattleActor.AttackSlot);
            }
            else
            {
                var anchor = request.Target;
                if (anchor == null || anchor.Team != actor.Team || !anchor.Alive ||
                    !(anchor.IsStructure || anchor.Kind == BattleUnitKind.Minion) ||
                    !AnchorLanding(anchor, standable, out _)) return "请选择可到达的友方小兵、塔或水晶";
                BeginTravel(anchor, TeleportTicks);
            }
            StartSummonerCooldown(actor, slot, skill.CooldownAt(1));
            return null;
        }

        void StartSummonerCooldown(BattleActor actor, string slot, float duration) =>
            actor.Cooldowns[slot] = Battle.Tick + Mathf.RoundToInt(duration / BattleSession.TickSeconds);

        bool AnchorLanding(BattleActor anchor, Func<Vector2, bool> standable, out Vector2 landing)
        {
            var offset = (Player.Actor.Position - anchor.Position).normalized * 180;
            for (int i = 0; i < 4; i++)
            {
                landing = anchor.Position + offset;
                if (standable(landing)) return true;
                offset = new Vector2(-offset.y, offset.x);
            }
            landing = anchor.Position;
            return standable(landing);
        }

        void RelocatePlayer(Vector2 landing)
        {
            var actor = Player.Actor;
            actor.Position = landing;
            actor.MoveIntent = Vector2.zero;
            actor.CancelDash();
            RelocationVersion++;
            InvalidateSight();
        }
    }
}
