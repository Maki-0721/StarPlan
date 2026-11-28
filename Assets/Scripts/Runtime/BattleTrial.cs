using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Networking;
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
            internal HeroAppearance Appearance;
            internal Animation[] Animations;
            internal IReadOnlyDictionary<string, string> AnimationNames;
            internal bool Moving;
            internal float MotionUntil;
            internal float ReadoutHeight;
            internal UnitModelMotion ModelMotion;
            internal Quaternion ModelRestRotation;
            internal float AttackAt = float.NegativeInfinity;
            internal float BobOffset;
            internal Vector3 From;
            internal Vector3 To;
        }

        const float TargetRadius = 100f;
        readonly TrainingWorld world;
        readonly HeroPack hero;
        readonly SkinPack skin;
        readonly MatchSession match;
        readonly Transform stage;
        readonly AudioSource audio;
        readonly Material wood;
        readonly Material minion;
        readonly Material enemy, worldUnit;
        readonly Material projectile;
        readonly Material outline;
        readonly Dictionary<BattleActor, UnitView> units = new Dictionary<BattleActor, UnitView>();
        readonly Dictionary<string, Task<GltfImport>> importedModels = new Dictionary<string, Task<GltfImport>>(StringComparer.Ordinal);
        readonly Dictionary<int, GameObject> missiles = new Dictionary<int, GameObject>();
        readonly Dictionary<int, LineRenderer> zones = new Dictionary<int, LineRenderer>();
        readonly Dictionary<string, Task<AudioClip>> clips = new Dictionary<string, Task<AudioClip>>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<int> liveMarkers = new HashSet<int>();
        readonly BattleActor[] crystals = new BattleActor[2];
        readonly MaterialPropertyBlock lineProperties = new MaterialPropertyBlock();
        readonly LineRenderer selectionRing;
        BattleActor highlighted;
        LineRenderer pulse;
        float pulseEnds;
        bool disposed;

        internal BattleSession Session { get; }
        internal BattleActor Player { get; }
        internal BattleActor Dummy { get; }
        internal ShopInventory Inventory { get; }
        internal DummySettings Settings { get; private set; }

        BattleTrial(TrainingWorld world, HeroPack hero, SkinPack skin)
        {
            this.world = world;
            this.hero = hero;
            this.skin = skin;

            stage = new GameObject("Combat presentation").transform;
            stage.SetParent(world.Root, false);
            audio = stage.gameObject.AddComponent<AudioSource>();
            wood = ColorMaterial(new Color32(163, 109, 60, 255));
            minion = ColorMaterial(new Color32(110, 185, 156, 255));
            enemy = ColorMaterial(new Color32(225, 119, 122, 255));
            worldUnit = ColorMaterial(new Color32(232, 200, 114, 255));
            projectile = ColorMaterial(new Color32(239, 193, 90, 255));
            outline = new Material(Shader.Find("glTF/Unlit"));
            pulse = Line("Effect cue");
            pulse.enabled = false;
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

        internal BattleTrial(TrainingWorld world, MatchSession match)
            : this(world, match.Player.Hero, match.Player.Skin)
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

        internal BattleTrial(TrainingWorld world, HeroPack hero, SkinPack skin, MapPack map, DummySettings settings,
            ShopInventory inventory) : this(world, hero, skin)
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

        internal BattleActor PickTarget(Camera camera, Vector2 pointer, Vector2 ground, bool enemiesOnly)
        {
            BattleActor picked = null;
            float closest = float.PositiveInfinity;
            foreach (var actor in Session.Actors)
            {
                if (!Pickable(actor, enemiesOnly) || !TryActorPoints(actor, false, out var feet, out var head)) continue;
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
                if (!Pickable(actor, enemiesOnly)) continue;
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

        internal bool TryReadoutPoints(BattleActor actor, out Vector3 feet, out Vector3 head) =>
            TryActorPoints(actor, true, out feet, out head);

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
                feet = crystal.position - Vector3.up * .8f;
                head = crystal.position + Vector3.up * .85f;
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
            world.TrackPlayer(Player.Position, Player.Facing, Player.Alive, Player.Form);
            world.ApplyModelStates(Player.ModelStates);
            if (match == null)
                for (int team = 0; team < crystals.Length; team++) world.ShowCrystal(team, crystals[team].Alive);
            RefreshActors();
            RefreshProjectiles();
            RefreshAreas();
            foreach (var command in Session.PlayEvents)
            {
                if (command.Actor == Player) world.PlayAnimation(command.Anim);
                if (!Visible(command.Actor)) continue;
                if (command.Actor != Player && units.TryGetValue(command.Actor, out var visual))
                {
                    if (visual.ModelMotion.Enabled && PackFiles.NameComparer.Equals(command.Anim, "attack"))
                        visual.AttackAt = Time.time;
                    PlayUnitAnimation(visual, command.Anim, false);
                }
                if (!string.IsNullOrWhiteSpace(command.Vfx)) PlayVfx(command.Vfx, command.Position);
                if (command.Actor == Player && !string.IsNullOrWhiteSpace(command.Sound)) _ = PlaySoundAsync(command.Sound);
            }
        }

        internal void Render(BattleActor target = null)
        {
            float fraction = Mathf.Clamp01((float)((Time.timeAsDouble - Time.fixedTimeAsDouble) / TrainingWorld.Step));
            foreach (var visual in units.Values)
            {
                visual.Root.position = Vector3.Lerp(visual.From, visual.To, fraction);
                if (visual.Model && visual.ModelMotion.Enabled && visual.Root.gameObject.activeSelf)
                    AnimateModel(visual);
            }
            RenderSelection(target);
            if (pulse.enabled && Time.time >= pulseEnds) pulse.enabled = false;
        }

        static void AnimateModel(UnitView visual)
        {
            var motion = visual.ModelMotion;
            float cycle = Time.time * (2 * Mathf.PI / motion.Period) + visual.Root.GetInstanceID() * .37f;
            float attack = Mathf.Clamp01((Time.time - visual.AttackAt) / .38f);
            float lean = (visual.Moving ? motion.RunLean : 0) +
                (attack < 1 ? Mathf.Sin(attack * Mathf.PI) * motion.AttackLean : 0);
            visual.BobOffset = motion.Bob * (.5f + .5f * Mathf.Sin(cycle));
            visual.Model.localPosition = Vector3.up * visual.BobOffset;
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
                if (!actor.Alive)
                {
                    if (units.TryGetValue(actor, out var dead))
                    {
                        if (match != null && actor.Kind == BattleUnitKind.Hero) dead.Root.gameObject.SetActive(false);
                        else RemoveUnit(actor, dead);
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
                    float primitiveScale = path == null && explicitScale ? modelScale : 1;
                    bool isDummy = actor == Dummy;
                    ColorModel(actor, isDummy, out var shape, out var material, out var size);
                    size *= primitiveScale;
                    var body = Shape(shape, node, material);
                    body.transform.localPosition = Vector3.up * (shape == PrimitiveType.Cylinder ? size.y : size.y * .5f);
                    body.transform.localScale = size;
                    visual = new UnitView
                    {
                        Root = node, Body = body.transform, From = at, To = at,
                        ReadoutHeight = BaselineHeight(actor) * primitiveScale
                    };
                    units.Add(actor, visual);
                    string package = roster?.Skin?.ModelPath != null ? roster.Skin.PackageRoot :
                        actor.PackageRoot ?? actor.Hero?.PackageRoot ?? hero.PackageRoot;
                    var animationNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in actor.Hero?.Animations ?? data?.Animations ??
                        (IReadOnlyDictionary<string, string>)animationNames) animationNames[entry.Key] = entry.Value;
                    if (roster?.Skin != null)
                        foreach (var entry in roster.Skin.Animations) animationNames[entry.Key] = entry.Value;
                    visual.AnimationNames = animationNames;
                    visual.ModelMotion = data?.ModelMotion ?? default;
                    if (path != null) _ = LoadUnitModelAsync(actor, visual, path, package,
                        modelScale, data?.ModelYaw ?? 0, match?.PlacementWidth(actor) ?? 0, explicitScale,
                        roster?.Skin?.HiddenModelNodes ?? actor.Hero?.HiddenModelNodes, roster?.Skin);
                    else if (actor.Hero != null) _ = PaintPrimitiveHeroAsync(actor, visual, roster?.Skin);
                }

                visual.Root.gameObject.SetActive(Visible(actor));
                visual.From = visual.To;
                visual.To = world.GroundPoint(actor.Position);
                if (visual.ModelNodes?.Apply(actor.ModelStates) == true)
                    MeasureUnit(actor, visual);
                bool moving = (visual.To - visual.From).sqrMagnitude > .000001f;
                if (Time.time >= visual.MotionUntil && (moving != visual.Moving || visual.MotionUntil > 0))
                {
                    visual.Moving = moving;
                    visual.MotionUntil = 0;
                    PlayUnitAnimation(visual, moving ? "run" : "idle", true);
                }
                if (match != null && (actor.Kind == BattleUnitKind.Tower || actor.Kind == BattleUnitKind.Crystal))
                    visual.Root.rotation = Quaternion.Euler(0, match.PlacementYaw(actor), 0);
                else if (actor.Facing.sqrMagnitude > .0001f)
                    visual.Root.rotation = Quaternion.LookRotation(new Vector3(actor.Facing.x, 0, actor.Facing.y), Vector3.up);
            }
            foreach (var lost in units.Keys.Where(actor => !Session.Actors.Contains(actor)).ToArray())
                RemoveUnit(lost, units[lost]);
        }

        void RemoveUnit(BattleActor actor, UnitView visual)
        {
            units.Remove(actor);
            Object.Destroy(visual.Root.gameObject);
            visual.Appearance?.Dispose();
        }

        void ColorModel(BattleActor actor, bool dummy, out PrimitiveType shape, out Material material, out Vector3 size)
        {
            shape = dummy || actor.Kind == BattleUnitKind.Tower || actor.Kind == BattleUnitKind.Monster
                ? PrimitiveType.Cylinder : PrimitiveType.Cube;
            material = dummy ? wood : actor.Kind == BattleUnitKind.Monster ? worldUnit :
                match != null && actor.Team != Player.Team ? enemy : minion;
            size = actor.Kind switch
            {
                BattleUnitKind.Tower => new Vector3(.9f, 1.45f, .9f),
                BattleUnitKind.Crystal => new Vector3(1.7f, 2.2f, 1.7f),
                BattleUnitKind.Monster => new Vector3(.74f, .66f, .74f),
                BattleUnitKind.Hero => dummy ? new Vector3(.65f, .72f, .65f) : new Vector3(.9f, 1.12f, .9f),
                _ => Vector3.one * .72f
            };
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
                visual.ModelNodes = new ModelNodes(body, hidden ?? Array.Empty<string>());
                visual.ModelNodes.Apply(actor.ModelStates);
                visual.Model = body;
                visual.ModelRestRotation = body.localRotation;
                visual.Animations = body.GetComponentsInChildren<Animation>(true);
                visual.Appearance = appearance;
                appearance = null;
                body.gameObject.SetActive(true);
                visual.Body.gameObject.SetActive(false);
                PlayUnitAnimation(visual, "idle", true);
                MeasureUnit(actor, visual);
                ready = true;
            }
            catch (Exception error)
            {
                if (!disposed) Debug.LogWarning("[StarPlan] 单位模型读取失败 — " + Path.GetFileName(path) + " " + error.Message);
            }
            finally
            {
                if (!ready && body) Object.Destroy(body.gameObject);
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
            visual.ReadoutHeight = ActorVisualBounds.ReadoutHeight(visual.Model, visual.Root.position.y, BaselineHeight(actor));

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

        static void PlayUnitAnimation(UnitView view, string action, bool loop)
        {
            if (view.Animations == null || string.IsNullOrEmpty(action)) return;
            string name = view.AnimationNames.TryGetValue(action, out var alias) ? alias : action;
            foreach (var motion in view.Animations)
            {
                var clip = motion[name];
                if (clip == null) continue;
                clip.wrapMode = loop ? WrapMode.Loop : WrapMode.Once;
                motion.CrossFade(name, .12f);
                if (!loop) view.MotionUntil = Mathf.Max(view.MotionUntil, Time.time + clip.length);
            }
        }
        void RefreshProjectiles()
        {
            liveMarkers.Clear();
            foreach (var shot in Session.Projectiles)
            {
                liveMarkers.Add(shot.Id);
                if (!missiles.TryGetValue(shot.Id, out var marker))
                {
                    marker = Shape(PrimitiveType.Sphere, stage, projectile);
                    marker.name = "Projectile";
                    missiles[shot.Id] = marker;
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
                liveMarkers.Add(area.Id);
                if (!zones.TryGetValue(area.Id, out var line))
                {
                    line = Line("Area");
                    TintLine(line, new Color32(109, 214, 162, 255));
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

        void PlayVfx(string alias, Vector2 point)
        {
            var color = new Color32(245, 202, 109, 255);
            string value = null;
            if (skin == null || !skin.VfxColors.TryGetValue(alias, out value))
                hero.VfxColors.TryGetValue(alias, out value);
            if (value != null && ColorUtility.TryParseHtmlString(value, out var parsed)) color = parsed;
            TintLine(pulse, color);
            pulse.enabled = true;
            pulseEnds = Time.time + .22f;
            Circle(pulse, point, 58f);
        }

        void TintLine(LineRenderer line, Color color)
        {
            lineProperties.SetColor("baseColorFactor", color);
            line.SetPropertyBlock(lineProperties);
        }

        async Task PlaySoundAsync(string key)
        {
            try
            {
                string file = null;
                if (skin == null || !skin.Sounds.TryGetValue(key, out file))
                {
                    if (!hero.Sounds.TryGetValue(key, out file)) file = PackFiles.Find(hero.PackageRoot, key);
                }
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;
                if (!clips.TryGetValue(file, out var pending))
                {
                    pending = LoadClipAsync(file);
                    clips.Add(file, pending);
                }
                AudioClip clip = await pending;
                if (!disposed && clip && audio) audio.PlayOneShot(clip, DesktopOptions.EffectVolume);
            }
            catch (Exception error)
            {
                if (!disposed) Debug.LogWarning("[StarPlan] 音效读取失败 — " + error);
            }
        }

        async Task<AudioClip> LoadClipAsync(string file)
        {
            AudioType kind = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".wav" => AudioType.WAV,
                ".ogg" => AudioType.OGGVORBIS,
                ".mp3" => AudioType.MPEG,
                _ => AudioType.UNKNOWN
            };
            if (kind == AudioType.UNKNOWN) return null;
            using (var request = UnityWebRequestMultimedia.GetAudioClip(new Uri(file).AbsoluteUri, kind))
            {
                var operation = request.SendWebRequest();
                while (!operation.isDone && !disposed) await Task.Yield();
                if (disposed || request.result != UnityWebRequest.Result.Success) return null;
                return DownloadHandlerAudioClip.GetContent(request);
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
            foreach (var unit in units.Values) unit.Appearance?.Dispose();
            foreach (var model in importedModels.Values)
                if (model.Status == TaskStatus.RanToCompletion) model.Result?.Dispose();
            foreach (var clip in clips.Values)
                if (clip.Status == TaskStatus.RanToCompletion && clip.Result) Object.Destroy(clip.Result);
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
