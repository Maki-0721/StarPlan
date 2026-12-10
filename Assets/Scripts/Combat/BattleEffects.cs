using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    public sealed partial class BattleSession
    {
        readonly List<Packet> packets = new List<Packet>();
        readonly Dictionary<(BattleActor target, int marker, string name), VariableChange> changes =
            new Dictionary<(BattleActor target, int marker, string name), VariableChange>();

        void ExecuteEffects()
        {
            var count = new Dictionary<BattleActor, int>();
            foreach (var work in effects.OrderBy(item => item.Source.Id).ThenBy(item => item.Run.Gear?.Slot ?? 0)
                .ThenBy(item => item.Run.Gear == null ? item.Effect.Order : item.Effect.Line))
            {
                if (work.Run.GearPassive && !work.Run.Gear.Equipped) continue;
                count.TryGetValue(work.Source, out int already);
                if (already >= EffectsPerTick)
                {
                    WarnOnce(work.Source, work.Effect, "每单位每拍最多执行 64 个效果");
                    continue;
                }
                count[work.Source] = already + 1;
                ExecuteEffect(work);
            }
        }

        void ExecuteEffect(Work work)
        {
            var target = work.Target;
            var source = work.Source;
            var effect = work.Effect;
            string soundFallback = null;
            bool soundHere = true;
            switch (effect.Type)
            {
                case BattleEffectType.Damage:
                    if (!HitIsValid(work)) return;
                    if (work.Run.WardAttack)
                    {
                        if (target == work.Run.Target && HitWard(source, target, work.Run) && work.Visual != null)
                            EmitEffectCue(work, false, null, false);
                        return;
                    }
                    ConfirmHit(work);
                    float raw = Checked(work, (work.Value("amount") + work.Value("scale")) * work.Value("multiplier", 1));
                    AddPacket(source, target, work.Run, raw, effect.Text("kind", "physical"), false, effect,
                        basic: work.Run.ActionSlot == BattleActor.AttackSlot);
                    soundHere = false;
                    break;
                case BattleEffectType.Heal:
                    if (!Damageable(target)) return;
                    AddPacket(source, target, work.Run, Checked(work, work.Value("amount") + work.Value("scale")), "heal", false, effect);
                    soundHere = false;
                    break;
                case BattleEffectType.Shield:
                    if (!Damageable(target)) return;
                    float shield = Checked(work, work.Value("amount") + work.Value("scale"));
                    if (shield > 0)
                    {
                        target.Shields.Add(new BattleShield { Amount = shield, Ends = Expiry(work.Value("time")) });
                        soundFallback = "shield";
                    }
                    else soundHere = false;
                    break;
                case BattleEffectType.InstantKill:
                    if (!HitIsValid(work)) return;
                    ConfirmHit(work);
                    AddPacket(source, target, work.Run, 0, null, true, effect);
                    soundHere = false;
                    break;
                case BattleEffectType.Projectile:
                    Launch(work);
                    return;
                case BattleEffectType.Area:
                    PlaceArea(work);
                    return;
                case BattleEffectType.Summon:
                    soundHere = SpawnSummons(work);
                    break;
                case BattleEffectType.Dash:
                    soundHere = StartDash(work);
                    if (soundHere) soundFallback = "dash";
                    break;
                case BattleEffectType.AddStatus:
                    if (!AddStatus(work)) return;
                    if (BattleActor.Names.Equals(effect.Text("status"), "stun")) soundFallback = "stun";
                    break;
                case BattleEffectType.Cleanse:
                    target.Statuses.RemoveAll(status => IsNegative(status.Name));
                    break;
                case BattleEffectType.Stat:
                    ModifyStat(work);
                    break;
                case BattleEffectType.SetVar:
                    CollectVariable(work);
                    break;
                case BattleEffectType.SetState:
                    ChangeState(work);
                    break;
                case BattleEffectType.SetAttack:
                    target.AttackName = effect.Text("attack");
                    target.AttackBook = work.Run.Definitions;
                    break;
                case BattleEffectType.SetSkill:
                    string skillSlot = effect.Text("slot");
                    target.Slots[skillSlot] = effect.Text("skill");
                    target.SlotBooks[skillSlot] = work.Run.Definitions;
                    break;
                case BattleEffectType.Cooldown:
                    string slot = effect.Text("slot");
                    if (BattleActor.Names.Equals(slot, "attack")) slot = BattleActor.AttackSlot;
                    if (work.Values.ContainsKey("set")) SetCooldown(target, slot, work.Value("set") + work.Value("add"));
                    else
                    {
                        target.Cooldowns.TryGetValue(slot, out long expires);
                        double delta = Math.Ceiling(work.Value("add") * 30.0 - .00001);
                        long start = Math.Max(Tick, expires);
                        if (delta >= long.MaxValue - start) target.Cooldowns[slot] = long.MaxValue;
                        else if (delta <= Tick - start) target.Cooldowns[slot] = Tick;
                        else target.Cooldowns[slot] = start + (long)delta;
                    }
                    break;
                case BattleEffectType.Play:
                    if (effect.Sound != null && work.Run.Skill != null && work.Run.Skill == source.Attack &&
                        work.Run.State.Effects.Contains(effect) && !work.Run.State.Effects.Any(item => item.Type == BattleEffectType.Projectile))
                        soundFallback = AttackWindupSound(source);
                    EmitEffectCue(work, true, soundFallback, true);
                    return;
            }
            if (work.Visual != null || soundHere && (effect.Sound != null || soundFallback != null))
                EmitEffectCue(work, false, soundFallback, soundHere);
        }

        void EmitEffectCue(Work work, bool play, string soundFallback, bool soundHere)
        {
            var target = work.Target ?? work.EventTarget;
            var point = work.Point;
            if (work.Effect.Type == BattleEffectType.Dash) point = Frame(work.Source).Position;
            else if (!play || work.Effect.Target.HasValue) point = Frame(target)?.Position ?? work.Point;
            Play(work.Source, target, point, play ? work.Effect.Text("anim") : null,
                work.Visual?.Kind, soundFallback, Mathf.Max(0, work.Value("radius", 58f)), work.Visual,
                work.Run.Direction, soundEffect: soundHere ? work.Effect : null);
        }

        void EmitObjectCue(Work work, Vector2 point, Vector2 direction, string soundFallback)
        {
            var prop = work.Visual?.PropPath != null ? work.Visual : null;
            Play(work.Source, work.Target ?? work.EventTarget, point, null, null, soundFallback,
                visual: prop, direction: direction, propOnly: true, soundEffect: work.Effect);
        }

        void AddPacket(BattleActor source, BattleActor target, BattleRun run, float amount, string kind,
            bool instant, BattleEffect effect = null, bool basic = false, ShopItem equipment = null)
        {
            if (target?.Kind != BattleUnitKind.Ward && (amount > 0 || instant))
                packets.Add(new Packet(source, target, run, amount, kind, instant, effect, basic, equipment));
        }

        bool Damageable(BattleActor actor) => Frame(actor)?.Health > 0;

        bool HitIsValid(Work work)
        {
            var target = Frame(work.Target);
            return target != null && target.Health > 0 && AllowsDamage(work.Source, work.Target) &&
                (work.SignalKind == BattleTriggerKind.OnHit || work.Target == work.Source || !target.Has("untargetable"));
        }

        void ConfirmHit(Work work)
        {
            var names = work.Effect.References("onHit");
            bool notify = work.SignalKind != BattleTriggerKind.OnHit;
            if (notify || names.Count > 0)
                nextSignals.Add(new Signal(BattleTriggerKind.OnHit, work.Source, work.Target, work.Run,
                    Frame(work.Target).Position, references: names, notifyRuns: notify));
        }

        void ResolvePackets()
        {
            foreach (var group in packets.GroupBy(packet => packet.Target))
            {
                var target = group.Key;
                var frame = Frame(target);
                if (frame == null || frame.Health <= 0) continue;
                if (target.Kind == BattleUnitKind.Ward)
                {
                    ResolveWardHealth(target, frame, group.Count());
                    continue;
                }

                var instant = group.FirstOrDefault(packet => packet.Instant && !target.IsStructure && !frame.Immune.Contains("instantKill"));
                double healed = group.Where(packet => packet.Kind == "heal").Sum(packet => (double)packet.Amount);
                float floor = Mathf.Clamp(frame.Stat("minHealth"), 0, frame.Health);
                double current = frame.Health + healed;
                double dealt = 0;
                Packet lethal = instant;
                foreach (var packet in group)
                {
                    if (packet.Instant || packet.Kind == "heal") continue;
                    bool critical = IsCritical(packet);
                    float mitigated = Mitigate(packet, frame, critical);
                    float damage = Absorb(target, mitigated);
                    damage = ManaAbsorb(target, frame, damage);
                    double actual = Math.Min(damage, Math.Max(0, current - floor));
                    current -= actual;
                    if (actual > 0 || damage < mitigated)
                        EmitPacketSound(packet, frame.Position, HitSound(packet.Kind));
                    if (current > 0 && (actual > 0 || mitigated > damage)) QueueGearHit(packet, frame, (float)actual);
                    if (actual <= 0) continue;
                    dealt += actual;
                    healthFeedback.Add(new BattleHealthFeedback(packet.Source, target, DamageKind(packet.Kind), (float)actual,
                        frame.Position, packet.Run, critical, packet.Equipment));
                    QueueGearRecovery(packet, (float)actual);
                    nextSignals.Add(new Signal(BattleTriggerKind.OnDamage, packet.Source, target, packet.Run,
                        frame.Position, (float)actual, packet.Effect?.References("onDamage")));
                    if (current <= 0 && lethal == null) lethal = packet;
                }

                float finalHealth = (float)Math.Max(0, Math.Min(frame.MaxHealth, current));
                double usedHealing = Math.Max(0, Math.Min(healed, finalHealth - frame.Health + dealt));
                foreach (var packet in group)
                {
                    if (usedHealing <= 0) break;
                    if (packet.Kind != "heal") continue;
                    float actual = (float)Math.Min(packet.Amount, usedHealing);
                    usedHealing -= actual;
                    if (actual > 0)
                    {
                        healthFeedback.Add(new BattleHealthFeedback(packet.Source, target, BattleFeedbackKind.Heal, actual, frame.Position));
                        EmitPacketSound(packet, frame.Position, "heal");
                    }
                }
                if (instant != null)
                {
                    if (finalHealth > 0)
                        healthFeedback.Add(new BattleHealthFeedback(instant.Source, target, BattleFeedbackKind.True, finalHealth, frame.Position, instant.Run));
                    EmitPacketSound(instant, frame.Position, "hit_physical");
                }
                target.Health = instant != null ? 0 : finalHealth;
                if (target.Alive) continue;
                target.DeadAt = Tick;
                target.CancelDash();
                target.MoveIntent = Vector2.zero;
                var killer = lethal?.Source;
                deathEvents.Add(new BattleDeathEvent(target, killer));
                nextSignals.Add(new Signal(BattleTriggerKind.OnDeath, target, killer, target.Action, killer?.Position ?? frame.Position));
                if (killer != null && killer != target)
                    nextSignals.Add(new Signal(BattleTriggerKind.OnKill, killer, target, lethal.Run, frame.Position,
                        references: lethal.Effect?.References("onKill")));
            }
        }

        void EmitPacketSound(Packet packet, Vector2 position, string soundFallback) =>
            Play(packet.Source, packet.Target, position, null, null, soundFallback, soundEffect: packet.Effect);

        static string HitSound(string kind) => BattleActor.Names.Equals(kind, "magic") ? "hit_magic" : "hit_physical";

        static BattleFeedbackKind DamageKind(string kind)
        {
            if (BattleActor.Names.Equals(kind, "true")) return BattleFeedbackKind.True;
            return BattleActor.Names.Equals(kind, "magic") ? BattleFeedbackKind.Magic : BattleFeedbackKind.Physical;
        }

        float Mitigate(Packet packet, BattleFrame target, bool critical)
        {
            var source = Frame(packet.Source);
            float amount = packet.Amount * (source?.Stat("outgoingDamage") ?? 1);
            bool trueDamage = BattleActor.Names.Equals(packet.Kind, "true");
            bool magic = BattleActor.Names.Equals(packet.Kind, "magic");
            if (critical) amount *= Mathf.Clamp(source.Stat("criticalDamage"), 100, 400) / 100;
            if (!trueDamage)
            {
                float resist = target.Stat(magic ? "magicResist" : "armor");
                if (resist >= 0 && source != null)
                {
                    resist = Mathf.Max(0, resist - source.Stat(magic ? "magicPen" : "armorPen"));
                    resist = Mathf.Max(0, resist * (1 - source.Stat(magic ? "magicPenPercent" : "armorPenPercent") / 100));
                }
                amount *= resist >= 0 ? 100 / (100 + resist) : 2 - 100 / (100 - resist);
            }
            amount *= target.Stat("damageTaken");
            if (!trueDamage) amount *= target.Stat(magic ? "magicDamageTaken" : "physicalDamageTaken");
            if (float.IsNaN(amount) || float.IsInfinity(amount)) BadNumber(packet.Source, packet.Effect);
            return Mathf.Max(0, Number(amount));
        }

        static float Absorb(BattleActor target, float damage)
        {
            foreach (var shield in target.Shields.OrderBy(item => item.Ends))
            {
                if (damage <= 0) break;
                float used = Mathf.Min(shield.Amount, damage);
                shield.Amount -= used;
                damage -= used;
            }
            return damage;
        }

        void CheckCrystals()
        {
            if (!CrystalVictory || Result != BattleResult.None) return;
            var crystals = actors.Where(actor => actor.Kind == BattleUnitKind.Crystal).ToArray();
            if (crystals.All(actor => actor.Alive)) return;
            int[] survivors = crystals.Where(actor => actor.Alive).Select(actor => actor.Team).Distinct().ToArray();
            if (survivors.Length == 0) Result = BattleResult.Draw;
            else if (survivors.Length == 1)
            {
                Result = BattleResult.Win;
                WinningTeam = survivors[0];
            }
        }

        void CollectVariable(Work work)
        {
            string slot = work.Effect.Text("var");
            if (string.IsNullOrEmpty(slot)) return;
            bool mark = BattleActor.Names.Equals(work.Effect.Text("on"), "target");
            int marker = mark ? work.Source.Id : 0;
            var key = (work.Target, marker, slot.ToLowerInvariant());
            if (!changes.TryGetValue(key, out var change))
            {
                change = new VariableChange(work.Source, work.Effect);
                changes.Add(key, change);
            }
            change.Add += work.Value("add");
            if (work.Values.TryGetValue("set", out float value))
            {
                change.Set = value;
                change.Sets++;
            }
        }

        void CommitVariables()
        {
            foreach (var entry in changes)
            {
                var change = entry.Value;
                var key = entry.Key;
                var target = key.target;
                if (change.Sets > 1)
                    WarnOnce(change.Source, change.Effect, "同拍多次 set 变量 " + key.name + "，按出场与文件顺序采用最后一次");
                float result;
                if (key.marker == 0 && key.name == "mana")
                {
                    result = VariableTotal(change, target.Mana);
                    target.Mana = Mathf.Clamp(result, 0, Mathf.Max(0, target.Stat("maxMana")));
                    continue;
                }
                var variables = target.Variables;
                if (key.marker != 0 && !target.Marks.TryGetValue(key.marker, out variables))
                {
                    variables = new Dictionary<string, float>(BattleActor.Names);
                    target.Marks.Add(key.marker, variables);
                }
                variables.TryGetValue(key.name, out float old);
                variables[key.name] = VariableTotal(change, old);
            }
        }

        float VariableTotal(VariableChange change, float old)
        {
            float result = (change.Set ?? old) + change.Add;
            if (float.IsNaN(result) || float.IsInfinity(result)) BadNumber(change.Source, change.Effect);
            return Number(result);
        }

        bool AddStatus(Work work)
        {
            string name = work.Effect.Text("status");
            if (string.IsNullOrEmpty(name) || !Damageable(work.Target) || Frame(work.Target).Immune.Contains(name)) return false;
            var status = work.Target.Statuses.Find(item => item.Source == work.Source && BattleActor.Names.Equals(item.Name, name));
            if (status == null)
            {
                status = new BattleStatus { Name = name, Source = work.Source };
                work.Target.Statuses.Add(status);
            }
            bool airborne = BattleActor.Names.Equals(name, "airborne");
            status.Amount = work.Value("amount", airborne ? 120 : 0);
            status.Started = Tick;
            status.Ends = Expiry(work.Value("time"));
            if (airborne)
            {
                status.Amount = Mathf.Max(0, status.Amount);
                work.Target.CancelDash();
                // Already-launched objects and this tick's prepared effects survive the interruption.
                work.Target.Action = null;
            }
            return true;
        }

        static bool IsNegative(string status) =>
            BattleActor.Names.Equals(status, "stun") || BattleActor.Names.Equals(status, "root") ||
            BattleActor.Names.Equals(status, "silence") || BattleActor.Names.Equals(status, "slow") ||
            BattleActor.Names.Equals(status, "taunt") || BattleActor.Names.Equals(status, "airborne");

        void ModifyStat(Work work)
        {
            string name = work.Effect.Text("stat");
            if (string.IsNullOrEmpty(name)) return;
            var modifier = work.Target.Modifiers.Find(item => item.Source == work.Source && item.Gear == work.Run.Gear &&
                item.Definitions == work.Run.Definitions && BattleActor.Names.Equals(item.Effect, work.Effect.Name));
            if (modifier == null)
            {
                modifier = new BattleModifier
                {
                    Source = work.Source, Effect = work.Effect.Name, Name = name, Gear = work.Run.Gear,
                    GearPassive = work.Run.GearPassive, Definitions = work.Run.Definitions
                };
                work.Target.Modifiers.Add(modifier);
            }
            modifier.Add = work.Value("add");
            modifier.Multiply = work.Value("mul", 1);
            modifier.Ends = work.Value("time") > 0 ? Expiry(work.Value("time")) : long.MaxValue;
        }

        void ChangeState(Work work)
        {
            var receiver = work.Target;
            if (!TryState(work.Run.Definitions, work.Effect.Text("state"), out var definition)) return;
            int timedIndex = receiver.TimedRuns.FindIndex(run => run.State == definition);
            var active = timedIndex >= 0 ? receiver.TimedRuns[timedIndex] : null;
            bool setTime = work.Values.ContainsKey("set") || work.Values.ContainsKey("add");
            if (!setTime && definition.Time <= 0)
            {
                if (receiver.Stance != null && receiver.Stance.State != definition) FinishState(receiver.Stance);
                receiver.Stance = Run(receiver, definition, work.Run.Skill, work.EventTarget, work.Point,
                    work.Run.Direction, work.Run.Rank, true, work.Run.Gear, work.Run.GearPassive, work.Run.Definitions);
                receiver.Stance.ActionSlot = work.Run.ActionSlot;
                Play(receiver, work.EventTarget, receiver.Position, definition.Anim, null, null);
                return;
            }

            float remaining = active == null ? definition.Time : (active.Ends - Tick) * TickSeconds;
            float time = work.Value("set", remaining) + work.Value("add");
            if (!setTime) time = definition.Time;
            time = Checked(work, time);
            if (active != null && setTime)
            {
                if (time > 0) active.Ends = Expiry(time);
                else
                {
                    receiver.TimedRuns.RemoveAt(timedIndex);
                    FinishState(active);
                }
                return;
            }
            if (time <= 0) return;

            var next = Run(receiver, definition, work.Run.Skill, work.EventTarget, work.Point,
                work.Run.Direction, work.Run.Rank, false, work.Run.Gear, work.Run.GearPassive, work.Run.Definitions);
            next.ActionSlot = work.Run.ActionSlot;
            next.Ends = Expiry(time);
            if (timedIndex >= 0) receiver.TimedRuns[timedIndex] = next;
            else receiver.TimedRuns.Add(next);
            Play(receiver, work.EventTarget, receiver.Position, definition.Anim, null, null);
        }

        void FinishState(BattleRun run) =>
            nextSignals.Add(new Signal(BattleTriggerKind.OnEnd, run.Source, run.Target, run, run.Point));

        bool StartDash(Work work)
        {
            var actor = work.Source;
            if (actor.HasStatus("airborne")) return false;
            var frame = Frame(actor);
            float distance = Mathf.Max(0, work.Value("distance"));
            Vector2 direction = work.Run.Direction;
            switch (work.Effect.Text("direction", "aim").ToLowerInvariant())
            {
                case "back": direction = -direction; break;
                case "target": direction = Facing((Frame(work.EventTarget)?.Position ?? work.Point) - frame.Position, direction); break;
            }
            float speed = Mathf.Max(0, work.Value("speed", distance / TickSeconds));
            actor.DashDirection = direction;
            actor.DashLength = actor.DashDistance = speed > 0 ? distance : 0;
            actor.DashSpeed = speed;
            actor.DashArc = Mathf.Max(0, work.Value("arc"));
            actor.DashHeight = 0;
            return actor.DashDistance > 0;
        }

        void Launch(Work work)
        {
            var source = work.Source;
            var effect = work.Effect;
            if (projectiles.Count >= ProjectileLimit)
            {
                WarnOnce(source, effect, "全场最多 300 个弹道");
                return;
            }
            float speed = Mathf.Max(0, work.Value("speed"));
            float range = Mathf.Max(0, work.Value("range", work.Run.Skill?.Range ?? 0));
            if (speed <= 0 || range <= 0) return;
            Vector2 origin = Frame(source).Position;
            bool ward = work.Run.WardAttack;
            var homing = ward ? work.Run.Target : effect.Flag("homing") ? work.EventTarget ?? work.Target : null;
            Vector2 direction = homing != null && Frame(homing) != null
                ? Facing(Frame(homing).Position - origin, work.Run.Direction)
                : work.Run.Direction;
            var onHit = effect.References("onHit");
            projectiles.Add(new BattleProjectile
            {
                Id = ++nextId, Owner = source, Position = origin, Direction = direction,
                Width = Mathf.Max(0, work.Value("width", work.Run.Skill?.Width ?? 0)),
                Run = work.Run, Target = ward ? BattleTarget.Enemy : effect.Target ?? work.Run.Skill?.Target ?? BattleTarget.Enemy,
                UnitTypes = ward ? BattleUnitType.Ward : effect.UnitTypes ?? work.Run.Skill?.UnitTypes ?? BattleUnitType.Combatants,
                Speed = speed, Remaining = range, Pierce = !ward && effect.Flag("pierce"),
                Homing = homing, OnHit = onHit, Visual = work.Visual
            });
            string sound = source.Kind == BattleUnitKind.Tower ? "tower_shot" :
                HasLinkedDamage(work.Run.Definitions, onHit, magicOnly: true) ? "attack_magic" : "attack_shot";
            EmitObjectCue(work, origin, direction, sound);
        }

        void AdvanceProjectiles()
        {
            for (int index = 0; index < projectiles.Count;)
            {
                var projectile = projectiles[index];
                var lockFrame = Frame(projectile.Homing);
                if (lockFrame != null && lockFrame.Health > 0 && !lockFrame.Has("untargetable"))
                    projectile.Direction = Facing(lockFrame.Position - projectile.Position, projectile.Direction);
                Vector2 start = projectile.Position;
                float distance = Mathf.Min(projectile.Remaining, projectile.Speed * TickSeconds);
                Vector2 finish = start + projectile.Direction * distance;
                var hits = new List<(BattleActor actor, float order)>();
                foreach (var actor in actors)
                {
                    var frame = Frame(actor);
                    if (frame.Health <= 0 || frame.Has("untargetable") || projectile.Hit.Contains(actor.Id) ||
                        !Fits(projectile.Owner, actor, projectile.Target, projectile.UnitTypes) || !AllowsDamage(projectile.Owner, actor)) continue;
                    if (projectile.Homing != null && !projectile.Pierce && actor != projectile.Homing) continue;
                    float radius = projectile.Width * 0.5f + Mathf.Max(0, frame.Stat("collisionRadius"));
                    if (Sweep(start, finish, frame.Position, radius, out float order)) hits.Add((actor, order));
                }

                bool ended = false;
                foreach (var hit in hits.OrderBy(item => item.order).ThenBy(item => item.actor.Id))
                {
                    projectile.Hit.Add(hit.actor.Id);
                    if (projectile.Run?.WardAttack == true) HitWard(projectile.Owner, hit.actor, projectile.Run);
                    else EmitHit(projectile.Owner, hit.actor, projectile.Run, Frame(hit.actor).Position, projectile.OnHit);
                    if (projectile.Pierce) continue;
                    ended = true;
                    break;
                }
                projectile.Position = finish;
                projectile.Remaining -= distance;
                if (ended || projectile.Remaining <= 0) projectiles.RemoveAt(index);
                else index++;
            }
        }

        static bool Sweep(Vector2 start, Vector2 finish, Vector2 point, float radius, out float order)
        {
            Vector2 travel = finish - start;
            Vector2 offset = point - start;
            float length = travel.magnitude;
            if (length <= 0)
            {
                order = 0;
                return offset.sqrMagnitude <= radius * radius;
            }
            float along = Vector2.Dot(offset, travel / length);
            float sideways = Mathf.Max(0, offset.sqrMagnitude - along * along);
            float entry = radius * radius - sideways;
            order = entry >= 0 ? Mathf.Max(0, along - Mathf.Sqrt(entry)) : 0;
            return entry >= 0 && along + Mathf.Sqrt(entry) >= 0 && order <= length;
        }

        void PlaceArea(Work work)
        {
            var source = work.Source;
            var effect = work.Effect;
            if (areas.Count >= AreaLimit)
            {
                WarnOnce(source, effect, "全场最多 100 个区域");
                return;
            }
            bool follow = BattleActor.Names.Equals(effect.Text("follow"), "self");
            Vector2 point = follow || (work.SignalKind == null && work.Run.Skill?.Aim != BattleAim.Point)
                ? Frame(source).Position : work.Point;
            var area = new BattleArea
            {
                Id = ++nextId, Owner = source, Run = work.Run, Position = point, Direction = work.Run.Direction,
                Radius = Mathf.Max(0, work.Value("radius", work.Run.Skill?.Radius ?? 0)),
                Length = Mathf.Max(0, work.Value("length")), Width = Mathf.Max(0, work.Value("width", work.Run.Skill?.Width ?? 0)),
                Shape = effect.Text("shape", "circle"), Follow = follow,
                Target = effect.Target ?? work.Run.Skill?.Target ?? BattleTarget.Enemy,
                UnitTypes = effect.UnitTypes ?? work.Run.Skill?.UnitTypes ?? BattleUnitType.Combatants,
                Ends = AddTicks(AddTicks(Tick, 1), InTicks(work.Value("time"))), NextPulse = AddTicks(Tick, 1),
                Interval = InTicks(work.Value("interval", TickSeconds)),
                OnEnter = effect.References("onEnter"), OnExit = effect.References("onExit"), Inside = effect.References("inside"),
                Visual = work.Visual
            };
            areas.Add(area);
            string sound = HasLinkedDamage(work.Run.Definitions, area.OnEnter) ||
                HasLinkedDamage(work.Run.Definitions, area.Inside) ? "explosion" : null;
            EmitObjectCue(work, point, work.Run.Direction, sound);
        }

        static bool HasLinkedDamage(BattleBook book, IReadOnlyList<string> links, bool magicOnly = false)
        {
            if (book == null) return false;
            foreach (string link in links)
                if (book.Effects.TryGetValue(link, out var effect) && effect.Type == BattleEffectType.Damage &&
                    (!magicOnly || BattleActor.Names.Equals(effect.Text("kind"), "magic"))) return true;
            return false;
        }

        void AdvanceAreas()
        {
            for (int index = 0; index < areas.Count;)
            {
                var area = areas[index];
                bool expired = Tick >= area.Ends;
                var owner = Frame(area.Owner);
                if (area.Follow && owner != null) area.Position = owner.Position;
                bool pulse = Tick >= area.NextPulse;
                if (pulse) area.NextPulse = AddTicks(Tick, area.Interval);
                foreach (var actor in actors)
                {
                    var frame = Frame(actor);
                    bool inside = !expired && frame.Health > 0 && !frame.Has("untargetable") &&
                        Fits(area.Owner, actor, area.Target, area.UnitTypes) && AllowsTarget(area.Owner, actor) && Contains(area, frame.Position);
                    if (inside)
                    {
                        if (area.Occupants.Add(actor.Id)) AreaSignal(area, actor, BattleTriggerKind.OnEnter, area.OnEnter);
                        if (pulse && area.Inside.Count > 0)
                            AreaSignal(area, actor, BattleTriggerKind.Condition, area.Inside, false);
                    }
                    else if (area.Occupants.Remove(actor.Id))
                        AreaSignal(area, actor, BattleTriggerKind.OnExit, area.OnExit);
                }
                if (expired) areas.RemoveAt(index);
                else index++;
            }
        }

        void AreaSignal(BattleArea area, BattleActor target, BattleTriggerKind kind, IReadOnlyList<string> names,
            bool notifyRuns = true) =>
            nextSignals.Add(new Signal(kind, area.Owner, target, area.Run, area.Position, references: names,
                notifyRuns: notifyRuns));

        static bool Contains(BattleArea area, Vector2 point)
        {
            if (area.Global) return true;
            Vector2 offset = point - area.Position;
            if (!BattleActor.Names.Equals(area.Shape, "rect")) return offset.sqrMagnitude <= area.Radius * area.Radius;
            var across = new Vector2(-area.Direction.y, area.Direction.x);
            return Mathf.Abs(Vector2.Dot(offset, area.Direction)) <= area.Length * 0.5f &&
                Mathf.Abs(Vector2.Dot(offset, across)) <= area.Width * 0.5f;
        }

        bool SpawnSummons(Work work)
        {
            var source = work.Source;
            string name = work.Effect.Text("unit");
            if (work.Run.Definitions == null || name == null || !work.Run.Definitions.Summons.TryGetValue(name, out var summon)) return false;
            int open = SummonLimit - actors.Count(actor => actor.Owner == source && actor.Alive);
            float wanted = Mathf.Max(0, Mathf.Floor(work.Value("count", 1)));
            if (wanted > open) WarnOnce(source, work.Effect, "每单位最多 30 个召唤物");
            int count = (int)Mathf.Min(open, wanted);
            if (count <= 0) return false;

            Vector2 start = Frame(source).Position;
            switch (work.Effect.Text("position", "self").ToLowerInvariant())
            {
                case "point": start = work.Point; break;
                case "front": start += work.Run.Direction * (Frame(source).Stat("collisionRadius") + 45); break;
            }
            var stats = new Dictionary<string, float>(BattleActor.Names);
            foreach (var stat in summon.Stats) stats[stat.Key] = stat.Value;
            stats["maxHealth"] = summon.MaxHealth;
            stats["physicalAttack"] = summon.PhysicalAttack;
            stats["moveSpeed"] = summon.MoveSpeed;
            for (int index = 0; index < count; index++)
            {
                var actor = Add(summon.Name, BattleUnitKind.Summon, source.Team, start, null, stats, null, source,
                    summon.ModelPath, work.Run.Gear?.Item.PackageRoot);
                actor.SummonAi = summon.Ai;
                actor.Facing = work.Run.Direction;
                actor.Despawn = work.Value("time") > 0 ? Expiry(work.Value("time")) : long.MaxValue;
            }
            return true;
        }

        float Checked(Work work, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) BadNumber(work.Source, work.Effect);
            return Number(value);
        }

        sealed class VariableChange
        {
            internal readonly BattleActor Source;
            internal readonly BattleEffect Effect;
            internal float Add;
            internal float? Set;
            internal int Sets;

            internal VariableChange(BattleActor source, BattleEffect effect)
            {
                Source = source;
                Effect = effect;
            }
        }

        sealed class Packet
        {
            internal readonly BattleActor Source, Target;
            internal readonly BattleRun Run;
            internal readonly float Amount;
            internal readonly string Kind;
            internal readonly bool Instant;
            internal readonly BattleEffect Effect;
            internal readonly bool Basic;
            internal readonly ShopItem Equipment;

            internal Packet(BattleActor source, BattleActor target, BattleRun run, float amount, string kind, bool instant,
                BattleEffect effect, bool basic = false, ShopItem equipment = null)
            {
                Source = source;
                Target = target;
                Run = run;
                Amount = amount;
                Kind = kind;
                Instant = instant;
                Effect = effect;
                Basic = basic;
                Equipment = equipment;
            }
        }
    }
}
