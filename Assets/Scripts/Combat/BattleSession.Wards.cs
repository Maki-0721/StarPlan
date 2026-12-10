using UnityEngine;

namespace StarPlan
{
    public sealed partial class BattleSession
    {
        bool HitWard(BattleActor source, BattleActor target, BattleRun run)
        {
            if (source.Kind != BattleUnitKind.Hero || run?.WardHit == true || !Damageable(target) ||
                !AllowsDamage(source, target) || !AllowsSelection(source, target)) return false;

            if (run != null) run.WardHit = true;
            packets.Add(new Packet(source, target, run, 1, "true", false, null));
            Play(source, target, Frame(target).Position, null, null, "hit_physical");
            return true;
        }

        void ResolveWardHealth(BattleActor ward, BattleFrame frame, int attackCount)
        {
            ward.SetHealth(Mathf.Max(0, frame.Health - attackCount));
            if (!ward.Alive) ward.DeadAt = Tick;
        }
    }
}
