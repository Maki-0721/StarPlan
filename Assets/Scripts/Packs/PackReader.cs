using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal enum PackKind { Hero, Map, Equipment, Layout, Mode }

    internal sealed class PackReader
    {
        static readonly HashSet<string> RoleNames = new HashSet<string>(PackFiles.NameComparer)
        {
            "marksman", "fighter", "mage", "jungle", "tank", "support", "assassin"
        };

        static readonly HashSet<string> SkinInfoKeys = new HashSet<string>(PackFiles.NameComparer) { "name", "model", "portrait" };
        static readonly HashSet<string> SkinVisualSections = new HashSet<string>(PackFiles.NameComparer)
        { "Animation", "Texture", "Sound", "Vfx", "Model", "Portrait" };

        static readonly string[] AnimationNames =
        { "idle", "run", "attack", "shoot", "slash", "cast", "skill1", "skill2", "skill3", "skill4", "hit", "death" };
        const float UnitsPerMeter = 100f;
        readonly string readRoot, assetRoot, sourceRoot;
        readonly List<PackDiagnostic> diagnostics;
        internal int IdLine { get; private set; }

        internal PackReader(string readRoot, string assetRoot, string sourceRoot, List<PackDiagnostic> diagnostics)
        {
            this.readRoot = readRoot;
            this.assetRoot = assetRoot;
            this.sourceRoot = sourceRoot;
            this.diagnostics = diagnostics;
        }

        internal ContentPack Read(PackKind kind, string mainFile, string defaultId)
        {
            Action<PackReadException> recover = kind == PackKind.Layout ? WarnLayoutSyntax : null;
            var document = ReadCns(mainFile, true, recover);
            int format = 1;
            var formatField = document.Get("Info", "format");
            if (!string.IsNullOrWhiteSpace(formatField.Value) &&
                (!int.TryParse(formatField.Value, NumberStyles.None, CultureInfo.InvariantCulture, out format) || format != 1))
                throw document.Error(formatField.Line, "不支持的 format 版本：" + formatField.Value);

            IdLine = document.Get("Info", "id").Line;
            string id = WithDefault(document, "Info", "id", defaultId);
            string name = WithDefault(document, "Info", "name", id);
            switch (kind)
            {
                case PackKind.Hero:
                    var hero = ReadHero(document, id, name, format);
                    var ai = ReadHeroAi();
                    var owned = ShopReader.ReadOwned(document, ReadOwnedEquipmentFile(), hero.Id, assetRoot, ReadEffectModel, Note, diagnostics, ReadIconAsset);
                    hero.ReadAiProfile(ai);
                    hero.ReadShopData(ai.BuildItemIds, owned);
                    return hero;
                case PackKind.Map: return ReadMap(document, id, name, format);
                case PackKind.Mode:
                    return ModePack.Read(document, id, name, format, assetRoot,
                        Asset(document, document.Get("Info", "cover"), null));
                case PackKind.Equipment:
                    var item = ShopReader.ReadPublic(document, id, name, assetRoot, ReadEffectModel, Note, ReadIconAsset);
                    return new EquipmentPack(id, name, format, document.File, assetRoot, PublicPath(mainFile), item);
                default:
                    var layout = LayoutReader.Read(document, field => Asset(document, field, null), Note);
                    return new LayoutPack(id, name, format, document.File, assetRoot, PublicPath(mainFile), layout);
            }
        }

        HeroPack ReadHero(CnsDocument document, string id, string name, int format)
        {
            var role = document.Get("Role", "role");
            if (string.IsNullOrWhiteSpace(role.Value))
                throw document.Error(role.Line, "缺少定位 [Role] role");
            if (!PackFiles.NameComparer.Equals(document.Sections[0].Name, "Role"))
                Note(document, role.Line, "[Role] 应写在文件最上面");
            string[] requested = role.Value.Split(',').Select(value => value.Trim().ToLowerInvariant()).ToArray();
            if (requested.Length > 2) Note(document, role.Line, "最多读取两个定位，其余已忽略");
            var roles = requested.Take(2).Where(value => RoleNames.Contains(value)).ToArray();
            if (roles.Length == 0) throw document.Error(role.Line, "没有可识别的定位：" + role.Value);
            if (roles.Length < Math.Min(2, requested.Length)) Note(document, role.Line, "已忽略无法识别的定位");

            var skills = ReadCns("skills.cns", false);
            var battle = BattleReader.Read(document, skills, ReadEffectModel, Note, ReadIconAsset, assetRoot);
            float moveSpeed = battle.Stats.TryGetValue("moveSpeed", out float authoredSpeed) ? authoredSpeed : 340;
            var model = document.Get("Info", "model");
            string modelPath = PackFiles.NameComparer.Equals(model.Value, "cube") ? null :
                Asset(document, model, "model.glb", true);
            string portrait = Asset(document, document.Get("Info", "portrait"), "portrait.png");

            var animations = ReadAnimations(document, true);
            return new HeroPack(id, name, format, document.File, assetRoot, Array.AsReadOnly(roles), moveSpeed, modelPath,
                portrait, animations, VisualMap(document, "Texture", true), VisualMap(document, "Sound", true),
                VisualMap(document, "Vfx", false), ReadSkins(format), battle,
                ReadHiddenModelNodes(document) ?? Array.Empty<string>(), ReadHeroMaterial(document), ReadModelScale(document) ?? 1,
                document.Get("Model", "weaponNode").Value, ReadModelYaw(document) ?? 0,
                ReadModelYaw(document, "portraitYaw") ?? 0, ReadSplash(document), ReadSplashFocus(document));
        }

        IReadOnlyList<SkinPack> ReadSkins(int format)
        {
            var skins = new List<SkinPack>();
            try
            {
                string folder = PackFiles.Find(readRoot, "skins");
                if (folder == null || !Directory.Exists(folder)) return skins.AsReadOnly();
                foreach (string path in PackFiles.Entries(folder))
                {
                    string relative = Path.GetRelativePath(readRoot, path);
                    string source = SourceFile(relative);
                    try
                    {
                        if (!PackFiles.IsFolder(path)) continue;
                        var skinReader = new PackReader(path, Path.Combine(assetRoot, relative), source, diagnostics);
                        skins.Add(skinReader.ReadSkin(Path.GetFileName(path), format));
                    }
                    catch (PackReadException exception)
                    {
                        diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, exception.File, exception.Line,
                            "皮肤已忽略：" + exception.Message));
                    }
                    catch (Exception exception) when (PackFiles.IsReadError(exception))
                    {
                        diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, source, 1,
                            "皮肤已忽略：" + PackFiles.DescribeError(exception)));
                    }
                }
            }
            catch (Exception exception) when (PackFiles.IsReadError(exception))
            {
                diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, SourceFile("skins"), 1,
                    "未能读取皮肤目录：" + PackFiles.DescribeError(exception)));
            }
            return skins.AsReadOnly();
        }

        SkinPack ReadSkin(string id, int format)
        {
            var document = ReadCns("skin.cns", true);
            foreach (var section in document.Sections)
            {
                if (PackFiles.NameComparer.Equals(section.Name, "Info"))
                {
                    foreach (var pair in section.Fields)
                        if (!SkinInfoKeys.Contains(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value.Value))
                            Note(document, pair.Value.Line, "皮肤只改外观，已忽略 " + pair.Key);
                }
                else if (!SkinVisualSections.Contains(section.Name) && section.Fields.Count != 0)
                    Note(document, section.Line, "皮肤只改外观，已忽略 [" + section.Name + "]");
            }

            var model = document.Get("Info", "model");
            bool cube = PackFiles.NameComparer.Equals(model.Value, "cube");
            string modelPath = cube ? null : Asset(document, model, "model.glb", true);
            string portrait = Asset(document, document.Get("Info", "portrait"), "portrait.png");
            return new SkinPack(id, WithDefault(document, "Info", "name", id), format, document.File, assetRoot, cube,
                modelPath, portrait, ReadAnimations(document, false), VisualMap(document, "Texture", true),
                VisualMap(document, "Sound", true), VisualMap(document, "Vfx", false), ReadHiddenModelNodes(document),
                ReadHeroMaterial(document), ReadModelScale(document), document.Get("Model", "weaponNode").Value,
                ReadModelYaw(document), ReadModelYaw(document, "portraitYaw"), ReadSplash(document), ReadSplashFocus(document));
        }

        Vector2? ReadSplashFocus(CnsDocument document)
        {
            var field = document.Get("Portrait", "splashFocus");
            if (string.IsNullOrWhiteSpace(field.Value)) return null;
            var coordinates = field.Value.Split(',');
            if (coordinates.Length == 2 && Unit(coordinates[0], out float x) && Unit(coordinates[1], out float y))
                return new Vector2(x, y);
            Note(document, field.Line, "[Portrait] splashFocus 须是两个 0 到 1 之间的数，已使用默认裁切");
            return null;

            static bool Unit(string part, out float value) =>
                float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= 0 && value <= 1;
        }

        string ReadSplash(CnsDocument document)
        {
            try { return Asset(document, document.Get("Portrait", "splash"), null); }
            catch (PackReadException error)
            {
                Note(document, error.Line, error.Message + "，改用原头像");
                return null;
            }
        }

        float? ReadModelYaw(CnsDocument document, string key = "yaw")
        {
            var field = document.Get("Model", key);
            if (string.IsNullOrWhiteSpace(field.Value)) return null;
            if (float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                !float.IsNaN(value) && !float.IsInfinity(value)) return value;
            Note(document, field.Line, $"[Model] {key} 须为有限的角度，已使用默认方向");
            return null;
        }

        HeroMaterialMode? ReadHeroMaterial(CnsDocument document)
        {
            var field = document.Get("Model", "material");
            if (PackFiles.NameComparer.Equals(field.Value, "painted")) return HeroMaterialMode.Painted;
            if (PackFiles.NameComparer.Equals(field.Value, "lit")) return HeroMaterialMode.Lit;
            if (PackFiles.NameComparer.Equals(field.Value, "toon")) return HeroMaterialMode.Toon;
            if (!string.IsNullOrWhiteSpace(field.Value))
                Note(document, field.Line, "人物材质只支持 painted、lit 或 toon，已使用默认材质");
            return null;
        }

        float? ReadModelScale(CnsDocument document, string key = "scale")
        {
            var field = document.Get("Model", key);
            if (string.IsNullOrWhiteSpace(field.Value)) return null;
            if (float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                value > 0 && !float.IsInfinity(value))
                return value;
            Note(document, field.Line, $"[Model] {key} 须为有限的正数，已使用默认比例");
            return null;
        }

        static IReadOnlyList<string> ReadHiddenModelNodes(CnsDocument document)
        {
            string hide = document.Get("Model", "hide").Value;
            return hide == null ? null : Array.AsReadOnly(hide.Split(',').Select(name => name.Trim())
                .Where(name => name.Length != 0).ToArray());
        }

        static IReadOnlyDictionary<string, string> ReadAnimations(CnsDocument document, bool useDefaults)
        {
            var animations = new Dictionary<string, string>(PackFiles.NameComparer);
            foreach (string action in AnimationNames)
            {
                string name = document.Get("Animation", action).Value;
                if (!string.IsNullOrWhiteSpace(name)) animations[action] = name;
                else if (useDefaults) animations[action] = action;
            }
            return new ReadOnlyDictionary<string, string>(animations);
        }

        IReadOnlyDictionary<string, string> VisualMap(CnsDocument document, string name, bool paths)
        {
            var data = new Dictionary<string, string>(PackFiles.NameComparer);
            var fields = document.Find(name);
            if (fields != null)
            {
                foreach (var pair in fields.Fields)
                {
                    if (string.IsNullOrWhiteSpace(pair.Value.Value)) continue;
                    data[pair.Key] = paths ? Asset(document, pair.Value, null) : pair.Value.Value;
                }
            }
            return new ReadOnlyDictionary<string, string>(data);
        }

        MapPack ReadMap(CnsDocument document, string id, string name, int format)
        {
            Vector3 teamA = RequiredVector(document, "Spawn", "teamA");
            Vector3 teamB = RequiredVector(document, "Spawn", "teamB");
            Vector3 crystalA = RequiredVector(document, "Crystal", "teamA");
            Vector3 crystalB = RequiredVector(document, "Crystal", "teamB");
            float crystalHealth = NumberOrDefault(document, "Crystal", "health", 5000);
            float shopRadius = NumberOrDefault(document, "Shop", "radius", 1000);
            if (shopRadius < 0) throw document.Error(document.Get("Shop", "radius").Line, "商店 radius 须为非负数");
            Vector3 min = Vector3.Min(new Vector3(-12, 0, -9), Vector3.Min(Vector3.Min(teamA, teamB), Vector3.Min(crystalA, crystalB)));
            Vector3 max = Vector3.Max(new Vector3(12, 0, 9), Vector3.Max(Vector3.Max(teamA, teamB), Vector3.Max(crystalA, crystalB)));
            Vector3 cameraMin = VectorOrDefault(document, "Camera", "min", min);
            Vector3 cameraMax = VectorOrDefault(document, "Camera", "max", max);

            string scene = Asset(document, document.Get("Info", "scene"), "scene.glb", true);
            string collision = Asset(document, document.Get("Info", "collision"), "collision.glb", true);
            IReadOnlyList<MapBox> boxes = scene != null || collision != null
                ? Array.Empty<MapBox>()
                : ReadBoxes(document, Vector3.Min(min, cameraMin), Vector3.Max(max, cameraMax));

            string preview = Asset(document, default, "preview.png");
            var match = MatchMapReader.Read(document, ReadMapUnits(), Note);
            var tags = ModePack.ReadList(document.Get("Info", "tags"));
            string panorama = Asset(document, document.Get("Light", "skybox"), null);
            string flow = document.Get("Flow", "node").Value;
            float flowSpeed = NumberOrDefault(document, "Flow", "speed", .05f);
            return new MapPack(id, name, format, document.File, assetRoot, teamA, teamB, crystalA, crystalB, cameraMin,
                cameraMax, crystalHealth, shopRadius, scene, collision, boxes, preview, ReadLightPreset(document), match, tags,
                panorama, string.IsNullOrWhiteSpace(flow) ? null : flow, flowSpeed,
                NumberOrDefault(document, "Camera", "yaw", DefaultCameraYaw(crystalA, crystalB)),
                ReadModelScale(document, "unitScale") ?? 1f, ReadMusic(document));
        }

        string ReadMusic(CnsDocument document)
        {
            var track = document.Get("Music", "track");
            if (string.IsNullOrWhiteSpace(track.Value)) return null;
            string extension = Path.GetExtension(track.Value);
            if (!PackFiles.NameComparer.Equals(extension, ".ogg") &&
                !PackFiles.NameComparer.Equals(extension, ".wav") &&
                !PackFiles.NameComparer.Equals(extension, ".mp3"))
            {
                Note(document, track.Line, "音乐文件须为 OGG、WAV 或 MP3，使用默认对局音乐");
                return null;
            }
            try { return Asset(document, track, null); }
            catch (PackReadException error)
            {
                Note(document, track.Line, error.Message + "，使用默认对局音乐");
                return null;
            }
        }

        static float DefaultCameraYaw(Vector3 ownCrystal, Vector3 oppositeCrystal)
        {
            Vector3 towardOpponent = oppositeCrystal - ownCrystal;
            if (towardOpponent.z == 0) return towardOpponent.x < 0 ? 180f : 0f;
            if (towardOpponent.z < 0) return towardOpponent.x < 0 ? 180f : 90f;
            return towardOpponent.x > 0 ? 0f : 270f;
        }

        IEnumerable<MatchUnit> ReadMapUnits()
        {
            string root = PackFiles.Find(readRoot, "units");
            if (root == null || !Directory.Exists(root)) yield break;
            foreach (string path in PackFiles.Entries(root))
            {
                MatchUnit unit = null;
                string relative = Path.GetRelativePath(readRoot, path);
                string source = SourceFile(relative);
                try
                {
                    if (!PackFiles.IsFolder(path)) continue;
                    var reader = new PackReader(path, Path.Combine(assetRoot, relative), source, diagnostics);
                    var document = reader.ReadCns("unit.cns", true);
                    var model = document.Get("Info", "model");
                    var sharedModel = document.Get("Model", "sharedModel");
                    string visual = !string.IsNullOrWhiteSpace(sharedModel.Value)
                        ? Asset(document, sharedModel, null, true)
                        : PackFiles.NameComparer.Equals(model.Value, "cube") ? null : reader.Asset(document, model, "model.glb", true);
                    var battle = BattleReader.Read(document, null, reader.ReadEffectModel, Note, reader.ReadIconAsset, reader.assetRoot);
                    unit = MatchMapReader.ReadUnit(document, Path.GetFileName(path), battle, visual,
                        ReadAnimations(document, false), reader.ReadModelScale(document));
                }
                catch (PackReadException exception)
                {
                    diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, exception.File, exception.Line,
                        "地图单位已忽略：" + exception.Message));
                }
                catch (Exception exception) when (PackFiles.IsReadError(exception))
                {
                    diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, source, 1,
                        "地图单位已忽略：" + PackFiles.DescribeError(exception)));
                }
                if (unit != null) yield return unit;
            }
        }

        MapLightPreset ReadLightPreset(CnsDocument document)
        {
            var preset = document.Get("Light", "preset");
            if (PackFiles.NameComparer.Equals(preset.Value, "night")) return MapLightPreset.Night;
            if (!string.IsNullOrWhiteSpace(preset.Value) && !PackFiles.NameComparer.Equals(preset.Value, "day"))
                Note(document, preset.Line, "Light preset 只支持 day 或 night，已使用 day");
            return MapLightPreset.Day;
        }

        static IReadOnlyList<MapBox> ReadBoxes(CnsDocument document, Vector3 min, Vector3 max)
        {
            var boxes = new List<MapBox>();
            foreach (var section in document.Sections)
            {
                if (!section.Name.StartsWith("Box ", StringComparison.OrdinalIgnoreCase)) continue;
                Vector3 center = RequiredVector(document, section.Name, "center");
                Vector3 size = RequiredVector(document, section.Name, "size", true);
                if (size.x <= 0 || size.y <= 0 || size.z <= 0)
                    throw document.Error(document.Get(section.Name, "size").Line, "方块尺寸须为正数");
                var flag = document.Get(section.Name, "walkable");
                bool walkable = false;
                if (!string.IsNullOrEmpty(flag.Value) && !bool.TryParse(flag.Value, out walkable))
                    throw document.Error(flag.Line, "walkable 须写 true 或 false");
                boxes.Add(new MapBox(center, size, walkable));
            }

            if (boxes.Count == 0)
            {
                var center = (min + max) * .5f;
                center.y = -.5f;
                boxes.Add(new MapBox(center, new Vector3(max.x - min.x + 2, 1, max.z - min.z + 2), true));
            }
            return boxes.AsReadOnly();
        }

        HeroAiProfile ReadHeroAi()
        {
            try { return HeroAiReader.Read(ReadCns("ai.cns", false), Note); }
            catch (PackReadException exception)
            {
                diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, exception.File, exception.Line,
                    "人物 AI 已回退到通用 AI：" + exception.Message));
                return HeroAiProfile.Default;
            }
        }

        CnsDocument ReadOwnedEquipmentFile()
        {
            try { return ReadCns("equip.cns", false); }
            catch (PackReadException exception)
            {
                diagnostics.Add(new PackDiagnostic(PackSeverity.Error, exception.File, exception.Line,
                    "专属装备无法读取：" + exception.Message));
                return null;
            }
        }

        string ReadEffectModel(CnsDocument document, CnsDocument.Field field) => Asset(document, field, null, true);
        string ReadIconAsset(CnsDocument document, CnsDocument.Field field) => Asset(document, field, null);

        string Asset(CnsDocument document, CnsDocument.Field field, string defaultFile, bool glb = false)
        {
            string relative = string.IsNullOrWhiteSpace(field.Value) ? defaultFile : field.Value;
            if (string.IsNullOrWhiteSpace(relative)) return null;
            try
            {
                string matched = PackFiles.Find(readRoot, relative);
                if (matched == null || Directory.Exists(matched))
                {
                    if (!string.IsNullOrWhiteSpace(field.Value))
                        throw document.Error(field.Line, "找不到包内文件：" + relative);
                    return null;
                }
                if (glb) CheckGlb(matched, SourceFile(Path.GetRelativePath(readRoot, matched)));
                return Path.Combine(assetRoot, Path.GetRelativePath(readRoot, matched));
            }
            catch (Exception exception) when (PackFiles.IsReadError(exception))
            {
                throw document.Error(field.Line, PackFiles.DescribeError(exception));
            }
        }

        static void CheckGlb(string path, string file)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 20 || reader.ReadUInt32() != 0x46546C67 || reader.ReadUInt32() != 2 ||
                    reader.ReadUInt32() != stream.Length)
                    throw new PackReadException(file, 0, "GLB 文件头损坏或版本不支持");
                uint jsonLength = reader.ReadUInt32();
                if (jsonLength < 4 || jsonLength % 4 != 0 || stream.Length - 20 < jsonLength ||
                    reader.ReadUInt32() != 0x4E4F534A)
                    throw new PackReadException(file, 0, "GLB 缺少有效的 JSON 数据块");
                int first;
                do { first = reader.ReadByte(); } while (stream.Position < 20 + jsonLength && (first == ' ' || first == '\r' || first == '\n' || first == '\t'));
                if (first != '{') throw new PackReadException(file, 0, "GLB 的 JSON 数据无法读入");
            }
        }

        void WarnLayoutSyntax(PackReadException exception) =>
            diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, exception.File, exception.Line, exception.Message + "，已忽略"));

        CnsDocument ReadCns(string relative, bool required, Action<PackReadException> recover = null)
        {
            string file = SourceFile(relative);
            try
            {
                string path = PackFiles.Find(readRoot, relative);
                if (path != null && !Directory.Exists(path)) return CnsDocument.Read(path, file, recover);
            }
            catch (Exception exception) when (PackFiles.IsReadError(exception))
            {
                throw new PackReadException(file, 1, PackFiles.DescribeError(exception));
            }
            if (required) throw new PackReadException(file, 1, "缺少 " + relative);
            return null;
        }

        string PublicPath(string relative) => Path.Combine(assetRoot, Path.GetRelativePath(readRoot, PackFiles.Find(readRoot, relative)));

        string SourceFile(string relative) => sourceRoot.TrimEnd('/', '\\') + "/" + relative.Replace('\\', '/');

        static string WithDefault(CnsDocument document, string section, string key, string fallback)
        {
            string value = document.Get(section, key).Value;
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }

        static float NumberOrDefault(CnsDocument document, string section, string key, float fallback)
        {
            var field = document.Get(section, key);
            return string.IsNullOrWhiteSpace(field.Value) ? fallback : Number(document, field, key);
        }

        static float Number(CnsDocument document, CnsDocument.Field field, string name)
        {
            if (!float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                float.IsNaN(value) || float.IsInfinity(value))
                throw document.Error(field.Line, name + " 须为可计算的数字");
            return value;
        }

        static Vector3 VectorOrDefault(CnsDocument document, string section, string key, Vector3 fallback)
        {
            var field = document.Get(section, key);
            return string.IsNullOrWhiteSpace(field.Value) ? fallback : Vector(document, field, key, false);
        }

        static Vector3 RequiredVector(CnsDocument document, string section, string key, bool requireHeight = false)
        {
            var field = document.Get(section, key);
            if (string.IsNullOrWhiteSpace(field.Value))
                throw document.Error(field.Line, "缺少 [" + section + "] " + key);
            return Vector(document, field, key, requireHeight);
        }

        static Vector3 Vector(CnsDocument document, CnsDocument.Field field, string key, bool requireHeight)
        {
            string[] parts = field.Value.Split(',');
            if (parts.Length != 3 && (requireHeight || parts.Length != 2))
                throw document.Error(field.Line, key + (requireHeight ? " 须为 x,y,z" : " 须为 x,z 或 x,y,z"));
            float x = Number(document, new CnsDocument.Field(parts[0], field.Line), key) / UnitsPerMeter;
            float y = parts.Length == 3 ? Number(document, new CnsDocument.Field(parts[1], field.Line), key) / UnitsPerMeter : 0f;
            float z = Number(document, new CnsDocument.Field(parts[parts.Length - 1], field.Line), key) / UnitsPerMeter;
            if (Math.Abs(x) > 1e18f || Math.Abs(y) > 1e18f || Math.Abs(z) > 1e18f)
                throw document.Error(field.Line, key + " 超出引擎可计算的坐标范围");
            return new Vector3(x, y, z);
        }

        void Note(CnsDocument document, int line, string message) =>
            diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, document.File, line, message));
    }
}
