using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    public sealed partial class BattleSession
    {
        public const float TickSeconds = 1f / 30f;
        const int EffectsPerTick = 64;
        const int ProjectileLimit = 300, AreaLimit = 100, SummonLimit = 30;

        readonly List<BattleActor> actors = new List<BattleActor>();
        readonly List<BattleProjectile> projectiles = new List<BattleProjectile>();
        readonly List<BattleArea> areas = new List<BattleArea>();
        readonly List<BattlePlayEvent> playEvents = new List<BattlePlayEvent>();
        readonly List<BattleItemUse> itemUses = new List<BattleItemUse>();
        readonly List<BattleHealthFeedback> healthFeedback = new List<BattleHealthFeedback>();
        readonly List<BattleDeathEvent> deathEvents = new List<BattleDeathEvent>();
        readonly List<BattleRun> initialStates = new List<BattleRun>();
        readonly List<Command> commands = new List<Command>();
        readonly Dictionary<BattleActor, BattleFrame> snapshots = new Dictionary<BattleActor, BattleFrame>();
        readonly List<Signal> nextSignals = new List<Signal>();
        readonly SortedDictionary<long, List<Work>> delayed = new SortedDictionary<long, List<Work>>();
        readonly List<Work> effects = new List<Work>();
        readonly Dictionary<BattleActor, int> prepared = new Dictionary<BattleActor, int>();
        readonly HashSet<string> logged = new HashSet<string>(StringComparer.Ordinal);
        readonly Func<BattleActor, Vector2, Vector2, Vector2> moveBody;
        readonly Action<string> log;
        readonly System.Random random = new System.Random();
        int nextId;

        public IReadOnlyList<BattleActor> Actors => actors;
        public IReadOnlyList<BattleProjectile> Projectiles => projectiles;
        public IReadOnlyList<BattleArea> Areas => areas;
        public IReadOnlyList<BattlePlayEvent> PlayEvents => playEvents;
        public IReadOnlyList<BattleItemUse> ItemUses => itemUses;
        public IReadOnlyList<BattleHealthFeedback> HealthFeedback => healthFeedback;
        public IReadOnlyList<BattleDeathEvent> DeathEvents => deathEvents;
        public long Tick { get; private set; }
        public BattleResult Result { get; private set; }
        public int WinningTeam { get; private set; } = -1;

        public BattleSession(Func<BattleActor, Vector2, Vector2, Vector2> moveBody = null, Action<string> log = null)
        {
            this.moveBody = moveBody;
            this.log = log;
        }

        public BattleActor AddHero(HeroPack hero, int team, Vector2 position)
        {
            if (hero == null) throw new ArgumentNullException(nameof(hero));
            var stats = new Dictionary<string, float>(BattleActor.Names) { ["moveSpeed"] = hero.MoveSpeed };
            var actor = Add(hero.Name, BattleUnitKind.Hero, team, position, hero, stats, null, null, null);
            if (TryState(actor, actor.Book?.StartState, out var passive))
            {
                actor.Passive = Run(actor, passive, null, null, position, actor.Facing, 1, passive.Time <= 0);
                initialStates.Add(actor.Passive);
                actor.SetHealth(actor.MaxHealth);
                actor.Mana = Mathf.Max(0, actor.Stat("maxMana"));
            }
            return actor;
        }

        public BattleActor AddUnit(string name, BattleUnitKind kind, int team, Vector2 position,
            IReadOnlyDictionary<string, float> stats = null, IEnumerable<string> immunities = null) =>
            Add(name, kind, team, position, null, stats, immunities, null, null);

        BattleActor Add(string name, BattleUnitKind kind, int team, Vector2 position, HeroPack hero,
            IReadOnlyDictionary<string, float> stats, IEnumerable<string> immunities, BattleActor owner, string model,
            string packageRoot = null, BattleBook unitBook = null)
        {
            var actor = new BattleActor(++nextId, name, kind, team, Finite(position), hero, stats, immunities, owner, model, packageRoot, unitBook);
            actor.Now = Tick;
            actor.InvalidNumber = () => BadNumber(actor, null);
            actors.Add(actor);
            return actor;
        }

        public void QueueMove(BattleActor actor, Vector2 intent)
        {
            if (actor != null) actor.MoveIntent = Vector2.ClampMagnitude(Finite(intent), 1);
        }

        public void QueueAttack(BattleActor actor, Vector2 point, BattleActor target = null) =>
            commands.Add(new Command(actor, BattleActor.AttackSlot, Finite(point), target));

        public void QueueSkill(BattleActor actor, string slot, Vector2 point, BattleActor target = null)
        {
            if (!string.IsNullOrEmpty(slot)) commands.Add(new Command(actor, slot, Finite(point), target));
        }

        public void Step()
        {
            Tick++;
            playEvents.Clear();
            itemUses.Clear();
            healthFeedback.Clear();
            deathEvents.Clear();
            foreach (var state in initialStates) Play(state.Source, null, state.Point, state.State.Anim, null, null);
            initialStates.Clear();
            effects.Clear();
            prepared.Clear();
            packets.Clear();
            changes.Clear();

            // Events created by this tick stay queued for the following tick.
            var ready = nextSignals.ToArray();
            nextSignals.Clear();
            AdvanceClocks();
            Capture();
            UpdateSummonIntents();

            foreach (var actor in actors)
            {
                var target = TauntTarget(actor, Frame(actor));
                if (target != null) Begin(new Command(actor, BattleActor.AttackSlot, Frame(target).Position, target), true);
            }
            foreach (var command in commands) Begin(command);
            commands.Clear();
            ApplyWorldCommands();
            foreach (var actor in actors)
            {
                if (Frame(actor).Health <= 0) continue;
                foreach (var run in actor.Runs()) Poll(run);
            }
            foreach (var signal in ready) Respond(signal);
            foreach (var signal in stateEnds) Respond(signal);
            stateEnds.Clear();
            if (delayed.TryGetValue(Tick, out var due))
            {
                effects.AddRange(due);
                delayed.Remove(Tick);
            }

            AdvanceProjectiles();
            AdvanceAreas();
            MoveActors();
            ExecuteEffects();
            ApplyGearFollowUps();
            ResolvePackets();
            CommitVariables();
            CheckCrystals();
            actors.RemoveAll(actor => actor.Owner != null && actor.DeadAt < Tick - 1);
        }

        readonly List<Signal> stateEnds = new List<Signal>();

        void AdvanceClocks()
        {
            foreach (var actor in actors)
            {
                actor.Now = Tick;
                if (actor.Alive && actor.Despawn <= Tick)
                {
                    actor.Health = 0;
                    actor.DeadAt = Tick;
                }
                actor.Shields.RemoveAll(shield => shield.Ends <= Tick || shield.Amount <= 0);
                actor.Statuses.RemoveAll(status => status.Ends <= Tick);
                actor.UpdateAirborneHeight();
                actor.Modifiers.RemoveAll(modifier => modifier.Ends <= Tick);
                Expire(ref actor.Passive);
                Expire(ref actor.Stance);
                Expire(ref actor.Action);
                for (int index = actor.TimedRuns.Count - 1; index >= 0; index--)
                {
                    var run = actor.TimedRuns[index];
                    if (run.Ends > Tick) continue;
                    actor.TimedRuns.RemoveAt(index);
                    stateEnds.Add(new Signal(BattleTriggerKind.OnEnd, actor, run.Target, run, run.Point));
                }

                if (actor.Alive)
                {
                    float health = actor.Sanitize(actor.Health + actor.Stat("healthRegen") * TickSeconds);
                    float mana = actor.Sanitize(actor.Mana + actor.Stat("manaRegen") * TickSeconds);
                    actor.Health = Mathf.Clamp(health, 0, actor.MaxHealth);
                    actor.Mana = Mathf.Clamp(mana, 0, Mathf.Max(0, actor.Stat("maxMana")));
                    if (!actor.Alive)
                    {
                        actor.DeadAt = Tick;
                        deathEvents.Add(new BattleDeathEvent(actor, null));
                        nextSignals.Add(new Signal(BattleTriggerKind.OnDeath, actor, null, actor.Action, actor.Position));
                    }
                }
            }
        }

        void Expire(ref BattleRun run)
        {
            if (run == null || run.Ends > Tick) return;
            stateEnds.Add(new Signal(BattleTriggerKind.OnEnd, run.Source, run.Target, run, run.Point));
            run = null;
        }

        void Capture()
        {
            // The lookup includes only actors in this tick. Each actor owns its reusable frame.
            snapshots.Clear();
            foreach (var actor in actors) snapshots.Add(actor, actor.CaptureFrame());
        }

        BattleFrame Frame(BattleActor actor) =>
            actor != null && snapshots.TryGetValue(actor, out var frame) ? frame : null;

        BattleActor TauntTarget(BattleActor actor, BattleFrame frame)
        {
            if (actor.IsStructure) return null;
            BattleActor target = null;
            long expires = 0;
            foreach (var taunt in frame.Taunts)
            {
                if (taunt.Ends < expires || !Selectable(actor, taunt.Source, BattleTarget.Enemy, BattleUnitType.All,
                    frame.Position, float.PositiveInfinity)) continue;
                target = taunt.Source;
                expires = taunt.Ends;
            }
            return target;
        }

        void Begin(Command command, bool forcedAttack = false)
        {
            var source = command.Actor;
            var frame = Frame(source);
            if (frame == null || frame.Health <= 0) return;
            var gear = command.Gear;
            if (gear != null ? !gear.Equipped || source.ItemCooldown(gear) > 0 : source.Cooldown(command.Slot) > 0) return;
            bool attack = command.Slot == BattleActor.AttackSlot;
            bool wardAttack = attack && command.Target?.Kind == BattleUnitKind.Ward;
            if (wardAttack && source.Kind != BattleUnitKind.Hero) return;
            var skill = gear?.Item.Active ?? (attack ? source.Attack : source.Skill(command.Slot));
            if (!attack && skill == null) return;
            bool canCastWhileControlled = !attack && skill.CastWhileControlled;
            if (!canCastWhileControlled && (source.Action != null || frame.Has("airborne") || frame.Has("stun") ||
                !attack && frame.Has("silence") || !forcedAttack && TauntTarget(source, frame) != null)) return;

            BattleTarget relationship = wardAttack ? BattleTarget.Enemy : skill?.Target ?? BattleTarget.Enemy;
            BattleUnitType types = wardAttack ? BattleUnitType.Ward : skill?.UnitTypes ?? BattleUnitType.All;
            float range = Mathf.Max(0, skill == null || attack && source.Hero == null && skill.Range <= 0
                ? frame.Stat("attackRange") : skill.Range);
            Vector2 point = command.Point;
            var target = relationship == BattleTarget.Self && (!attack || command.Target == null) ? source : command.Target;
            if (!Selectable(source, target, relationship, types, frame.Position, range))
            {
                if (attack && command.Target != null) return;
                target = null;
            }
            BattleAim aim = wardAttack ? BattleAim.Unit : skill?.Aim ?? BattleAim.Unit;
            if (target == null && (attack || aim == BattleAim.Unit))
                target = Closest(source, point, frame.Position, range, relationship, types);
            if ((attack || aim == BattleAim.Unit) && target == null) return;

            if (aim == BattleAim.Unit) point = Frame(target).Position;
            else if (aim == BattleAim.Point) point = frame.Position + Vector2.ClampMagnitude(point - frame.Position, range);
            Vector2 direction = aim == BattleAim.None ? source.Facing : Facing(point - frame.Position, frame.Facing);
            int rank = gear == null ? source.SkillRank(command.Slot) : 1;
            if (skill != null && rank <= 0) return; // 还没学的技能（0 级）放不出来。
            if (skill == null)
            {
                float speed = frame.Stat("attackSpeed");
                if (speed <= 0 || !AllowsDamage(source, target)) return;
                SetCooldown(source, command.Slot, 1 / speed);
                if (!source.IsStructure) source.Facing = direction;
                if (wardAttack) HitWard(source, target, null);
                else
                {
                    AddPacket(source, target, null, frame.Stat("physicalAttack"), "physical", false, basic: true);
                    EmitHit(source, target, null, Frame(target).Position);
                }
                Play(source, target, frame.Position, "attack", null, AttackWindupSound(source));
                return;
            }

            var definitions = gear?.Item.Battle ?? (attack ? source.AttackBook ?? source.Book : source.SkillBook(command.Slot));
            if (!TryState(definitions, skill.State, out var definition)) return;
            var run = Run(source, definition, skill, target, point, direction, rank, false, gear, definitions: definitions);
            run.WardAttack = wardAttack;
            run.ActionSlot = command.Slot;
            if (skill.Condition != null && skill.Condition.Evaluate(key => Resolve(key, run, source, target, point, 0),
                () => BadNumber(source, null)) == 0) return;
            float cost = Mathf.Max(0, skill.CostAt(rank));
            if (source.Mana < cost) return;

            float cooldown = skill.CooldownAt(rank);
            if (attack)
            {
                float speed = frame.Stat("attackSpeed");
                if (speed <= 0) return;
                float baseSpeed = source.BaseStats.TryGetValue("attackSpeed", out float original) ? original : 1;
                cooldown = cooldown > 0 ? cooldown * baseSpeed / speed : 1 / speed;
            }
            else if (gear == null && source.Kind == BattleUnitKind.Hero)
                cooldown = BattleActor.ReduceSkillCooldown(cooldown, frame.Stat("cooldownReduction"));
            source.Mana -= cost;
            if (!attack && gear == null) ArmSpellblade(source);
            if (gear == null) SetCooldown(source, command.Slot, cooldown);
            else
            {
                source.ItemCooldowns[gear.Item.Key] = cooldown > 0 ? Expiry(cooldown) : Tick;
                itemUses.Add(new BattleItemUse(source, gear.Slot, gear.Item));
            }
            if (!source.IsStructure) source.Facing = direction;
            if (source.Action == null) source.Action = run;
            else source.TimedRuns.Add(run);
            string windup = attack && !definition.Effects.Any(effect => effect.Type == BattleEffectType.Projectile ||
                effect.Type == BattleEffectType.Play && effect.Sound != null) ? AttackWindupSound(source) : null;
            Play(source, target, frame.Position, definition.Anim, null, windup);
            foreach (var effect in definition.Effects)
            {
                if (effect.TriggerKind == BattleTriggerKind.Key) Prepare(effect, run, null);
            }
        }

        BattleRun Run(BattleActor actor, BattleState state, BattleSkill skill, BattleActor target, Vector2 point,
            Vector2 direction, int rank, bool persistent, BattleGear gear = null, bool gearPassive = false,
            BattleBook definitions = null) =>
            new BattleRun(actor, state, skill, target, point, direction, Tick,
                persistent ? long.MaxValue : Expiry(state.Time), rank, definitions ?? gear?.Item.Battle ?? actor.Book,
                gear, gearPassive);

        static bool TryState(BattleActor actor, string id, out BattleState state) => TryState(actor.Book, id, out state);

        static bool TryState(BattleBook book, string id, out BattleState state)
        {
            state = null;
            return id != null && book != null && book.States.TryGetValue(id, out state);
        }

        void Poll(BattleRun run)
        {
            foreach (var effect in run.State.Effects)
            {
                if (effect.TriggerKind == BattleTriggerKind.Condition) Prepare(effect, run, null);
            }
        }

        void Respond(Signal signal)
        {
            if (Frame(signal.Source) == null) return;
            if (signal.Kind == BattleTriggerKind.OnEnd)
            {
                RespondRun(signal.Origin, signal);
                return;
            }

            var definitions = signal.Origin?.Definitions ?? signal.Source.Book;
            if (signal.References != null && definitions != null)
            {
                foreach (string name in signal.References)
                {
                    if (definitions.Effects.TryGetValue(name, out var effect) &&
                        (effect.TriggerKind == signal.Kind || effect.TriggerKind == BattleTriggerKind.Condition))
                        Prepare(effect, signal.Origin, signal, true);
                }
            }

            if (!signal.NotifyRuns) return;
            var ownerFrame = Frame(signal.Source);
            foreach (var run in ownerFrame.Runs)
            {
                if (run != ownerFrame.Action || run == signal.Origin) RespondRun(run, signal);
            }
            if (signal.Origin != null && !Frame(signal.Source).Runs.Contains(signal.Origin))
                RespondRun(signal.Origin, signal);
        }

        void RespondRun(BattleRun run, Signal signal)
        {
            if (run == null) return;
            foreach (var effect in run.State.Effects)
            {
                if (effect.TriggerKind == signal.Kind) Prepare(effect, run, signal, run.GearPassive);
            }
        }

        static readonly string[] NumberFields =
        {
            "amount", "scale", "multiplier", "time", "speed", "range", "width", "radius", "length", "interval", "count",
            "distance", "arc", "add", "set", "mul"
        };

        void Prepare(BattleEffect effect, BattleRun run, Signal signal, bool direct = false)
        {
            if (run == null || Frame(run.Source) == null || run.GearPassive && !run.Gear.Equipped) return;
            if (run.WardAttack && effect.Type != BattleEffectType.Projectile && effect.Type != BattleEffectType.Damage &&
                effect.Type != BattleEffectType.Play) return;

            // Linked callbacks run for each contact or area pulse. An authored repeat can throttle them by target.
            bool track = !direct || effect.Repeat > 0;
            var trigger = (effect.Name, effect.Repeat > 0 ? signal?.Target?.Id ?? 0 : 0);
            if (track && run.NextEffect.TryGetValue(trigger, out long next) && Tick < next) return;
            var source = run.Source;
            prepared.TryGetValue(source, out int count);
            if (count >= EffectsPerTick)
            {
                WarnOnce(source, effect, "每单位每拍最多执行 64 个效果");
                return;
            }
            BattleActor eventTarget = signal != null ? signal.Target : run.Target;
            Vector2 point = signal != null ? signal.Point : run.Point;
            BattleActor target = Recipient(effect, run, eventTarget);
            bool targetExists = target != null && Frame(target) != null;
            if (!targetExists && NeedsTarget(effect.Type)) return;
            Func<string, float> resolve = key => Resolve(key, run, source, eventTarget ?? target, point, signal?.Damage ?? 0);
            Action invalid = () => BadNumber(source, effect);
            if (effect.Condition != null && effect.Condition.Evaluate(resolve, invalid) == 0) return;
            if (track) run.NextEffect[trigger] = effect.Repeat > 0 ? Expiry(effect.Repeat) : long.MaxValue;
            if (effect.Chance < 100 && random.NextDouble() * 100 >= effect.Chance) return;

            prepared[source] = count + 1;
            var work = new Work(effect, run, target, eventTarget, point, signal?.Kind);
            foreach (string field in NumberFields)
            {
                var value = effect.Value(field, run.Rank);
                if (value != null) work.Values[field] = value.Evaluate(resolve, invalid);
            }
            if (effect.HasVisual)
            {
                foreach (string field in BattleVfxSpec.Numbers)
                {
                    var value = effect.Value(field, run.Rank);
                    if (value != null) work.Values[field] = value.Evaluate(resolve, invalid);
                }
                work.Visual = new BattleVfxSpec(effect, work.Values, run.Gear?.Item.PackageRoot ?? source.PackageRoot);
            }
            if (effect.Delay > 0)
            {
                long due = Expiry(effect.Delay);
                if (!delayed.TryGetValue(due, out var batch)) delayed[due] = batch = new List<Work>();
                batch.Add(work);
            }
            else effects.Add(work);
        }

        BattleActor Recipient(BattleEffect effect, BattleRun run, BattleActor target)
        {
            if (run.WardAttack && target == run.Target) return target;
            if (effect.Type == BattleEffectType.SetVar && BattleActor.Names.Equals(effect.Text("on"), "target"))
                return target;
            var explicitTarget = effect.Target;
            if (explicitTarget == BattleTarget.Self) return run.Source;
            if (!explicitTarget.HasValue && SelfByDefault(effect.Type)) return run.Source;

            BattleTarget relationship = explicitTarget ?? run.Skill?.Target ?? BattleTarget.Enemy;
            BattleUnitType kinds = effect.UnitTypes ?? run.Skill?.UnitTypes ?? BattleUnitType.Combatants;
            return target != null && Fits(run.Source, target, relationship, kinds) ? target : null;
        }

        static bool SelfByDefault(BattleEffectType effect) =>
            effect == BattleEffectType.Heal || effect == BattleEffectType.Shield || effect == BattleEffectType.Cleanse ||
            effect == BattleEffectType.Stat || effect == BattleEffectType.SetVar || effect == BattleEffectType.SetState ||
            effect == BattleEffectType.SetAttack || effect == BattleEffectType.SetSkill || effect == BattleEffectType.Cooldown;

        static bool NeedsTarget(BattleEffectType effect) =>
            effect != BattleEffectType.Projectile && effect != BattleEffectType.Area && effect != BattleEffectType.Summon &&
            effect != BattleEffectType.Dash && effect != BattleEffectType.Play;

        float Resolve(string name, BattleRun run, BattleActor source, BattleActor target, Vector2 point, float damage)
        {
            var owner = Frame(source);
            var other = Frame(target);
            if (name.StartsWith("self.", StringComparison.OrdinalIgnoreCase)) return owner?.Read(name.Substring(5), source.Id) ?? 0;
            if (name.StartsWith("target.", StringComparison.OrdinalIgnoreCase)) return other?.Read(name.Substring(7), source.Id) ?? 0;
            if (name.StartsWith("skillRank", StringComparison.OrdinalIgnoreCase))
                return name.Length == 9 ? run?.Rank ?? 1 : owner?.SkillRank(name.Substring(9)) ?? 0;
            if (name.StartsWith("cooldown", StringComparison.OrdinalIgnoreCase) && name.Length > 8)
            {
                string slot = name.Substring(8);
                if (BattleActor.Names.Equals(slot, "attack")) slot = BattleActor.AttackSlot;
                return owner?.Cooldown(slot) ?? 0;
            }
            switch (name.ToLowerInvariant())
            {
                case "time": return run == null ? 0 : (Tick - run.Started) * TickSeconds;
                case "distance": return owner == null ? 0 : Vector2.Distance(owner.Position, other?.Position ?? point);
                case "damagedealt": return damage;
                case "behind": return owner != null && other != null &&
                    Vector2.Dot(other.Facing, (owner.Position - other.Position).normalized) < -.5f ? 1 : 0;
                default: return owner?.Read(name, source.Id) ?? 0;
            }
        }

        void MoveActors()
        {
            foreach (var actor in actors)
            {
                var frame = Frame(actor);
                if (frame.Health <= 0 || frame.Has("airborne")) continue;
                Vector2 delta = Vector2.zero;
                if (actor.DashDistance > 0)
                {
                    float travel = Mathf.Min(actor.DashDistance, actor.DashSpeed * TickSeconds);
                    actor.DashDistance -= travel;
                    if (actor.DashArc > 0)
                        actor.DashHeight = BattleActor.ArcHeight(actor.DashArc, 1 - actor.DashDistance / actor.DashLength);
                    delta = actor.DashDirection * travel;
                }
                else if (!frame.Has("stun") && !frame.Has("root"))
                {
                    Vector2 intent = actor.MoveIntent;
                    var target = TauntTarget(actor, frame);
                    if (target != null)
                    {
                        Vector2 offset = Frame(target).Position - frame.Position;
                        float range = actor.AttackRange;
                        intent = offset.sqrMagnitude <= range * range ? Vector2.zero : offset.normalized;
                    }
                    delta = intent * (Mathf.Max(0, frame.Stat("moveSpeed")) * TickSeconds);
                }
                if (delta.sqrMagnitude <= 0) continue;

                Vector2 start = frame.Position;
                actor.Position = Finite(moveBody != null ? moveBody(actor, start, delta) : start + delta, start);
                actor.Facing = Facing(actor.Position - start, actor.Facing);
            }
        }

        void UpdateSummonIntents()
        {
            foreach (var summon in actors)
            {
                if (summon.Owner == null || !summon.Alive) continue;
                if (summon.SummonAi == BattleSummonAi.Still) continue;
                if (summon.SummonAi == BattleSummonAi.Follow)
                {
                    Vector2 direction = summon.Owner.Position - summon.Position;
                    summon.MoveIntent = direction.sqrMagnitude > 100 * 100 ? direction.normalized : Vector2.zero;
                    continue;
                }
                var nearest = Closest(summon, summon.Position, summon.Position, float.PositiveInfinity,
                    BattleTarget.Enemy, BattleUnitType.All);
                summon.MoveIntent = Vector2.zero;
                if (nearest == null) continue;
                float range = Mathf.Max(0, Frame(summon).Stat("attackRange"));
                Vector2 toward = nearest.Position - summon.Position;
                if (toward.sqrMagnitude > range * range) summon.MoveIntent = toward.normalized;
                else QueueAttack(summon, nearest.Position, nearest);
            }
        }

        BattleActor Closest(BattleActor source, Vector2 point, Vector2 origin, float range,
            BattleTarget relationship, BattleUnitType types)
        {
            BattleActor nearest = null;
            float distance = float.PositiveInfinity;
            foreach (var actor in actors)
            {
                if (!Selectable(source, actor, relationship, types, origin, range)) continue;
                float candidate = (point - Frame(actor).Position).sqrMagnitude;
                if (candidate >= distance) continue;
                distance = candidate;
                nearest = actor;
            }
            return nearest;
        }

        bool Selectable(BattleActor source, BattleActor target, BattleTarget relationship,
            BattleUnitType types, Vector2 origin, float range)
        {
            var frame = Frame(target);
            return frame != null && frame.Health > 0 && Fits(source, target, relationship, types) &&
                AllowsTarget(source, target) && AllowsSelection(source, target) &&
                (source == target || !frame.Has("untargetable") && (source.Team == target.Team || !frame.Has("invisible"))) &&
                (frame.Position - origin).sqrMagnitude <= range * range;
        }

        static bool Fits(BattleActor source, BattleActor target, BattleTarget relationship, BattleUnitType types)
        {
            if ((types & FilterKind(target.Kind)) == 0) return false;
            switch (relationship)
            {
                case BattleTarget.Self: return source == target;
                case BattleTarget.Ally: return source.Team == target.Team;
                case BattleTarget.Any: return true;
                default: return source.Team != target.Team;
            }
        }

        static BattleUnitType FilterKind(BattleUnitKind kind)
        {
            switch (kind)
            {
                case BattleUnitKind.Hero: return BattleUnitType.Hero;
                case BattleUnitKind.Minion: return BattleUnitType.Minion;
                case BattleUnitKind.Monster: return BattleUnitType.Monster;
                case BattleUnitKind.Summon: return BattleUnitType.Summon;
                case BattleUnitKind.Ward: return BattleUnitType.Ward;
                default: return BattleUnitType.Structure;
            }
        }

        void EmitHit(BattleActor source, BattleActor target, BattleRun run, Vector2 point, IReadOnlyList<string> names = null) =>
            nextSignals.Add(new Signal(BattleTriggerKind.OnHit, source, target, run, point, references: names));

        static string AttackWindupSound(BattleActor source) =>
            source.Kind == BattleUnitKind.Tower ? "tower_shot" : "attack_swing";

        void Play(BattleActor source, BattleActor target, Vector2 point, string anim, string vfx, string soundFallback,
            float radius = 58f, BattleVfxSpec visual = null, Vector2? direction = null, bool propOnly = false,
            BattleEffect soundEffect = null)
        {
            if (!string.IsNullOrEmpty(anim) || !string.IsNullOrEmpty(vfx) || soundEffect?.Sound != null ||
                soundFallback != null || visual?.PropPath != null)
                playEvents.Add(new BattlePlayEvent(source, target, point, anim, vfx, soundFallback, radius,
                    visual, direction ?? source.Facing, propOnly, soundEffect));
        }

        void SetCooldown(BattleActor actor, string slot, float seconds) =>
            actor.Cooldowns[slot] = seconds > 0 ? Expiry(seconds) : Tick;

        long Expiry(float seconds) => AddTicks(Tick, InTicks(seconds));
        static long AddTicks(long point, long ticks) => ticks >= long.MaxValue - point ? long.MaxValue : point + ticks;

        static long InTicks(float seconds)
        {
            double ticks = Math.Ceiling(seconds * 30.0 - 0.00001);
            return ticks >= long.MaxValue ? long.MaxValue : Math.Max(1, (long)ticks);
        }

        internal static float Number(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0 : value;
        static Vector2 Finite(Vector2 vector, Vector2 fallback = default) =>
            float.IsNaN(vector.x) || float.IsNaN(vector.y) || float.IsInfinity(vector.x) || float.IsInfinity(vector.y)
                ? fallback : vector;
        static Vector2 Facing(Vector2 vector, Vector2 fallback) => vector.sqrMagnitude > 0.0001f ? vector.normalized : fallback;

        void BadNumber(BattleActor actor, BattleEffect effect) =>
            WarnOnce(actor, effect, "计算结果不是有限数字，已按 0 处理");

        void WarnOnce(BattleActor actor, BattleEffect effect, string message)
        {
            string from = effect?.File ?? actor.Hero?.SourceFile ?? actor.Name;
            if (logged.Add(from + message)) log?.Invoke($"{from} — {message}");
        }

        readonly struct Command
        {
            internal readonly BattleActor Actor, Target;
            internal readonly string Slot;
            internal readonly Vector2 Point;

            internal readonly BattleGear Gear;

            internal Command(BattleActor actor, string slot, Vector2 point, BattleActor target, BattleGear gear = null)
            {
                Actor = actor;
                Slot = slot;
                Point = point;
                Target = target;
                Gear = gear;
            }
        }

        sealed class Signal
        {
            internal readonly BattleTriggerKind Kind;
            internal readonly BattleActor Source, Target;
            internal readonly BattleRun Origin;
            internal readonly Vector2 Point;
            internal readonly float Damage;
            internal readonly IReadOnlyList<string> References;
            internal readonly bool NotifyRuns;

            internal Signal(BattleTriggerKind kind, BattleActor source, BattleActor target, BattleRun origin,
                Vector2 point, float damage = 0, IReadOnlyList<string> references = null, bool notifyRuns = true)
            {
                Kind = kind;
                Source = source;
                Target = target;
                Origin = origin;
                Point = point;
                Damage = damage;
                References = references;
                NotifyRuns = notifyRuns;
            }
        }

        sealed class Work
        {
            internal readonly BattleEffect Effect;
            internal readonly BattleRun Run;
            internal readonly BattleActor Target, EventTarget;
            internal readonly Vector2 Point;
            internal readonly BattleTriggerKind? SignalKind;
            internal readonly Dictionary<string, float> Values = new Dictionary<string, float>(BattleActor.Names);
            internal BattleVfxSpec Visual;
            internal BattleActor Source => Run.Source;

            internal Work(BattleEffect effect, BattleRun run, BattleActor target, BattleActor eventTarget, Vector2 point,
                BattleTriggerKind? signalKind)
            {
                Effect = effect;
                Run = run;
                Target = target;
                EventTarget = eventTarget;
                Point = point;
                SignalKind = signalKind;
            }

            internal float Value(string key, float fallback = 0) => Values.TryGetValue(key, out float value) ? value : fallback;
        }
    }
}
