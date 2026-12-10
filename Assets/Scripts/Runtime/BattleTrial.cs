using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal readonly struct DummySettings
    {
        internal readonly float Health;
        internal readonly float Armor;
        internal readonly float MagicResist;

        internal DummySettings(float health, float armor, float magicResist)
        {
            Health = health;
            Armor = armor;
            MagicResist = magicResist;
        }
    }

    internal sealed class BattleTrial : IDisposable
    {
        sealed class UnitView
        {
            internal Transform Root;
            internal Transform Body;
            internal Transform Model;
            internal ModelNodes ModelNodes;
            internal BattleVfxRig VfxRig;
            internal HeroAppearance Appearance;
            internal PackAnimationPlayer Motion;
            internal IReadOnlyDictionary<string, string> AnimationNames;
            internal string WeaponNode;
            internal bool Moving;
            internal bool Defeated, Remembered, Dashing, ForcedMotion;
            internal float ReadoutHeight;
            internal UnitModelMotion ModelMotion;
            internal Quaternion ModelRestRotation;
            internal Vector3 ModelRestScale;
            internal float AttackAt = float.NegativeInfinity;
            internal float BobOffset;
            internal Vector3 From;
            internal Vector3 To;
            internal Vector2 Facing;
            internal BattleState Form;
            internal float Speed;
        }

        const float TargetRadius = 100f;
        readonly TrainingWorld world;
        readonly HeroPack hero;
        readonly SkinPack skin;
        readonly MatchSession match;
        readonly Transform stage;
        readonly StarAudio audio;
        readonly Camera audioCamera;
        readonly Material wood;
        readonly Material minion;
        readonly Material enemy, worldUnit;
        readonly Material projectile;
        readonly Material outline;
        readonly Dictionary<BattleActor, UnitView> units = new Dictionary<BattleActor, UnitView>();
        readonly UnitTeamGlow teamGlow = new UnitTeamGlow();
        readonly Dictionary<string, Task<GltfImport>> importedModels = new Dictionary<string, Task<GltfImport>>(StringComparer.Ordinal);
        readonly Dictionary<int, GameObject> missiles = new Dictionary<int, GameObject>();
        readonly Dictionary<int, LineRenderer> zones = new Dictionary<int, LineRenderer>();
        readonly List<(LineRenderer Line, float Ends, BattleActor Owner, Vector2 Position)> pulses =
            new List<(LineRenderer, float, BattleActor, Vector2)>();
        readonly HashSet<BattleActor> awaitingRespawn = new HashSet<BattleActor>();
        readonly HashSet<int> liveMarkers = new HashSet<int>();
        readonly BattleActor[] crystals = new BattleActor[2];
        readonly MaterialPropertyBlock lineProperties = new MaterialPropertyBlock();
        readonly MaterialPropertyBlock shotProperties = new MaterialPropertyBlock();
        readonly LineRenderer selectionRing;
        readonly BattleVfx effects;
        readonly BattleGhosts ghosts = new BattleGhosts();
        BattleVfxRig playerRig;
        BattleActor highlighted;
        float playerLiftFrom, playerLiftTo;
        int playerRelocationVersion;
        bool playerDashing, disposed;

        internal BattleSession Session { get; }
        internal BattleActor Player { get; }
        internal BattleActor Dummy { get; }
        internal ShopInventory Inventory { get; }
        internal DummySettings Settings { get; private set; }
        internal int TeleportColumnsInView => effects.TeleportColumnsInView;

        BattleTrial(TrainingWorld world, HeroPack hero, SkinPack skin, StarAudio audio, Camera audioCamera)
        {
            this.world = world;
            this.hero = hero;
            this.skin = skin;

            stage = new GameObject("Combat presentation").transform;
            stage.SetParent(world.Root, false);
            effects = new BattleVfx(world, stage, this);
            this.audio = audio;
            this.audioCamera = audioCamera;
            wood = ColorMaterial(new Color32(163, 109, 60, 255));
            minion = ColorMaterial(new Color32(110, 185, 156, 255));
            enemy = ColorMaterial(new Color32(225, 119, 122, 255));
            worldUnit = ColorMaterial(new Color32(232, 200, 114, 255));
            projectile = ColorMaterial(new Color32(239, 193, 90, 255));
            outline = new Material(Shader.Find("glTF/Unlit"));
            selectionRing = Line("Selection ring");
            selectionRing.enabled = false;
            selectionRing.useWorldSpace = false;
            selectionRing.positionCount = 40;
            for (int i = 0; i < selectionRing.positionCount; i++)
            {
                float angle = Mathf.PI * 2f * i / selectionRing.positionCount;
                selectionRing.SetPosition(i, new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)));
            }
        }

        internal BattleTrial(TrainingWorld world, MatchSession match, StarAudio audio = null, Camera audioCamera = null)
            : this(world, match.Player.Hero, match.Player.Skin, audio, audioCamera)
        {
            this.match = match;
            Session = match.Battle;
            Player = match.Player.Actor;
            Inventory = match.Player.Inventory;
            SyncPresentation();
        }

        internal async Task PreloadMatchModelsAsync()
        {
            var map = match.Map;
            var campUnits = map.Match.Camps.OrderBy(camp => camp.FirstSpawn)
                .SelectMany(camp => camp.Members).Select(member => member.Unit);
            var wave = map.Match.Wave;
            var waveUnits = wave == null ? Enumerable.Empty<string>() : wave.Units.Concat(wave.Variants.SelectMany(variant =>
                (variant.TeamAUnits ?? Array.Empty<string>()).Concat(variant.TeamBUnits ?? Array.Empty<string>())));
            var visited = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in waveUnits.Concat(campUnits))
            {
                if (disposed) return;
                if (!map.Match.Units.TryGetValue(id, out var unit) ||
                    string.IsNullOrEmpty(unit.ModelPath) || !visited.Add(unit.ModelPath)) continue;
                try { await UnitModel(unit.ModelPath, map.PackageRoot); }
                catch (Exception)
                {
                    // Spawning will use the cached failure to show its usual placeholder and diagnostic.
                }
            }
        }

        internal Task PrewarmEffectsAsync()
        {
            var roster = match == null ? new[] { hero }.AsEnumerable() :
                match.Roster.Select(participant => participant.Hero);
            return effects.PrewarmAsync(roster.Select(pack => pack.Battle.Effects.Values.ToArray()));
        }

        internal Task PrewarmSoundsAsync(ShopCatalog shop)
        {
            if (!audio) return Task.CompletedTask;
            var loads = new List<Task<AudioClip>>();
            if (match == null) AddBook(hero.Battle, hero, skin);
            else
            {
                foreach (var participant in match.Roster) AddBook(participant.Hero.Battle, participant.Hero, participant.Skin);
                foreach (var unit in match.Map.Match.Units.Values) AddBook(unit.Battle);
            }

            foreach (var item in shop.VisibleFor(hero.Id)) AddBook(item.Battle);
            return Task.WhenAll(loads);

            void AddBook(BattleBook book, HeroPack character = null, SkinPack variant = null)
            {
                if (book == null) return;
                foreach (var effect in book.Effects.Values)
                {
                    string key = effect.Text("sound");
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    loads.Add(audio.Warm(effect.VisualAssetRoot ?? character?.PackageRoot, key, SoundAlias(character, variant, key)));
                }
            }
        }

        internal BattleTrial(TrainingWorld world, HeroPack hero, SkinPack skin, MapPack map, DummySettings settings,
            ShopInventory inventory, StarAudio audio = null, Camera audioCamera = null)
            : this(world, hero, skin, audio, audioCamera)
        {
            Inventory = inventory;
            Session = new BattleSession(world.MoveActor, message => Debug.LogWarning("[StarPlan] " + message));
            Player = Session.AddHero(hero, 0, TrainingWorld.PackPoint(world.Position));
            world.ApplyModelStates(Player.ModelStates);
            InstallInventory();
            Dummy = Session.AddUnit("木桩", BattleUnitKind.Hero, 1, DummyPoint(map), DummyStats(settings));
            crystals[0] = Session.AddUnit("己方水晶", BattleUnitKind.Crystal, 0, TrainingWorld.PackPoint(map.TeamACrystal),
                new Dictionary<string, float> { ["maxHealth"] = map.CrystalHealth });
            crystals[1] = Session.AddUnit("敌方水晶", BattleUnitKind.Crystal, 1, TrainingWorld.PackPoint(map.TeamBCrystal),
                new Dictionary<string, float> { ["maxHealth"] = map.CrystalHealth });
            Settings = settings;
            RefreshActors();
        }

        static Material ColorMaterial(Color color) => new Material(Shader.Find("Standard")) { color = color };

        static IReadOnlyDictionary<string, float> DummyStats(DummySettings data) => new Dictionary<string, float>
        {
            ["maxHealth"] = data.Health,
            ["armor"] = data.Armor,
            ["magicResist"] = data.MagicResist
        };

        Vector2 DummyPoint(MapPack map)
        {
            Vector2 at = Player.Position;
            Vector2 forward = (TrainingWorld.PackPoint(map.TeamBSpawn) - at).normalized;
            if (forward == Vector2.zero) forward = Vector2.up;
            Vector2 side = new Vector2(-forward.y, forward.x);
            foreach (var offset in new[] { forward * 230f, forward * 145f, side * 170f, -side * 170f })
                if (world.IsStandable(at + offset)) return at + offset;
            return at;
        }

        internal void ConfigureDummy(DummySettings data)
        {
            Settings = data;
            foreach (var stat in DummyStats(data)) Dummy.SetStat(stat.Key, stat.Value);
            Dummy.SetHealth(data.Health);
            RefreshActors();
        }

        internal void InstallInventory() => Session.SyncEquipment(Player, Inventory.Slots);

        internal BattleActor PickTarget(Camera camera, Vector2 pointer, Vector2 ground, bool enemiesOnly,
            Predicate<BattleActor> filter = null)
        {
            BattleActor picked = null;
            float closest = float.PositiveInfinity;
            foreach (var actor in Session.Actors)
            {
                if (!Pickable(actor, enemiesOnly) || filter?.Invoke(actor) == false ||
                    !TryActorPoints(actor, false, out var feet, out var head)) continue;
                Vector3 lower = camera.WorldToScreenPoint(feet);
                Vector3 upper = camera.WorldToScreenPoint(head);
                if (lower.z <= 0 || upper.z <= 0) continue;
                float height = Mathf.Max(12, upper.y - lower.y);
                var centre = new Vector2((upper.x + lower.x) * .5f, (upper.y + lower.y) * .5f);
                Vector2 offset = pointer - centre;
                if (Mathf.Abs(offset.x) > Mathf.Max(11, height * .43f) || Mathf.Abs(offset.y) > height * .59f) continue;
                float score = offset.sqrMagnitude;
                if (score >= closest) continue;
                picked = actor;
                closest = score;
            }
            if (picked != null) return picked;

            closest = TargetRadius * TargetRadius;
            foreach (var actor in Session.Actors)
            {
                if (!Pickable(actor, enemiesOnly) || filter?.Invoke(actor) == false) continue;
                float distance = (actor.Position - ground).sqrMagnitude;
                if (distance >= closest) continue;
                picked = actor;
                closest = distance;
            }
            return picked;
        }

        bool Pickable(BattleActor actor, bool enemiesOnly) =>
            actor.Alive && (!enemiesOnly || actor.Team != Player.Team) && !actor.HasStatus("untargetable") &&
            Visible(actor);

        internal bool Visible(BattleActor actor) => match != null
            ? match.IsVisible(Player.Team, actor) : actor.Team == Player.Team || !actor.HasStatus("invisible");

        internal bool IsEffectVisible(BattleActor owner, Vector2 point) =>
            match == null || owner?.Team == Player.Team || match.CanSeePoint(Player.Team, point);

        internal bool TryReadoutPoints(BattleActor actor, out Vector3 feet, out Vector3 head) =>
            TryActorPoints(actor, true, out feet, out head);

        internal Vector3 VfxAnchor(BattleActor actor, string mount)
        {
            if (actor == null) return Vector3.zero;
            if (mount == "ground") return world.GroundPoint(actor.Position);
            Transform bone = null;
            if (mount != "head")
            {
                if (actor == Player) bone = (playerRig ??= new BattleVfxRig(world.Player, skin?.WeaponNode ?? hero.WeaponNode)).Find(mount);
                else if (units.TryGetValue(actor, out var unit) && unit.Model)
                    bone = (unit.VfxRig ??= new BattleVfxRig(unit.Model, unit.WeaponNode)).Find(mount);
            }
            if (bone) return bone.position;
            if (!TryReadoutPoints(actor, out var feet, out var head))
                return world.GroundPoint(actor.Position) + Vector3.up * (.8f + actor.VisualHeight * .01f);
            return mount == "head" ? head : Vector3.Lerp(feet, head, .55f);
        }

        bool TryActorPoints(BattleActor actor, bool readout, out Vector3 feet, out Vector3 head)
        {
            feet = head = default;
            if (actor == Player)
            {
                feet = world.Player.position;
                bool hasModel = skin?.Cube != true && (skin?.ModelPath ?? hero.ModelPath) != null;
                float height = readout ? world.PlayerReadoutHeight : hasModel ? 2.35f : 1.25f;
                head = feet + Vector3.up * height;
                return true;
            }
            if (match == null && actor.Kind == BattleUnitKind.Crystal)
            {
                var crystal = world.CrystalView(actor.Team);
                if (!crystal) return false;
                feet = crystal.position - Vector3.up * (.8f * world.UnitScale);
                head = feet + Vector3.up * (1.65f * (readout ? world.UnitScale : 1f));
                return true;
            }
            if (!units.TryGetValue(actor, out var unit)) return false;
            feet = unit.Root.position;
            head = feet + Vector3.up * (readout ? unit.ReadoutHeight + unit.BobOffset : BaselineHeight(actor));
            return true;
        }

        float BaselineHeight(BattleActor actor) => actor == Dummy ? 1.62f : actor.Kind switch
        {
            BattleUnitKind.Tower => 3.25f,
            BattleUnitKind.Crystal => 2.6f,
            BattleUnitKind.Hero => 2.15f,
            BattleUnitKind.Ward => .94f,
            _ => .98f
        };

        internal bool Step(Vector2 movement)
        {
            Session.QueueMove(Player, movement);
            Session.Step();
            bool stockChanged = false;
            foreach (var use in Session.ItemUses)
            {
                if (use.Actor != Player || use.Item.Stack <= 1) continue;
                var slot = Inventory.Slots[use.Slot - 1];
                if (slot != null && slot.Item.Key == use.ItemKey)
                    stockChanged |= Inventory.TryConsume(use.Slot - 1);
            }
            if (stockChanged) InstallInventory();
            SyncPresentation();
            return stockChanged;
        }

        internal void SyncPresentation()
        {
            int relocationVersion = match?.RelocationVersion ?? 0;
            bool relocated = relocationVersion != playerRelocationVersion;
            playerRelocationVersion = relocationVersion;
            playerLiftFrom = playerLiftTo;
            playerLiftTo = Player.VisualHeight * .01f;
            if (relocated) playerLiftFrom = playerLiftTo;
            bool dashing = Player.DashDistance > 0;
            bool forcedMotion = playerDashing || dashing || playerLiftFrom > 0 || playerLiftTo > 0;
            playerDashing = dashing;
            world.TrackPlayer(Player.Position, Player.Facing, Player.Alive, Player.Form, forcedMotion, relocated);
            world.ApplyModelStates(Player.ModelStates);
            ghosts.Apply(Player, world.Player);
            if (match == null)
                for (int team = 0; team < crystals.Length; team++) world.ShowCrystal(team, crystals[team].Alive);
            RefreshActors();
            effects.BeginTick();
            RefreshProjectiles();
            RefreshAreas();
            effects.EndTick();
            foreach (var command in Session.PlayEvents)
            {
                if (command.Actor == Player) world.PlayAnimation(command.Anim, command.Direction);
                if (!Visible(command.Actor)) continue;
                if (command.Actor != Player && command.Actor.Alive && units.TryGetValue(command.Actor, out var visual))
                {
                    if (visual.ModelMotion.Enabled && PackFiles.NameComparer.Equals(command.Anim, "attack"))
                        visual.AttackAt = Time.time;
                    visual.Motion?.Play(command.Anim, command.Direction);
                }
                if (!IsEffectVisible(command.Actor, command.Position)) continue;
                if ((command.Visual != null || !string.IsNullOrWhiteSpace(command.Vfx)) && !effects.Play(command) &&
                    !string.IsNullOrWhiteSpace(command.Vfx)) PlayVfx(command);
                if (command.Anim == "attack" && command.Target != null &&
                    match?.UnitFor(command.Actor) is MatchUnit spec && spec.Battle?.StartAttack == null &&
                    spec.AttackVisual is UnitAttackVisual strike)
                    effects.Strike(command, strike);
                else PlaySound(command);
            }
            PlayLifeEvents();
            foreach (var feedback in Session.HealthFeedback)
            {
                var actor = feedback.Recipient;
                if (feedback.Kind == BattleFeedbackKind.Heal || !actor.Alive || actor.Hero == null) continue;
                if (actor == Player) world.PlayHitAnimation();
                else if (units.TryGetValue(actor, out var visual) && visual.Root.gameObject.activeSelf)
                    visual.Motion?.Hit();
            }
        }

        internal void Render(BattleActor target, Camera view)
        {
            float fraction = Mathf.Clamp01((float)((Time.timeAsDouble - Time.fixedTimeAsDouble) / TrainingWorld.Step));
            if (playerLiftFrom != 0 || playerLiftTo != 0)
                world.Player.position += Vector3.up * Mathf.Lerp(playerLiftFrom, playerLiftTo, fraction);
            world.RenderPlayerAccessories();
            foreach (var visual in units.Values)
            {
                if (!visual.Root.gameObject.activeSelf || visual.Remembered) continue;
                visual.Root.position = Vector3.Lerp(visual.From, visual.To, fraction);
                Vector2 aim = visual.Motion?.Aim ?? Vector2.zero;
                if (!visual.Defeated)
                {
                    bool aiming = aim.sqrMagnitude > .0001f;
                    visual.Root.rotation = TrainingWorld.RenderHeading(visual.Root.rotation,
                        aiming ? aim : visual.Facing, aiming);
                    visual.Motion?.Move(visual.Form, visual.Speed, visual.ForcedMotion);
                }
                if (visual.Model && visual.ModelMotion.Enabled) AnimateModel(visual);
                visual.Motion?.RenderAccessories();
            }
            RenderSelection(target);
            foreach (var pulse in pulses)
                if (pulse.Line.enabled && (Time.time >= pulse.Ends || !IsEffectVisible(pulse.Owner, pulse.Position)))
                    pulse.Line.enabled = false;
            effects.Render(view, fraction, match);
        }

        static void AnimateModel(UnitView visual)
        {
            var motion = visual.ModelMotion;
            float cycle = Time.time * (2 * Mathf.PI / motion.Period) + visual.Root.GetInstanceID() * .37f;
            float attack = Mathf.Clamp01((Time.time - visual.AttackAt) / .38f);
            float lean = (visual.Moving ? motion.RunLean : 0) +
                (attack < 1 ? Mathf.Sin(attack * Mathf.PI) * motion.AttackLean : 0);
            visual.BobOffset = motion.Bob * (.5f + .5f * Mathf.Sin(cycle));
            var position = Vector3.up * visual.BobOffset;
            if (motion.AttackLunge != 0 && attack > .33f && attack < 1)
                position.z = motion.AttackLunge * Mathf.Sin((attack - .33f) / .67f * Mathf.PI);
            visual.Model.localPosition = position;
            if (motion.AttackCrouch != 0)
            {
                float crouch = attack < .47f ? Mathf.Sin(attack / .47f * Mathf.PI) : 0;
                var scale = visual.ModelRestScale;
                scale.y *= 1 - Mathf.Clamp01(motion.AttackCrouch) * crouch;
                visual.Model.localScale = scale;
            }
            visual.Model.localRotation = visual.ModelRestRotation * Quaternion.Euler(lean, 0, Mathf.Sin(cycle) * motion.Sway);
        }

        void RenderSelection(BattleActor target)
        {
            var selected = target != null && Pickable(target, false) ? target : Player;
            if (!Player.Alive || !TryReadoutPoints(selected, out var feet, out var head))
            {
                selectionRing.enabled = false;
                return;
            }
            selectionRing.enabled = true;
            if (highlighted != selected)
            {
                highlighted = selected;
                TintLine(selectionRing, selected == Player ? StarTheme.Blue : StarTheme.Gold);
            }
            float radius = (head.y - feet.y) * .27f;
            selectionRing.transform.position = feet + Vector3.up * .055f;
            selectionRing.transform.localScale = new Vector3(radius, 1, radius);
        }

        void RefreshActors()
        {
            foreach (var actor in Session.Actors)
            {
                if (actor == Player || match == null && actor.Kind == BattleUnitKind.Crystal) continue;
                bool structure = match != null && actor.IsStructure;
                bool remembered = false;
                bool visible = structure ? match.PresentStructure(Player.Team, actor, out remembered) : Visible(actor);
                if (!actor.Alive && !remembered)
                {
                    ghosts.End(actor);
                    if (units.TryGetValue(actor, out var dead))
                    {
                        bool keepForRespawn = match != null && actor.Kind == BattleUnitKind.Hero;
                        if (keepForRespawn && dead.Root.gameObject.activeSelf && !IsEffectVisible(actor, actor.Position))
                            dead.Root.gameObject.SetActive(false);
                        bool playing = (keepForRespawn || actor.Hero != null) && PresentDefeat(actor, dead);
                        if (!playing && !keepForRespawn) RemoveUnit(actor, dead);
                    }
                    continue;
                }

                if (!units.TryGetValue(actor, out var visual))
                {
                    var node = new GameObject(actor == Dummy ? "Training dummy" : "Combat unit").transform;
                    node.SetParent(stage, false);
                    Vector3 at = world.GroundPoint(actor.Position);
                    node.position = at;
                    var roster = match?.Roster.FirstOrDefault(pick => pick.Actor == actor);
                    var data = match?.UnitFor(actor);
                    string path = roster?.Skin?.Cube == true ? null : roster?.Skin?.ModelPath ??
                        actor.ModelPath ?? actor.Hero?.ModelPath;
                    float modelScale = actor.Hero?.ModelScaleFor(roster?.Skin) ?? data?.ModelScale ?? 1;
                    bool explicitScale = actor.Hero != null || data?.HasModelScaleOverride == true;
                    float primitiveScale = (path == null && explicitScale ? modelScale : 1) * world.UnitScale;
                    bool isDummy = actor == Dummy;
                    ColorModel(actor, isDummy, out var shape, out var material, out var size);
                    size *= primitiveScale;
                    var body = Shape(shape, node, material);
                    if (path != null) body.SetActive(false);
                    body.transform.localPosition = Vector3.up * (shape == PrimitiveType.Cylinder ? size.y : size.y * .5f);
                    body.transform.localScale = size;
                    if (actor.Kind == BattleUnitKind.Ward) AddWardCrystal(node, primitiveScale);
                    visual = new UnitView
                    {
                        Root = node, Body = body.transform, From = at, To = at, Facing = actor.Facing,
                        ReadoutHeight = BaselineHeight(actor) * primitiveScale
                    };
                    units.Add(actor, visual);
                    string package = roster?.Skin?.ModelPath != null ? roster.Skin.PackageRoot :
                        actor.PackageRoot ?? actor.Hero?.PackageRoot ?? hero.PackageRoot;
                    visual.AnimationNames = actor.Hero?.Animations ?? data?.Animations;
                    visual.WeaponNode = roster?.Skin?.WeaponNode ?? actor.Hero?.WeaponNode;
                    visual.ModelMotion = data?.ModelMotion ?? default;
                    if (path != null) _ = LoadUnitModelAsync(actor, visual, path, package,
                        modelScale, actor.Hero?.ModelYawFor(roster?.Skin) ?? data?.ModelYaw ?? 0, match?.PlacementWidth(actor) ?? 0, explicitScale,
                        roster?.Skin?.HiddenModelNodes ?? actor.Hero?.HiddenModelNodes, roster?.Skin);
                    else if (actor.Hero != null) _ = PaintPrimitiveHeroAsync(actor, visual, roster?.Skin);
                }

                bool wasVisible = visual.Root.gameObject.activeSelf;
                if (wasVisible != visible) visual.Root.gameObject.SetActive(visible);
                visual.Remembered = remembered;
                if (!visible || remembered) continue;
                bool reset = visual.Defeated || visible && !wasVisible;
                if (reset) visual.Motion?.Reset();
                visual.Defeated = false;
                ghosts.Apply(actor, visual.Root);
                Vector3 next = world.GroundPoint(actor.Position) + Vector3.up * (actor.VisualHeight * .01f);
                visual.From = reset ? next : visual.To;
                visual.To = next;
                if (visual.ModelNodes?.Apply(actor.ModelStates) == true)
                    MeasureUnit(actor, visual);
                visual.Speed = TrainingWorld.PlanarSpeed(visual.To - visual.From);
                bool dashing = actor.DashDistance > 0;
                visual.ForcedMotion = dashing || (!reset && visual.Dashing) || actor.VisualHeight > 0;
                visual.Dashing = dashing;
                visual.Moving = visual.Speed > .035f;
                visual.Form = actor.Form;
                visual.Facing = actor.Facing;
                if (match != null && (actor.Kind == BattleUnitKind.Tower || actor.Kind == BattleUnitKind.Crystal))
                {
                    visual.Root.rotation = Quaternion.Euler(0, match.PlacementYaw(actor), 0);
                    visual.Facing = Vector2.zero;
                }
            }
            foreach (var lost in units.Keys.Where(actor => !Session.Actors.Contains(actor)).ToArray())
                RemoveUnit(lost, units[lost]);
        }

        bool PresentDefeat(BattleActor actor, UnitView visual)
        {
            if (!visual.Defeated)
            {
                visual.Defeated = true;
                visual.From = visual.To = world.GroundPoint(actor.Position);
                visual.Motion?.Reset();
                if (visual.Root.gameObject.activeSelf) visual.Motion?.Play("death");
            }
            bool playing = visual.Motion?.Busy == true;
            if (!playing) visual.Root.gameObject.SetActive(false);
            return playing;
        }

        void RemoveUnit(BattleActor actor, UnitView visual)
        {
            units.Remove(actor);
            ghosts.End(actor);
            Object.Destroy(visual.Root.gameObject);
            visual.Appearance?.Dispose();
        }

        void ColorModel(BattleActor actor, bool dummy, out PrimitiveType shape, out Material material, out Vector3 size)
        {
            shape = dummy || actor.Kind is BattleUnitKind.Tower or BattleUnitKind.Monster or BattleUnitKind.Ward
                ? PrimitiveType.Cylinder : PrimitiveType.Cube;
            material = dummy ? wood : actor.Kind == BattleUnitKind.Monster ? worldUnit :
                match != null && actor.Team != Player.Team ? enemy : minion;
            size = actor.Kind switch
            {
                BattleUnitKind.Tower => new Vector3(.9f, 1.45f, .9f),
                BattleUnitKind.Crystal => new Vector3(1.7f, 2.2f, 1.7f),
                BattleUnitKind.Monster => new Vector3(.74f, .66f, .74f),
                BattleUnitKind.Ward => new Vector3(.54f, .14f, .54f),
                BattleUnitKind.Hero => dummy ? new Vector3(.65f, .72f, .65f) : new Vector3(.9f, 1.12f, .9f),
                _ => Vector3.one * .72f
            };
        }

        void AddWardCrystal(Transform parent, float scale)
        {
            var gem = Shape(PrimitiveType.Cube, parent, worldUnit).transform;
            gem.name = "Ward crystal";
            gem.localPosition = Vector3.up * (.59f * scale);
            gem.localRotation = Quaternion.Euler(0, 45f, 45f);
            gem.localScale = new Vector3(.38f, .38f, .29f) * scale;
        }

        async Task LoadUnitModelAsync(BattleActor actor, UnitView visual, string path, string package, float scale, float yaw, float width,
            bool explicitScale, IReadOnlyList<string> hidden, SkinPack skin)
        {
            var body = new GameObject("Pack model").transform;
            body.SetParent(visual.Root, false);
            body.localScale = Vector3.one * (width > 0 && explicitScale ? 1 : scale);
            body.localRotation = Quaternion.Euler(0, yaw, 0);
            if (actor.Hero != null) body.gameObject.SetActive(false);
            HeroAppearance appearance = null;
            bool ready = false;
            try
            {
                var model = await UnitModel(path, package);
                if (disposed || model == null || !body) return;
                if (!await model.InstantiateMainSceneAsync(body))
                    throw new InvalidDataException("无法生成单位模型。");
                if (disposed || !units.TryGetValue(actor, out var current) || current != visual) return;
                if (actor.Hero != null)
                    appearance = await HeroAppearance.ApplyAsync(body, actor.Hero, skin);
                if (disposed || !units.TryGetValue(actor, out current) || current != visual) return;
                if (actor.Hero == null)
                    teamGlow.Apply(body, actor.Team, match?.UnitFor(actor)?.TeamGlow ?? UnitTeamGlowMode.Off);
                if (width > 0)
                {
                    var renders = body.GetComponentsInChildren<Renderer>(true);
                    if (renders.Length != 0)
                    {
                        Bounds bounds = renders[0].bounds;
                        for (int i = 1; i < renders.Length; i++) bounds.Encapsulate(renders[i].bounds);
                        float currentWidth = Mathf.Max(bounds.size.x, bounds.size.z);
                        if (currentWidth > .01f) body.localScale *= width / currentWidth;
                    }
                    if (explicitScale) body.localScale *= scale;
                }
                body.localScale *= world.UnitScale;
                visual.ModelNodes = new ModelNodes(body, hidden ?? Array.Empty<string>());
                visual.ModelNodes.Apply(actor.ModelStates);
                visual.Model = body;
                ghosts.End(actor);
                visual.ModelRestRotation = body.localRotation;
                visual.ModelRestScale = body.localScale;
                visual.Motion = new PackAnimationPlayer(body, visual.AnimationNames, skin?.Animations, yaw,
                    useHumanoid: actor.Hero != null);
                visual.Appearance = appearance;
                appearance = null;
                body.gameObject.SetActive(true);
                visual.Body.gameObject.SetActive(false);
                if (body.gameObject.activeInHierarchy && actor.Alive)
                    visual.Motion.Move(actor.Form, visual.Speed, visual.ForcedMotion);
                MeasureUnit(actor, visual);
                ready = true;
            }
            catch (Exception error)
            {
                if (!disposed) Debug.LogWarning("[StarPlan] 单位模型读取失败 — " + Path.GetFileName(path) + " " + error.Message);
            }
            finally
            {
                if (!ready)
                {
                    if (body) Object.Destroy(body.gameObject);
                    if (!disposed && visual.Body && units.TryGetValue(actor, out var current) && current == visual)
                        visual.Body.gameObject.SetActive(true);
                }
                appearance?.Dispose();
            }
        }

        Task<GltfImport> UnitModel(string path, string package)
        {
            if (!importedModels.TryGetValue(path, out var loading))
                importedModels.Add(path, loading = OpenModelAsync(path, package));
            return loading;
        }

        void MeasureUnit(BattleActor actor, UnitView visual) =>
            visual.ReadoutHeight = ActorVisualBounds.ReadoutHeight(visual.Model, visual.Root.position.y, BaselineHeight(actor) * world.UnitScale);

        async Task PaintPrimitiveHeroAsync(BattleActor actor, UnitView visual, SkinPack skin)
        {
            try
            {
                var appearance = await HeroAppearance.ApplyAsync(visual.Body, actor.Hero, skin);
                if (!disposed && units.TryGetValue(actor, out var current) && current == visual)
                    visual.Appearance = appearance;
                else appearance?.Dispose();
            }
            catch (Exception error)
            {
                if (!disposed) Debug.LogWarning("[StarPlan] 方块人物材质读取失败 — " + error.Message);
            }
        }

        async Task<GltfImport> OpenModelAsync(string path, string package)
        {
            var model = await PackModel.OpenAsync(path, package, true);
            if (!disposed) return model;
            model.Dispose();
            return null;
        }

        void RefreshProjectiles()
        {
            liveMarkers.Clear();
            foreach (var shot in Session.Projectiles)
            {
                if (!IsEffectVisible(shot.Owner, shot.Position) || effects.Track(shot)) continue;
                liveMarkers.Add(shot.Id);
                if (!missiles.TryGetValue(shot.Id, out var marker))
                {
                    marker = Shape(PrimitiveType.Sphere, stage, projectile);
                    marker.name = "Projectile";
                    missiles[shot.Id] = marker;
                    shotProperties.SetColor("_Color", VfxColor(shot.Owner, "projectile", projectile.color));
                    marker.GetComponent<Renderer>().SetPropertyBlock(shotProperties);
                }
                marker.transform.position = world.GroundPoint(shot.Position) + Vector3.up * .56f;
                marker.transform.localScale = Vector3.one * Mathf.Max(.14f, shot.Width * .02f);
            }

            foreach (int id in missiles.Keys.Where(id => !liveMarkers.Contains(id)).ToArray())
            {
                Object.Destroy(missiles[id]);
                missiles.Remove(id);
            }
        }

        void RefreshAreas()
        {
            liveMarkers.Clear();
            foreach (var area in Session.Areas)
            {
                if (area.Global || !IsEffectVisible(area.Owner, area.Position)) continue;
                if (effects.Track(area)) continue;
                liveMarkers.Add(area.Id);
                if (!zones.TryGetValue(area.Id, out var line))
                {
                    line = Line("Area");
                    TintLine(line, VfxColor(area.Owner, "area", new Color32(109, 214, 162, 255)));
                    zones.Add(area.Id, line);
                }
                if (string.Equals(area.Shape, "rect", StringComparison.OrdinalIgnoreCase))
                    Rectangle(line, area.Position, area.Direction, area.Length, area.Width);
                else
                    Circle(line, area.Position, area.Radius);
            }

            foreach (int id in zones.Keys.Where(id => !liveMarkers.Contains(id)).ToArray())
            {
                Object.Destroy(zones[id].gameObject);
                zones.Remove(id);
            }
        }

        LineRenderer Line(string name)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(stage, false);
            line.sharedMaterial = outline;
            line.startWidth = line.endWidth = .055f;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.loop = true;
            line.useWorldSpace = true;
            return line;
        }

        void Circle(LineRenderer line, Vector2 at, float radius)
        {
            line.positionCount = 48;
            for (int i = 0; i < line.positionCount; i++)
            {
                float angle = Mathf.PI * 2f * i / line.positionCount;
                Vector2 point = at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                line.SetPosition(i, world.GroundPoint(point) + Vector3.up * .05f);
            }
        }

        void Rectangle(LineRenderer line, Vector2 at, Vector2 direction, float length, float width)
        {
            Vector2 forward = direction.normalized * (length * .5f);
            Vector2 right = new Vector2(direction.y, -direction.x).normalized * (width * .5f);
            line.positionCount = 4;
            line.SetPosition(0, world.GroundPoint(at + forward + right) + Vector3.up * .05f);
            line.SetPosition(1, world.GroundPoint(at + forward - right) + Vector3.up * .05f);
            line.SetPosition(2, world.GroundPoint(at - forward - right) + Vector3.up * .05f);
            line.SetPosition(3, world.GroundPoint(at - forward + right) + Vector3.up * .05f);
        }

        internal Color VfxColor(BattleActor actor, string alias, Color fallback)
        {
            if (actor == null) return fallback;
            while (actor.Hero == null && actor.Owner != null) actor = actor.Owner;
            string value = null;
            if (actor != Player || skin == null || !skin.VfxColors.TryGetValue(alias, out value))
                actor.Hero?.VfxColors.TryGetValue(alias, out value);
            return value != null && ColorUtility.TryParseHtmlString(value, out var color) ? color : fallback;
        }

        void PlayVfx(BattlePlayEvent cue)
        {
            int reuse = pulses.FindIndex(pulse => !pulse.Line.enabled);
            var line = reuse < 0 ? Line("Effect cue") : pulses[reuse].Line;
            TintLine(line, VfxColor(cue.Actor, cue.Vfx, new Color32(245, 202, 109, 255)));
            Circle(line, cue.Position, cue.Radius);
            line.enabled = true;
            var active = (line, Time.time + .22f, cue.Actor, cue.Position);
            if (reuse < 0) pulses.Add(active);
            else pulses[reuse] = active;
        }

        void TintLine(LineRenderer line, Color color)
        {
            lineProperties.SetColor("baseColorFactor", color);
            line.SetPropertyBlock(lineProperties);
        }

        static string SoundAlias(HeroPack character, SkinPack variant, string key)
        {
            if (variant != null && variant.Sounds.TryGetValue(key, out var skinFile)) return skinFile;
            return character != null && character.Sounds.TryGetValue(key, out var heroFile) ? heroFile : null;
        }

        internal void PlaySound(BattlePlayEvent cue)
        {
            if (!audio || string.IsNullOrWhiteSpace(cue.Sound)) return;
            var actor = cue.Actor;
            var alias = SoundAlias(actor.Hero, actor == Player ? skin : null, cue.Sound);
            var position = SoundPoint(cue.Position);
            audio.PlayWorld(cue.Sound, cue.SoundFallback, cue.SoundAssetRoot, alias, position,
                SoundPoint(world.CameraViewCenter), audioCamera, cue.SoundVolume, cue.SoundPitch);
        }

        Vector3 SoundPoint(Vector2 at) => new Vector3(at.x * .01f, world.CameraGroundY, at.y * .01f);

        internal void PlayAt(string key, BattleActor actor)
        {
            if (audio && actor != null)
                audio.PlayWorld(key, null, null, null, SoundPoint(actor.Position), SoundPoint(world.CameraViewCenter), audioCamera);
        }

        void PlayLifeEvents()
        {
            if (!audio) return;
            if (awaitingRespawn.Count != 0)
                awaitingRespawn.RemoveWhere(actor =>
                {
                    if (!actor.Alive) return false;
                    if (Visible(actor)) PlayAt("respawn", actor);
                    return true;
                });
            foreach (var death in Session.DeathEvents)
            {
                var victim = death.Victim;
                if (victim.Kind == BattleUnitKind.Tower) PlayAt("tower_destroy", victim);
                if (victim.Kind == BattleUnitKind.Crystal) PlayAt("crystal_destroy", victim);
                if (victim.Hero == null) continue;
                if (match != null) awaitingRespawn.Add(victim);
                var killer = death.Killer;
                while (killer?.Owner != null) killer = killer.Owner;
                if (victim.Team != Player.Team && (killer == null || killer.Team != Player.Team)) continue;
                PlayAt("death", victim);
                if (killer?.Hero != null && killer.Team != victim.Team) PlayAt("kill", victim);
            }
        }

        static GameObject Shape(PrimitiveType type, Transform parent, Material material)
        {
            var node = GameObject.CreatePrimitive(type);
            node.transform.SetParent(parent, false);
            node.GetComponent<Renderer>().sharedMaterial = material;
            Object.Destroy(node.GetComponent<Collider>());
            return node;
        }

        public void Dispose()
        {
            disposed = true;
            effects.Dispose();
            ghosts.Dispose();
            teamGlow.Dispose();
            foreach (var unit in units.Values) unit.Appearance?.Dispose();
            foreach (var model in importedModels.Values)
                if (model.Status == TaskStatus.RanToCompletion) model.Result?.Dispose();
            if (stage) Object.Destroy(stage.gameObject);
            Object.Destroy(wood);
            Object.Destroy(minion);
            Object.Destroy(enemy);
            Object.Destroy(worldUnit);
            Object.Destroy(projectile);
            Object.Destroy(outline);
        }
    }
}
