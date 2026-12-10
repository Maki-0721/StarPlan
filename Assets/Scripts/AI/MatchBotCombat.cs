using System;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    public sealed partial class MatchBot
    {
        void Fight(MatchSession match, MatchPlayer player, BattleActor target, long now, bool allowSkills)
        {
            BattleActor actor = player.Actor;
            if (focus != target)
            {
                focus = target;
                reactAt = Delayed(now, settings.Reaction);
            }

            float distance = Vector2.Distance(actor.Position, target.Position);
            float reach = actor.AttackRange;
            bool canReact = now >= reactAt;
            if (canReact && allowSkills && target.Kind == BattleUnitKind.Hero && Roll(100 - settings.Mistake))
            {
                // Generic combat stays in the program; a character's specific opener comes from its package.
                foreach (var candidate in profile.Combos)
                {
                    if (!Condition(candidate.Trigger, player, target)) continue;
                    if (candidate.FlankStatus != null && !PlanFlank(match, actor, target, candidate)) continue;
                    combo = candidate;
                    comboEnemy = target;
                    nextComboStep = 0;
                    comboUntil = Delayed(now, 3);
                    if (StepCombo(match, player, now)) return;
                    break;
                }
            }

            if (canReact && QueueAttack(match, player, target)) return;
            if (canReact && allowSkills && Roll(100 - settings.Mistake))
            {
                foreach (string slot in CastPriority)
                    if (!profile.FlankOpeners.Contains(slot) &&
                        QueueSkill(match, player, slot, target, false)) return;
                for (int slot = 1; slot <= BattleActor.EquipmentSlots; slot++)
                    if (QueueItem(match, player, slot, target)) return;
            }

            float desired = Mathf.Min(reach, profile.KeepDistance ?? reach * .8f);
            Vector2 fromTarget = actor.Position - target.Position;
            if (target.Kind == BattleUnitKind.Hero && desired > 0 && distance < desired && actor.Cooldown(BattleActor.AttackSlot) > 0)
            {
                Vector2 back = actor.Position + fromTarget.normalized * (desired - distance + actor.Stat("moveSpeed") * BattleSession.TickSeconds);
                if (!UnsafeTower(match, actor, back))
                {
                    Travel(match, actor, back);
                    return;
                }
            }

            if (distance <= reach && ClearPurpose(match, actor.Position, target.Position))
            {
                Hold(match, actor);
                return;
            }

            Vector2 goal = target.Position + fromTarget.normalized * (desired * .92f);
            if (!ClearPurpose(match, goal, target.Position)) goal = target.Position;
            Travel(match, actor, UnsafeTower(match, actor, goal) ? FriendlyCover(match, actor) : goal);
        }

        bool StepCombo(MatchSession match, MatchPlayer player, long now)
        {
            if (combo == null) return false;
            var actor = player.Actor;
            if (now >= comboUntil || !Selectable(match, actor, comboEnemy))
            {
                Clear();
                return false;
            }
            if (actor.IsCasting)
            {
                Hold(match, actor);
                return true;
            }

            while (nextComboStep < combo.Steps.Count)
            {
                string action = combo.Steps[nextComboStep];
                if (action == "flank")
                {
                    var strike = actor.Skill(combo.Steps[nextComboStep + 1]);
                    if (strike == null || !actor.HasStatus(combo.FlankStatus) || UnsafeTower(match, actor, actor.Position)) break;
                    if (FlankInRange(match, actor, comboEnemy, strike.Range))
                    {
                        nextComboStep++;
                        continue;
                    }
                    if (!FlankRoute(match, actor, comboEnemy, strike.Range, flankSide, out var goal, out _)) break;
                    Travel(match, actor, goal);
                    return true;
                }

                bool queued = action == "attack" ? QueueAttack(match, player, comboEnemy) :
                    QueueSkill(match, player, action, comboEnemy, true);
                if (!queued && nextComboStep == 0 && combo.FlankStatus != null) break;
                nextComboStep++;
                if (queued) return true;
            }
            Clear();
            return false;

            void Clear()
            {
                combo = null;
                comboEnemy = null;
                nextThink = Delayed(now, Mathf.Max(BattleSession.TickSeconds, settings.Reaction));
            }
        }

        bool PlanFlank(MatchSession match, BattleActor actor, BattleActor target, HeroAiCombo candidate)
        {
            string openerSlot = candidate.Steps[0], strikeSlot = candidate.Steps[2];
            var opener = actor.Skill(openerSlot);
            var strike = actor.Skill(strikeSlot);
            int openerRank = actor.SkillRank(openerSlot), strikeRank = actor.SkillRank(strikeSlot);
            if (actor.Cooldown(openerSlot) > 0 || actor.Cooldown(strikeSlot) > 0 ||
                !CanBegin(actor, opener, openerRank) || !CanBegin(actor, strike, strikeRank) ||
                strike.Range <= 0 || actor.Mana < Mathf.Max(0, opener.CostAt(openerRank)) + Mathf.Max(0, strike.CostAt(strikeRank)) ||
                !Fits(actor, target, strike.Target, strike.UnitTypes) || FlankInRange(match, actor, target, strike.Range)) return false;

            var offset = actor.Position - target.Position;
            float preferred = Vector2.Dot(Tangent(target.Facing), offset) >= 0 ? 1 : -1;
            float budget = actor.Stat("moveSpeed") * candidate.FlankSeconds;
            if (FlankRoute(match, actor, target, strike.Range, preferred, out _, out float distance) && distance <= budget)
                flankSide = preferred;
            else if (FlankRoute(match, actor, target, strike.Range, -preferred, out _, out distance) && distance <= budget)
                flankSide = -preferred;
            else return false;
            return true;
        }

        bool FlankRoute(MatchSession match, BattleActor actor, BattleActor target, float range, float side,
            out Vector2 goal, out float distance)
        {
            Vector2 face = target.Facing;
            Vector2 tangent = Tangent(face) * side;
            float radius = range * .72f;
            Vector2 rear = target.Position + (tangent * .5f - face * .866f) * radius;
            Vector2 offset = actor.Position - target.Position;
            bool goAround = Vector2.Dot(face, offset.normalized) > .15f;
            goal = goAround ? target.Position + tangent * radius : rear;
            distance = Vector2.Distance(actor.Position, goal) + Vector2.Distance(goal, rear);
            return SafeRoute(actor.Position, goal) && (!goAround || SafeRoute(goal, rear)) &&
                ClearPurpose(match, rear, target.Position);

            bool SafeRoute(Vector2 from, Vector2 to) => !UnsafeTower(match, actor, to) &&
                !UnsafeTower(match, actor, (from + to) * .5f) && ClearPurpose(match, from, to);
        }

        // Match the rear-hit test used by combat effects when considering a cast.
        static bool FlankInRange(MatchSession match, BattleActor actor, BattleActor target, float range) =>
            Vector2.Dot(target.Facing, (actor.Position - target.Position).normalized) < -.5f &&
            InReach(actor.Position, target.Position, range) && ClearPurpose(match, actor.Position, target.Position);

        static Vector2 Tangent(Vector2 facing) => new Vector2(-facing.y, facing.x);

        static bool SupportNeeded(MatchSession match, BattleActor caster, BattleSkill skill, HeroAiSupport support)
        {
            if (skill.Target != BattleTarget.Self || skill.Radius <= 0) return false;
            int injured = 0;
            foreach (var ally in match.Battle.Actors)
            {
                if (ally == caster || !ally.Alive || ally.Kind != BattleUnitKind.Hero || ally.Team != caster.Team ||
                    ally.Health >= ally.MaxHealth || !InReach(caster.Position, ally.Position, skill.Radius)) continue;
                float health = HealthPercent(ally);
                if (health <= support.UrgentPercent || health <= support.HealthPercent && ++injured >= support.MinInjured)
                    return true;
            }
            return false;
        }

        bool QueueAttack(MatchSession match, MatchPlayer player, BattleActor target)
        {
            var actor = player.Actor;
            var attack = actor.Attack;
            if (!Selectable(match, actor, target) || actor.HasStatus("stun") || actor.IsCasting ||
                actor.Cooldown(BattleActor.AttackSlot) > 0 || !InReach(actor.Position, target.Position, actor.AttackRange) ||
                !ClearPurpose(match, actor.Position, target.Position) ||
                !Fits(actor, target, attack?.Target ?? BattleTarget.Enemy, attack?.UnitTypes ?? BattleUnitType.All)) return false;
            if (attack != null && (actor.Mana < Mathf.Max(0, attack.CostAt(actor.SkillRank(BattleActor.AttackSlot))) ||
                !Condition(attack.Condition, player, target))) return false;
            Hold(match, actor);
            match.Battle.QueueAttack(actor, target.Position, target);
            return true;
        }

        bool QueueSkill(MatchSession match, MatchPlayer player, string slot, BattleActor enemy, bool locked)
        {
            var actor = player.Actor;
            var skill = actor.Skill(slot);
            if (actor.SkillRank(slot) <= 0 || actor.Cooldown(slot) > 0 || !CanBegin(actor, skill, actor.SkillRank(slot))) return false;
            if (profile.Support?.Slot == slot && !SupportNeeded(match, actor, skill, profile.Support)) return false;
            var target = SkillTarget(match, actor, skill, enemy, locked);
            if (target == null || !Condition(skill.Condition, player, target)) return false;
            if (profile.UseWhen.TryGetValue(slot, out var condition) && !Condition(condition, player, enemy)) return false;
            Hold(match, actor);
            match.Battle.QueueSkill(actor, slot, Aim(actor, skill, target), target);
            return true;
        }

        bool QueueItem(MatchSession match, MatchPlayer player, int slot, BattleActor enemy)
        {
            var actor = player.Actor;
            var skill = actor.ItemSkill(slot);
            if (actor.ItemCooldown(slot) > 0 || !CanBegin(actor, skill, 1)) return false;
            var target = SkillTarget(match, actor, skill, enemy, false);
            if (target == null || !Condition(skill.Condition, player, target)) return false;
            Hold(match, actor);
            match.Battle.QueueItem(actor, slot, Aim(actor, skill, target), target);
            return true;
        }

        static bool CanBegin(BattleActor actor, BattleSkill skill, int rank) => skill != null && skill.State != null &&
            !actor.IsCasting && (skill.CastWhileControlled || !actor.HasStatus("stun") && !actor.HasStatus("silence")) &&
            actor.Mana >= Mathf.Max(0, skill.CostAt(rank));

        BattleActor SkillTarget(MatchSession match, BattleActor actor, BattleSkill skill, BattleActor enemy, bool locked)
        {
            if (skill.Target == BattleTarget.Self) return Fits(actor, actor, skill.Target, skill.UnitTypes) ? actor : null;
            float range = skill.Range > 0 ? skill.Range : skill.Aim == BattleAim.Unit ? 0 : Mathf.Max(skill.Radius, actor.AttackRange);
            var target = enemy;
            if (!locked && skill.Target == BattleTarget.Ally)
                target = match.Battle.Actors.Where(ally => ally.Alive && ally.Team == actor.Team &&
                        Fits(actor, ally, skill.Target, skill.UnitTypes) && InReach(actor.Position, ally.Position, range))
                    .OrderBy(HealthPercent).FirstOrDefault();
            if (target == null || !Fits(actor, target, skill.Target, skill.UnitTypes) ||
                target.Team != actor.Team && !Selectable(match, actor, target) || !InReach(actor.Position, target.Position, range))
                return null;
            return ClearPurpose(match, actor.Position, target.Position) ? target : null;
        }

        Vector2 Aim(BattleActor actor, BattleSkill skill, BattleActor target)
        {
            Vector2 point = target.Position;
            if (skill.Aim == BattleAim.Unit || skill.Aim == BattleAim.None || target.HasStatus("stun") ||
                target.HasStatus("root") || skill.Range <= 0 || difficulty == MatchDifficulty.Easy) return point;
            float remaining = Vector2.Distance(actor.Position, target.Position);
            float horizon = Mathf.Clamp(settings.Reaction + remaining / Mathf.Max(skill.Range, 1) * .33f, 0, .55f);
            Vector2 lead = target.MoveDirection * target.Stat("moveSpeed") * horizon;
            return actor.Position + Vector2.ClampMagnitude(point + lead - actor.Position, skill.Range);
        }

        static bool Condition(BattleExpression condition, MatchPlayer player, BattleActor target)
        {
            if (condition == null) return true;
            var actor = player.Actor;
            var own = new BattleFrame(actor);
            var enemy = new BattleFrame(target);
            return condition.Evaluate(Read, actor.InvalidNumber) != 0;

            float Read(string name)
            {
                if (name.StartsWith("self.", StringComparison.OrdinalIgnoreCase)) return own.Read(name.Substring(5), actor.Id);
                if (name.StartsWith("target.", StringComparison.OrdinalIgnoreCase)) return enemy.Read(name.Substring(7), actor.Id);
                if (name.StartsWith("skillRank", StringComparison.OrdinalIgnoreCase) && name.Length > 9)
                    return actor.SkillRank(name.Substring(9));
                if (name.StartsWith("cooldown", StringComparison.OrdinalIgnoreCase) && name.Length > 8)
                {
                    string slot = name.Substring(8);
                    return actor.Cooldown(Names.Equals(slot, "attack") ? BattleActor.AttackSlot : slot);
                }
                switch (name.ToLowerInvariant())
                {
                    case "distance": return Vector2.Distance(actor.Position, target.Position);
                    case "targethealth": return HealthPercent(target);
                    case "level": return player.Level;
                    default: return own.Read(name, actor.Id);
                }
            }
        }

        bool Known(MatchSession match, BattleActor actor, BattleActor target) =>
            match.IsVisible(actor.Team, target);

        bool Selectable(MatchSession match, BattleActor actor, BattleActor target) =>
            target != null && target.Alive && (match.Battle.TargetAllowed?.Invoke(actor, target) ?? true) &&
            (target == actor || !target.HasStatus("untargetable") &&
                (target.Team == actor.Team || !target.HasStatus("invisible") && Known(match, actor, target)));

        static bool Fits(BattleActor actor, BattleActor target, BattleTarget relationship, BattleUnitType types)
        {
            BattleUnitType flag = target.Kind == BattleUnitKind.Hero ? BattleUnitType.Hero :
                target.Kind == BattleUnitKind.Minion ? BattleUnitType.Minion :
                target.Kind == BattleUnitKind.Monster ? BattleUnitType.Monster :
                target.Kind == BattleUnitKind.Summon ? BattleUnitType.Summon : BattleUnitType.Structure;
            if ((types & flag) == 0) return false;
            switch (relationship)
            {
                case BattleTarget.Self: return actor == target;
                case BattleTarget.Ally: return actor.Team == target.Team;
                case BattleTarget.Any: return true;
                default: return actor.Team != target.Team;
            }
        }
    }
}

