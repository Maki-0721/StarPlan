using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator SelfTestMap(SelfTestRun run, string scope)
        {
            run.Require(match != null && trial != null && world != null && !working, "已进入正式对局");
            yield return run.Case(scope + " · 视野与草丛", SelfTestMapFog(run, scope));
            yield return run.Case(scope + " · 地图单位模型", SelfTestMapModels(run, scope));
        }

        IEnumerator SelfTestMapFog(SelfTestRun run, string scope)
        {
            using var scene = new SelfTestMapScene(this);
            var pass = SelfTestMapRead<CommandBuffer>(scene.Fog, "pass");
            var fogMaterial = SelfTestMapRead<Material>(scene.Fog, "fogMaterial");
            var minimap = SelfTestMapRead<Material>(matchView, "minimapMaterial");
            run.Require(pass != null && fogMaterial && fogMaterial.GetTexture("_VisionTex") == scene.Mask &&
                SelfTestMapRead<Camera>(scene.Fog, "camera") == view &&
                view.GetCommandBuffers(CameraEvent.AfterForwardAlpha).Any(buffer =>
                    buffer.name == pass.name && buffer.sizeInBytes == pass.sizeInBytes && buffer.sizeInBytes > 0),
                "主镜头已绘制迷雾");
            run.Require(minimap && minimap.GetFloat("_VisionEnabled") == 1 &&
                minimap.GetTexture("_VisionTex") == scene.Mask, "小地图使用同一队伍的实时迷雾纹理");

            Color32[] pixels = scene.Mask.GetPixels32();
            run.Require(pixels.Any(pixel => pixel.r != 0 && pixel.b != 0), "蒙版上有当前可见的区域");
            run.Require(pixels.Any(pixel => pixel.r == 0 && pixel.b == 0), "蒙版上有未探索的区域");

            if (match.Map.Match.Brushes.Count == 0)
            {
                yield return run.Shot(scope + " · 队伍迷雾", "主画面和小地图共用蒙版。本图没有草丛配置。");
                yield break;
            }

            var player = match.Player.Actor;
            var enemy = match.Roster.Select(pick => pick.Actor).FirstOrDefault(actor => actor.Team != player.Team &&
                actor.Alive && !actor.HasStatus("invisible"));
            run.Require(player.Alive && enemy != null, "草丛验证需要双方存活的人物");
            run.Require(SelfTestBrushPositions(scene, out var inside, out var sameBrush, out var outside),
                "找到同片草丛与无遮挡的草丛外站位");
            int brush = match.BrushAt(inside);
            foreach (var ally in match.Battle.Actors)
                if (ally.Team == player.Team && ally != player && ally.Alive && match.BrushAt(ally.Position) == brush)
                    scene.Place(ally, outside);
            scene.Place(enemy, inside);
            scene.Place(player, outside);
            scene.Show((inside + outside) * .5f);
            run.Require(!match.IsVisible(player.Team, enemy) && !scene.Active(enemy), "草丛外看不见敌方人物及其渲染");
            run.Require(match.IsVisible(enemy.Team, player), "草丛内可看向外面通畅且在范围内的地面");
            var hidden = scene.Pixel(inside);
            run.Require(hidden.g > 0 && hidden.r == 0, "草丛在画面蒙版上有标识，草丛外视野无法照亮它");
            yield return run.Shot(scope + " · 草丛外隐藏", "同片草丛中的敌方人物被隐藏，小地图也同步使用迷雾。");

            scene.Place(player, sameBrush);
            scene.Show((inside + outside) * .5f);
            var revealed = scene.Pixel(inside);
            run.Require(match.IsVisible(player.Team, enemy) && match.IsVisible(enemy.Team, player) && scene.Active(enemy),
                "两个人进入同一片草丛后可互见，敌方人物模型可见");
            run.Require(revealed.r > 0 && revealed.b == 255, "现在可见的草丛被记录为已探索");
            yield return run.Shot(scope + " · 草丛内互见", "同一机位，两个人同处一片草丛后可以互相看见。");

            scene.Place(player, outside);
            scene.Show((inside + outside) * .5f);
            var explored = scene.Pixel(inside);
            run.Require(explored.r == 0 && explored.b == 255 && !scene.Active(enemy),
                "离开草丛后保留已探索标记，敌方人物再次隐藏");
        }

        bool SelfTestBrushPositions(SelfTestMapScene scene, out Vector2 inside, out Vector2 sameBrush, out Vector2 outside)
        {
            inside = sameBrush = outside = Vector2.zero;
            float sight = match.Rules.HeroSight * 100f;
            var rectangles = match.Map.Match.Brushes.SelectMany(brush => brush.Rectangles)
                .OrderByDescending(rect => rect.width * rect.height);
            foreach (Rect rectangle in rectangles)
            {
                Vector2 spot = scene.PixelCenter(rectangle.center);
                int id = match.BrushAt(spot);
                if (id == 0 || !rectangle.Contains(spot) || !world.IsStandable(spot) ||
                    match.Battle.Actors.Any(actor => actor.IsStructure && actor.Alive &&
                        actor.Team == match.Player.Team && match.BrushAt(actor.Position) == id)) continue;

                Vector2 near = spot, far = spot;
                foreach (float distance in new[] { 65f, 105f, 165f, 245f, 370f, 520f, 680f })
                {
                    if (distance >= sight) break;
                    foreach (var direction in SelfTestMapDirections)
                    {
                        Vector2 candidate = spot + direction * distance;
                        int patch = match.BrushAt(candidate);
                        if ((patch != 0 && patch != id) || !world.IsStandable(candidate) ||
                            !world.ClearSight(spot, candidate) ||
                            !MatchSightFootprint.Clear(match.SightFootprints, spot, candidate)) continue;
                        if (patch == 0 && far == spot) far = candidate;
                        if (patch == id && near == spot) near = candidate;
                        if (near != spot && far != spot)
                        {
                            inside = spot; sameBrush = near; outside = far;
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        static readonly Vector2[] SelfTestMapDirections =
        {
            Vector2.right, Vector2.left, Vector2.up, Vector2.down,
            new Vector2(.7071f, .7071f), new Vector2(-.7071f, .7071f),
            new Vector2(.7071f, -.7071f), new Vector2(-.7071f, -.7071f)
        };

        IEnumerator SelfTestMapModels(SelfTestRun run, string scope)
        {
            var session = match;
            var map = session.Map.Match;
            var wave = map.Wave;
            var ids = new List<string>(map.Towers.Select(tower => tower.Unit));
            ids.Add(map.TeamACrystalUnit ?? map.CrystalUnit);
            ids.Add(map.TeamBCrystalUnit ?? map.CrystalUnit);
            ids.AddRange(map.Camps.SelectMany(camp => camp.Members.Select(member => member.Unit)));
            if (wave != null)
            {
                ids.AddRange(wave.Units);
                foreach (var variant in wave.Variants)
                {
                    if (variant.TeamAUnits != null) ids.AddRange(variant.TeamAUnits);
                    if (variant.TeamBUnits != null) ids.AddRange(variant.TeamBUnits);
                }
            }
            var wanted = ids.Where(id => !string.IsNullOrEmpty(id)).Distinct(PackFiles.NameComparer)
                .Select(id => map.Units.TryGetValue(id, out var unit) ? unit : null)
                .Where(unit => unit != null).GroupBy(SelfTestMapModelKey, PackFiles.NameComparer)
                .ToDictionary(group => group.Key, group => group.ToArray(), PackFiles.NameComparer);

            if (wanted.Count == 0)
            {
                yield return run.Shot(scope + " · 地图单位", "本地图没有引用独立的地图单位包。");
                yield break;
            }

            var samples = new Dictionary<string, BattleActor>(PackFiles.NameComparer);
            var views = SelfTestMapRead<IDictionary>(trial, "units");
            var imported = SelfTestMapRead<IDictionary>(trial, "importedModels");
            var nextWave = SelfTestMapField(session, "nextWave");
            var campTimes = new List<(object Camp, FieldInfo Field, float Original, float Test)>();
            int waveBudget = wave == null ? 0 : Mathf.Clamp(wave.Variants.Select(item => item.Every).DefaultIfEmpty(1).Max(), 4, 12);
            float originalNextWave = (float)nextWave.GetValue(session);
            float scale = Time.timeScale;
            float stopAt = Time.realtimeSinceStartup + 22f;
            try
            {
                float earlySpawn = session.TimeSeconds + .65f;
                foreach (object camp in SelfTestMapRead<IEnumerable>(session, "camps"))
                {
                    var field = SelfTestMapField(camp, "SpawnAt");
                    float due = (float)field.GetValue(camp);
                    if (float.IsInfinity(due) || due <= earlySpawn) continue;
                    campTimes.Add((camp, field, due, earlySpawn));
                    field.SetValue(camp, earlySpawn);
                }
                Time.timeScale = Mathf.Max(scale, 2f);
                float advanceAfter = Time.realtimeSinceStartup;
                while (samples.Count < wanted.Count && Time.realtimeSinceStartup < stopAt && match == session)
                {
                    if (waveBudget > 0 && Time.realtimeSinceStartup >= advanceAfter)
                    {
                        float due = (float)nextWave.GetValue(session);
                        float soon = session.TimeSeconds + .10f;
                        if (due > soon && !float.IsInfinity(due)) nextWave.SetValue(session, soon);
                        waveBudget--;
                        advanceAfter = Time.realtimeSinceStartup + .4f;
                    }
                    foreach (var key in samples.Keys.Where(key => !samples[key].Alive).ToArray())
                        samples.Remove(key);
                    foreach (var actor in session.Battle.Actors)
                    {
                        if (!actor.Alive || session.UnitFor(actor) is not MatchUnit unit) continue;
                        string key = SelfTestMapModelKey(unit);
                        if (!wanted.ContainsKey(key) || samples.ContainsKey(key) || !SelfTestMapModelReady(views, actor, unit))
                            continue;
                        samples.Add(key, actor);
                    }
                    yield return null;
                }
            }
            finally
            {
                Time.timeScale = scale;
                if ((float)nextWave.GetValue(session) < originalNextWave) nextWave.SetValue(session, originalNextWave);
                foreach (var timing in campTimes)
                    if ((float)timing.Field.GetValue(timing.Camp) == timing.Test) timing.Field.SetValue(timing.Camp, timing.Original);
            }

            string pending = string.Join("、", wanted.Keys.Where(key => !samples.ContainsKey(key))
                .Select(key => wanted[key][0].Name));
            run.Require(match == session && samples.Count == wanted.Count, "实战刷出的单位模型未齐全：" + pending);
            foreach (var family in samples.GroupBy(entry => session.UnitFor(entry.Value).Kind))
            {
                var entries = family.ToArray();
                for (int first = 0; first < entries.Length; first += 4)
                {
                    var group = entries.Skip(first).Take(4).ToArray();
                    var actors = group.Select(entry => entry.Value).ToArray();
                    using var scene = new SelfTestMapScene(this);
                    run.Require(SelfTestMapArrange(scene, actors), "找到能同框显示模型的可见站位：" +
                        string.Join("、", actors.Select(actor => session.UnitFor(actor).Name)));
                    foreach (var actor in actors)
                    {
                        var unit = session.UnitFor(actor);
                        run.Require(scene.InView(actor, unit.ModelPath != null) && SelfTestMapModelReady(views, actor, unit),
                            "画面里确实可见并使用包配置的模型：" + unit.Name);
                        if (unit.ModelPath != null)
                            run.Require(imported[unit.ModelPath] is Task load && load.Status == TaskStatus.RanToCompletion,
                                "实际导入了地图包指定的模型文件：" + unit.Name);
                    }
                    string label = SelfTestMapKind(family.Key);
                    string detail = string.Join("；", group.Select(entry =>
                    {
                        var unit = session.UnitFor(entry.Value);
                        string path = unit.ModelPath == null ? "包定义为方块" :
                            Path.GetRelativePath(session.Map.PackageRoot, unit.ModelPath).Replace('\\', '/');
                        string definitions = string.Join("/", wanted[entry.Key].Select(definition => definition.Id));
                        return unit.Name + "（同模型定义 " + definitions + "） " + path;
                    }));
                    yield return run.Shot(scope + " · " + label + (entries.Length > 4 ? $" {first / 4 + 1}" : ""),
                        "单位走正式出生与载入流程，自检仅提前部分刷出时间并集中机位展示。" + detail);
                }
            }
        }

        static string SelfTestMapModelKey(MatchUnit unit) =>
            unit.Kind + ":" + (unit.ModelPath ?? unit.Id);

        static string SelfTestMapKind(MatchUnitKind kind) => kind switch
        {
            MatchUnitKind.Minion => "兵线模型",
            MatchUnitKind.Monster => "野怪模型",
            MatchUnitKind.Tower => "防御塔模型",
            _ => "水晶模型"
        };

        static bool SelfTestMapModelReady(IDictionary views, BattleActor actor, MatchUnit unit)
        {
            var visual = views[actor];
            if (visual == null) return false;
            var primitive = SelfTestMapRead<Transform>(visual, "Body");
            if (unit.ModelPath == null) return primitive && primitive.gameObject.activeSelf;
            if (!PackFiles.NameComparer.Equals(actor.ModelPath, unit.ModelPath) ||
                primitive && primitive.gameObject.activeSelf) return false;
            var model = SelfTestMapRead<Transform>(visual, "Model");
            return model && (model.GetComponentsInChildren<MeshFilter>(true).Any(mesh =>
                    mesh.sharedMesh && mesh.sharedMesh.vertexCount > 0) ||
                model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(mesh =>
                    mesh.sharedMesh && mesh.sharedMesh.vertexCount > 0));
        }

        bool SelfTestMapArrange(SelfTestMapScene scene, BattleActor[] actors)
        {
            Vector2 middle = (world.MinimapMin + world.MinimapMax) * .5f;
            var points = match.Map.Match.Lanes.SelectMany(lane => lane.Path).Select(MatchSession.PackPoint)
                .Append(middle).Append(match.Player.Spawn).OrderBy(point => (point - middle).sqrMagnitude);
            foreach (Vector2 point in points)
            {
                if (!world.IsStandable(point) || match.BrushAt(point) != 0) continue;
                var audience = point - world.CameraUp * 420;
                if (!world.IsStandable(audience) || match.BrushAt(audience) != 0) continue;

                var right = world.CameraRight;
                var positions = new Vector2[actors.Length];
                for (int i = 0; i < actors.Length; i++)
                    positions[i] = point + right * (i - (actors.Length - 1) * .5f) * 380;
                if (positions.Any(at => !world.IsStandable(at) || match.BrushAt(at) != 0 ||
                    !world.ClearSight(audience, at) || !MatchSightFootprint.Clear(match.SightFootprints, audience, at)))
                    continue;

                scene.Place(match.Player.Actor, audience);
                for (int i = 0; i < actors.Length; i++) scene.Place(actors[i], positions[i]);
                scene.Show(point);
                if (actors.All(actor => scene.InView(actor, match.UnitFor(actor).ModelPath != null)))
                    return true;
            }
            return false;
        }

        const BindingFlags SelfTestMapMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo SelfTestMapField(object owner, string field) =>
            owner.GetType().GetField(field, SelfTestMapMembers) ??
            throw new MissingFieldException(owner.GetType().Name, field);
        static T SelfTestMapRead<T>(object owner, string field) => (T)SelfTestMapField(owner, field).GetValue(owner);
        static MethodInfo SelfTestMapMethod(object owner, string method) =>
            owner.GetType().GetMethod(method, SelfTestMapMembers) ??
            throw new MissingMethodException(owner.GetType().Name, method);

        sealed class SelfTestMapScene : IDisposable
        {
            readonly StarPlanApp app;
            readonly MatchSession session;
            readonly TrainingWorld world;
            readonly BattleTrial trial;
            readonly IDictionary views;
            readonly MethodInfo invalidate, refreshActors, refreshFog;
            readonly Dictionary<BattleActor, Vector2> previous = new Dictionary<BattleActor, Vector2>();
            readonly Color32[] fogBefore;
            readonly Dictionary<(int team, int actor), bool> buildingsBefore;
            readonly bool following;
            readonly Vector2 cameraCenter;
            readonly float timeScale;

            internal MatchVisionPresentation Fog { get; }
            internal Texture2D Mask { get; }

            internal SelfTestMapScene(StarPlanApp app)
            {
                this.app = app;
                session = app.match;
                world = app.world;
                trial = app.trial;
                views = SelfTestMapRead<IDictionary>(trial, "units");
                Fog = SelfTestMapRead<MatchVisionPresentation>(app.matchView, "fog");
                Mask = SelfTestMapRead<Texture2D>(Fog, "texture");
                invalidate = SelfTestMapMethod(session, "InvalidateSight");
                refreshActors = SelfTestMapMethod(trial, "RefreshActors");
                refreshFog = SelfTestMapMethod(Fog, "Refresh");
                fogBefore = Mask.GetPixels32();
                buildingsBefore = new Dictionary<(int, int), bool>(
                    SelfTestMapRead<Dictionary<(int, int), bool>>(session, "knownStructures"));
                following = world.CameraLocked;
                cameraCenter = world.CameraCenter;
                timeScale = Time.timeScale;
                Time.timeScale = 0;
            }

            internal void Place(BattleActor actor, Vector2 at)
            {
                if (!previous.ContainsKey(actor)) previous.Add(actor, actor.Position);
                actor.Position = at;
            }

            internal void Show(Vector2 focus)
            {
                world.FocusCameraView(focus, true);
                Refresh();
            }

            void Refresh()
            {
                invalidate.Invoke(session, null);
                var actor = session.Player.Actor;
                world.TrackPlayer(actor.Position, actor.Facing, actor.Alive, actor.Form);
                world.TrackPlayer(actor.Position, actor.Facing, actor.Alive, actor.Form);
                refreshActors.Invoke(trial, null);
                refreshActors.Invoke(trial, null);
                refreshFog.Invoke(Fog, new object[] { Time.unscaledTime });
                world.Render();
                app.matchView.TrackCamera(app.view, world);
                trial.Render(null, app.view);
                SelfTestMapRead<MatchMapMarkers>(app.matchView, "markers").SetVerticesDirty();
            }

            internal bool Active(BattleActor actor)
            {
                var visual = views[actor];
                if (visual == null) return false;
                var root = SelfTestMapRead<Transform>(visual, "Root");
                return root && root.gameObject.activeInHierarchy &&
                    root.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled);
            }

            internal bool InView(BattleActor actor, bool imported)
            {
                var visual = views[actor];
                if (visual == null) return false;
                var model = SelfTestMapRead<Transform>(visual, imported ? "Model" : "Body");
                return model && model.gameObject.activeInHierarchy &&
                    model.GetComponentsInChildren<Renderer>().Any(renderer =>
                {
                    if (!renderer.enabled) return false;
                    Vector3 point = app.view.WorldToViewportPoint(renderer.bounds.center);
                    return point.z > 0 && point.x > .04f && point.x < .96f && point.y > .17f && point.y < .96f;
                });
            }

            Vector2 Cell => (world.MinimapMax - world.MinimapMin) / Mask.width;

            Vector2Int PixelIndex(Vector2 point)
            {
                Vector2 offset = point - world.MinimapMin;
                return new Vector2Int(Mathf.Clamp(Mathf.FloorToInt(offset.x / Cell.x), 0, Mask.width - 1),
                    Mathf.Clamp(Mathf.FloorToInt(offset.y / Cell.y), 0, Mask.height - 1));
            }

            internal Vector2 PixelCenter(Vector2 point)
            {
                var pixel = PixelIndex(point);
                return world.MinimapMin + Vector2.Scale((Vector2)pixel + Vector2.one * .5f, Cell);
            }

            internal Color32 Pixel(Vector2 point)
            {
                var pixel = PixelIndex(point);
                return Mask.GetPixels32()[pixel.y * Mask.width + pixel.x];
            }

            public void Dispose()
            {
                try
                {
                    if (app.match != session) return;
                    foreach (var entry in previous) entry.Key.Position = entry.Value;
                    if (following) world.FollowPlayer();
                    else world.FocusCamera(cameraCenter, true);
                    var buildings = SelfTestMapRead<Dictionary<(int, int), bool>>(session, "knownStructures");
                    buildings.Clear();
                    foreach (var entry in buildingsBefore) buildings.Add(entry.Key, entry.Value);
                    Refresh();
                    Array.Copy(fogBefore, SelfTestMapRead<Color32[]>(Fog, "pixels"), fogBefore.Length);
                    Mask.SetPixels32(fogBefore);
                    Mask.Apply(false, false);
                }
                finally { Time.timeScale = timeScale; }
            }
        }
    }
}
