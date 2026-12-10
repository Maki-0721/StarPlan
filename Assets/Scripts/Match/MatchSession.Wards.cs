using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    internal sealed class MatchWard
    {
        internal readonly BattleActor Actor;
        internal readonly long ExpiresAt;

        internal MatchWard(BattleActor actor, long expiresAt)
        {
            Actor = actor;
            ExpiresAt = expiresAt;
        }
    }

    public sealed partial class MatchSession
    {
        internal const float WardRange = 450f;
        internal const float WardSight = 575f;
        internal const int WardLifetime = 80;
        internal const int WardCooldown = 105;
        internal const int WardHits = 3;
        const int WardTicksPerSecond = 30;

        static readonly IReadOnlyDictionary<string, float> WardStats = new Dictionary<string, float>
        {
            ["maxHealth"] = WardHits,
            ["collisionRadius"] = 20
        };
        readonly Dictionary<MatchPlayer, MatchWard> wards = new Dictionary<MatchPlayer, MatchWard>();
        readonly Dictionary<MatchPlayer, long> wardReadyAt = new Dictionary<MatchPlayer, long>();
        readonly List<MatchPlayer> expiredWards = new List<MatchPlayer>();

        internal int WardCooldownLeft(MatchPlayer owner) => owner != null && wardReadyAt.TryGetValue(owner, out long ready)
            ? WardSeconds(ready - Battle.Tick) : 0;

        internal static int WardSeconds(long ticks) => (int)((Math.Max(0, ticks) + WardTicksPerSecond - 1) / WardTicksPerSecond);

        internal MatchWard WardFor(MatchPlayer owner) => owner != null && wards.TryGetValue(owner, out var ward) &&
            ward.Actor.Alive && ward.ExpiresAt > Battle.Tick ? ward : null;

        internal bool WardReady(MatchPlayer owner) => owner?.Actor.Alive == true && participants.ContainsKey(owner.Actor) &&
            WardCooldownLeft(owner) == 0 && Result == BattleResult.None && !owner.Actor.IsCasting &&
            !owner.Actor.HasStatus("stun") && !owner.Actor.HasStatus("silence") && !owner.Actor.HasStatus("airborne");

        internal static bool WardInRange(MatchPlayer owner, Vector2 point) => owner != null &&
            (point - owner.Actor.Position).sqrMagnitude <= WardRange * WardRange;

        internal bool TryPlaceWard(MatchPlayer owner, Vector2 point, Func<Vector2, bool> standable, out MatchWard ward)
        {
            ward = null;
            if (!WardReady(owner) || !WardInRange(owner, point) || standable == null || !standable(point)) return false;

            if (wards.TryGetValue(owner, out var previous)) Battle.RemoveMapUnit(previous.Actor);
            var actor = Battle.AddUnit("侦查眼", BattleUnitKind.Ward, owner.Team, point, WardStats);
            ward = new MatchWard(actor, Battle.Tick + WardLifetime * WardTicksPerSecond);
            wards[owner] = ward;
            wardReadyAt[owner] = Battle.Tick + WardCooldown * WardTicksPerSecond;
            InvalidateSight();
            return true;
        }

        void AdvanceWards()
        {
            if (wards.Count == 0) return;
            expiredWards.Clear();
            foreach (var entry in wards)
                if (!entry.Value.Actor.Alive || entry.Value.ExpiresAt <= Battle.Tick + 1) expiredWards.Add(entry.Key);
            foreach (var owner in expiredWards)
            {
                Battle.RemoveMapUnit(wards[owner].Actor);
                wards.Remove(owner);
            }
        }
    }
}
