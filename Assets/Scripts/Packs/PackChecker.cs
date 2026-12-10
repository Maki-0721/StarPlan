using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace StarPlan
{
    internal sealed class PackCheckResult
    {
        internal int Files { get; }
        internal IReadOnlyList<PackDiagnostic> Issues { get; }
        internal int Errors => Issues.Count(issue => issue.Severity == PackSeverity.Error);
        internal string Summary => $"检查完成 · {Files} 个配置文件 · {Errors} 个错误 · {Issues.Count - Errors} 条提醒";

        internal PackCheckResult(int files, IReadOnlyList<PackDiagnostic> issues)
        {
            Files = files;
            Issues = issues;
        }

        internal static string Format(PackDiagnostic issue)
        {
            string level = issue.Severity == PackSeverity.Error ? "错误" : "提醒";
            return $"[{level}] {issue.File} 第 {Math.Max(1, issue.Line)} 行：{issue.Message}";
        }

        internal string AsText() => string.Join(Environment.NewLine, new[] { Summary }.Concat(Issues.Select(Format)));
    }

    internal sealed class PackChecker
    {
        static readonly StringComparer Names = PackFiles.NameComparer;
        static readonly (string Name, PackKind Kind)[] MainFiles =
        {
            ("hero.cns", PackKind.Hero), ("map.cns", PackKind.Map), ("equip.cns", PackKind.Equipment),
            ("layout.cns", PackKind.Layout), ("mode.cns", PackKind.Mode)
        };

        static readonly HashSet<string> EffectLinks = new HashSet<string>(
            new[] { "onHit", "onDamage", "onKill", "onDeath", "onEnter", "onExit", "onEnd", "inside" }, Names);

        readonly List<PackDiagnostic> issues = new List<PackDiagnostic>();
        readonly HashSet<string> sounds, builtInMotions;
        readonly Dictionary<string, HashSet<string>> modelMotions = new Dictionary<string, HashSet<string>>(Names);
        readonly string scratch;
        int files, archives;

        // Resources are read once on the main thread, before scanning files on a worker.
        internal PackChecker(string cacheRoot)
        {
            scratch = Path.Combine(cacheRoot, "check-" + Guid.NewGuid().ToString("N"));
            sounds = new HashSet<string>(Resources.LoadAll<AudioClip>("Audio/Sfx").Select(sound => sound.name), Names);
            builtInMotions = new HashSet<string>(HumanoidMotions.AvailableNames(), Names);
        }

        internal PackCheckResult Check(string path)
        {
            string label = string.IsNullOrEmpty(path) ? "包路径" : Path.GetFileName(path.TrimEnd('/', '\\'));
            if (string.IsNullOrEmpty(label)) label = "包路径";
            try
            {
                if (string.IsNullOrWhiteSpace(path)) throw new PackFileException("请填写目录、ZIP 或独立装备配置的路径");
                string full = Path.GetFullPath(path);
                if (Directory.Exists(full))
                {
                    PackFiles.IsFolder(full);
                    Scan(full, "", full, null, default);
                }
                else if (File.Exists(full) && Names.Equals(Path.GetExtension(full), ".zip"))
                    ScanArchive(full, label + "!");
                else if (File.Exists(full) && Names.Equals(Path.GetExtension(full), ".cns") &&
                    Names.Equals(Path.GetFileName(Path.GetDirectoryName(full)), "Equipment"))
                    Scan(Path.GetDirectoryName(full), "", Path.GetDirectoryName(full), null, default, full);
                else
                    throw new PackFileException("无法访问所选目录、ZIP 或独立装备配置");
                if (files == 0 && issues.Count == 0)
                    Report(PackSeverity.Warning, label, 1, "没有找到 .cns 文件");
            }
            catch (Exception error) when (PackFiles.IsReadError(error))
            {
                Report(PackSeverity.Error, label, 1, PackFiles.DescribeError(error));
            }
            finally
            {
                if (Directory.Exists(scratch))
                {
                    try { Directory.Delete(scratch, true); }
                    catch (Exception error) when (PackFiles.IsReadError(error))
                    {
                        Report(PackSeverity.Warning, label, 1, "未能清理检查用的临时目录");
                    }
                }
            }
            return new PackCheckResult(files, issues.OrderBy(issue => issue.File, Names).ThenBy(issue => issue.Line)
                .ThenByDescending(issue => issue.Severity).ToArray());
        }

        void ScanArchive(string full, string label)
        {
            try
            {
                PackFiles.IsFolder(full);
                string expanded = Path.Combine(scratch, (++archives).ToString());
                PackFiles.ExtractZip(full, expanded);
                Scan(expanded, label, expanded, null, default);
            }
            catch (Exception error) when (PackFiles.IsReadError(error))
            {
                Report(PackSeverity.Error, label, 1, PackFiles.DescribeError(error));
            }
        }

        void Scan(string directory, string prefix, string scope, string mapScope,
            (CnsDocument Config, string Root) character, string singleConfig = null)
        {
            string[] entries;
            try { entries = singleConfig == null ? PackFiles.Entries(directory) : new[] { singleConfig }; }
            catch (Exception error) when (PackFiles.IsReadError(error))
            {
                Report(PackSeverity.Error, prefix, 1, PackFiles.DescribeError(error));
                return;
            }

            var folders = new List<string>();
            var documents = new List<(string Path, CnsDocument Document)>();
            var collisions = new HashSet<string>(entries.GroupBy(Path.GetFileName, Names)
                .Where(group => group.Count() > 1).Select(group => group.Key), Names);
            foreach (string entry in entries)
            {
                string name = Path.GetFileName(entry);
                string display = Join(prefix, name);
                if (collisions.Contains(name))
                {
                    Report(PackSeverity.Error, display, 1, "同一目录中有仅大小写不同的名称");
                    continue;
                }
                try
                {
                    if (PackFiles.IsFolder(entry)) folders.Add(entry);
                    else if (Names.Equals(Path.GetExtension(entry), ".cns"))
                    {
                        files++;
                        documents.Add((entry, CnsDocument.Read(entry, display, SyntaxError)));
                    }
                    else if (Names.Equals(Path.GetFileName(directory), "chars") && Names.Equals(Path.GetExtension(entry), ".zip"))
                        ScanArchive(entry, display + "!");
                }
                catch (PackReadException error) { SyntaxError(error); }
                catch (Exception error) when (PackFiles.IsReadError(error))
                {
                    Report(PackSeverity.Error, display, 1, PackFiles.DescribeError(error));
                }
            }

            CnsDocument Find(string name) => documents.FirstOrDefault(entry => Names.Equals(Path.GetFileName(entry.Path), name)).Document;
            string parent = Path.GetFileName(Path.GetDirectoryName(directory));
            bool flatEquipment = singleConfig != null || Names.Equals(Path.GetFileName(directory), "Equipment") &&
                !Names.Equals(parent, "chars") && !Names.Equals(parent, "map") && !Names.Equals(parent, "modes") &&
                !Names.Equals(parent, "skins") && !Names.Equals(parent, "units");
            var heroHere = flatEquipment ? null : Find("hero.cns");
            bool mapHere = !flatEquipment && Find("map.cns") != null;
            if (mapHere) mapScope = directory;
            if (heroHere != null) character = (heroHere, directory);
            if (flatEquipment || heroHere != null || mapHere || Find("skin.cns") != null || Find("unit.cns") != null ||
                Find("layout.cns") != null || Find("mode.cns") != null || Find("equip.cns") != null && character.Config == null)
                scope = directory;

            // packs\templates 是给玩家复制的样板，不会被游戏读取：equip.cns 按通用装备查字段，
            // 地图和装备只查字段不试加载（样板里的配方材料、塔兵野怪单位本来就不在这个文件夹）。
            bool templates = Names.Equals(Path.GetFileName(directory), "templates");
            foreach (var item in documents)
            {
                string kind = Kind(item.Path, character.Config != null && !templates, flatEquipment);
                switch (kind)
                {
                    case "hero":
                    case "skills":
                        CheckFields(item.Document, kind, scope, mapScope, character,
                            Effects(heroHere, Find("skills.cns")));
                        break;
                    default:
                        CheckFields(item.Document, kind, scope, mapScope, character, Effects(item.Document));
                        if (kind == "unit" && !mapHere && mapScope == null)
                            CheckStandaloneUnit(item.Document, Path.GetFileName(directory));
                        break;
                }
            }

            bool ownsEquipment = heroHere != null || character.Config != null && Find("equip.cns") != null;
            foreach (var main in MainFiles)
            {
                if (flatEquipment || main.Kind == PackKind.Equipment && ownsEquipment) continue;
                if (templates && main.Kind != PackKind.Hero) continue;
                if (Find(main.Name) == null) continue;
                CheckLoad(directory, prefix, main.Name, main.Kind, Path.GetFileName(directory));
            }
            foreach (var item in documents)
                if (flatEquipment)
                    CheckLoad(directory, prefix, Path.GetFileName(item.Path), PackKind.Equipment,
                        Path.GetFileNameWithoutExtension(item.Path));
            foreach (string folder in folders)
                Scan(folder, Join(prefix, Path.GetFileName(folder)), scope, mapScope, character);
        }

        static string Kind(string file, bool character, bool flatEquipment)
        {
            string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            if (flatEquipment) return "equipment";
            switch (name)
            {
                case "hero": case "skills": case "skin": case "map": case "unit":
                case "ai": case "mode": case "layout":
                    return name;
                case "equip": return character ? "owned" : "equipment";
                default:
                    return null;
            }
        }

        void CheckFields(CnsDocument document, string kind, string scope, string mapScope,
            (CnsDocument Config, string Root) character, HashSet<string> effects)
        {
            if (kind == "hero") RequireSection(document, "Role", "role");
            if (kind == "unit") RequireSection(document, "Info", "kind");
            if (kind == "map")
            {
                RequireSection(document, "Spawn", "teamA", "teamB");
                RequireSection(document, "Crystal", "teamA", "teamB");
            }

            foreach (var section in document.Sections)
            {
                string group = PackCheckFields.Group(section.Name);
                var known = kind == null ? null : PackCheckFields.Known(document, kind, group);
                if (known?.Length == 0)
                    Report(PackSeverity.Warning, document.File, section.Line, $"未识别配置段 [{section.Name}]");
                foreach (string key in PackCheckFields.Required(kind, group)) RequireField(document, section, key);
                if (Names.Equals(group, "Effect") && section.Fields.Values.Any(field => !string.IsNullOrWhiteSpace(field.Value)))
                    RequireField(document, section, "type");
                if (kind == "mode" && Names.Equals(group, "Win"))
                {
                    string by = document.Get(section.Name, "by").Value;
                    if (Names.Equals(by, "kills") || Names.Equals(by, "time")) RequireField(document, section, by);
                }

                foreach (var pair in section.Fields)
                {
                    string key = pair.Key;
                    var field = pair.Value;
                    if (known?.Length > 0 && !known.Contains(key, Names))
                    {
                        string suggestion = PackCheckFields.Suggest(key.Length <= 96 ? key : "", known);
                        string help = suggestion == null ? "" : $"，你是不是想写 {suggestion}？";
                        Report(PackSeverity.Warning, document.File, field.Line, $"{key} 不认识{help}");
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(field.Value)) continue;
                    var range = PackCheckFields.RangeProblem(kind, group, key, field.Value);
                    if (range != null) Report(PackSeverity.Error, document.File, field.Line, $"{key} {range}");
                    CheckReference(document, group, key, field, scope, mapScope, kind, character);
                    if (RefersToEffect(group, key))
                    {
                        bool exactReward = Names.Equals(group, "Reward") &&
                            (Names.Equals(key, "killerEffect") || effects.Contains(field.Value));
                        var links = exactReward ? new[] { field.Value } : PackCheckFields.List(field.Value);
                        foreach (string id in links)
                            if (!effects.Contains(id)) Report(PackSeverity.Error, document.File, field.Line, $"引用的效果不存在：{id}");
                    }
                }
            }
        }

        void CheckReference(CnsDocument document, string group, string key, CnsDocument.Field field,
            string scope, string mapScope, string kind, (CnsDocument Config, string Root) character)
        {
            string source = field.Value;
            string type = null;
            string basePath = scope;
            bool Is(string name) => Names.Equals(key, name);
            bool In(string name) => Names.Equals(group, name);
            if (In("Animation"))
            {
                if (!source.Contains("/") && !source.Contains("\\") && !source.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) &&
                    !source.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) && !source.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                {
                    if (kind != "unit" && builtInMotions.Contains(source)) return;
                    var model = document.Get("Info", "model").Value;
                    string parentScope = scope;
                    if (kind == "unit")
                    {
                        var shared = document.Get("Model", "sharedModel").Value;
                        if (!string.IsNullOrWhiteSpace(shared))
                        {
                            model = shared;
                            parentScope = mapScope ?? scope;
                        }
                    }
                    if (kind == "skin" && string.IsNullOrWhiteSpace(model) && character.Config != null &&
                        Resolve(scope, "model.glb", out _) == null)
                    {
                        model = character.Config.Get("Info", "model").Value;
                        parentScope = character.Root;
                    }
                    if (Names.Equals(model, "cube")) return;
                    string path = Resolve(parentScope, string.IsNullOrWhiteSpace(model) ? "model.glb" : model, out _);
                    if (path != null && !Clips(path).Contains(source))
                        Report(PackSeverity.Warning, document.File, field.Line, $"模型中找不到动作片段：{source}");
                    return;
                }
                type = "动作";
            }
            else if (In("Texture") || Is("vfxTexture") || Is("icon") || In("Portrait") && Is("splash") ||
                In("Info") && (Is("cover") || Is("portrait")) ||
                In("Light") && Is("skybox")) type = "图片";
            else if ((In("Element") || In("Desktop")) && Is("image"))
            {
                type = "图片";
                if (source.StartsWith("ui/", StringComparison.OrdinalIgnoreCase) || source.StartsWith("ui\\", StringComparison.OrdinalIgnoreCase))
                    source = source.Substring(3);
            }
            else if (In("Sound") || In("Music") && Is("track") ||
                     (In("Effect") || In("Active") || In("Passive")) && Is("sound"))
            {
                if (!In("Sound") && !In("Music") && (sounds.Contains(source) ||
                    !string.IsNullOrWhiteSpace(character.Config?.Get("Sound", source).Value))) return;
                type = "声音";
            }
            else if (Is("model") && (In("Info") || In("Summon")))
            {
                if (Names.Equals(source, "cube")) return;
                type = "模型";
            }
            else if (In("Model") && Is("sharedModel"))
            {
                type = "模型";
                basePath = mapScope ?? scope;
            }
            else if (In("Info") && (Is("scene") || Is("collision")) || Is("prop")) type = "模型";
            if (type == null) return;
            if (Resolve(basePath, source, out string error) == null)
                Report(PackSeverity.Error, document.File, field.Line, $"找不到包内{type}文件 {source}{error}");
        }

        static string Resolve(string root, string relative, out string explanation)
        {
            explanation = "";
            try
            {
                string found = PackFiles.Find(root, relative);
                return found != null && File.Exists(found) ? found : null;
            }
            catch (Exception error) when (PackFiles.IsReadError(error))
            {
                explanation = $"（{PackFiles.DescribeError(error)}）";
                return null;
            }
        }

        [Serializable]
        sealed class GlbClip { public string name = null; }
        [Serializable]
        sealed class GlbClips { public GlbClip[] animations = null; }

        HashSet<string> Clips(string path)
        {
            if (modelMotions.TryGetValue(path, out var names)) return names;
            names = new HashSet<string>(Names);
            modelMotions.Add(path, names);
            try
            {
                using var stream = File.OpenRead(path);
                using var reader = new BinaryReader(stream);
                if (stream.Length < 20 || reader.ReadUInt32() != 0x46546c67 || reader.ReadUInt32() != 2) return names;
                if (reader.ReadUInt32() != stream.Length) return names;
                int length = reader.ReadInt32();
                if (length <= 0 || length > stream.Length - 20 || reader.ReadUInt32() != 0x4e4f534a) return names;
                var info = JsonUtility.FromJson<GlbClips>(Encoding.UTF8.GetString(reader.ReadBytes(length)));
                if (info?.animations != null)
                    foreach (var clip in info.animations)
                        if (!string.IsNullOrWhiteSpace(clip?.name)) names.Add(clip.name);
            }
            catch (Exception error) when (PackFiles.IsReadError(error)) { }
            return names;
        }

        void CheckStandaloneUnit(CnsDocument document, string defaultId)
        {
            try
            {
                var battle = BattleReader.Read(document, null, (source, field) => null, null);
                MatchMapReader.ReadUnit(document, defaultId, battle, null, null);
            }
            catch (PackReadException error) { LoaderError(error); }
        }

        void CheckLoad(string path, string prefix, string main, PackKind kind, string id)
        {
            var notes = new List<PackDiagnostic>();
            try { new PackReader(path, path, prefix, notes).Read(kind, main, id); }
            catch (PackReadException error) { LoaderError(error); }
            catch (Exception error) when (PackFiles.IsReadError(error))
            { Report(PackSeverity.Error, Join(prefix, main), 1, PackFiles.DescribeError(error)); }
            foreach (var note in notes)
            {
                string file = note.File.TrimStart('/');
                if (note.Severity != PackSeverity.Warning || !issues.Any(issue =>
                    issue.Line == note.Line && Names.Equals(issue.File, file)))
                    Report(note.Severity, file, note.Line, note.Message);
            }
        }

        void LoaderError(PackReadException error)
        {
            if (!issues.Any(issue => issue.Severity == PackSeverity.Error && issue.Line == error.Line &&
                Names.Equals(issue.File, error.File.TrimStart('/')))) SyntaxError(error);
        }

        void SyntaxError(PackReadException error) => Report(PackSeverity.Error, error.File, error.Line, error.Message);

        void RequireSection(CnsDocument document, string section, params string[] keys)
        {
            if (document.Find(section) == null)
                foreach (string key in keys) Report(PackSeverity.Error, document.File, 1, $"缺少必填项 [{section}] {key}");
        }

        void RequireField(CnsDocument document, CnsDocument.Section section, string key)
        {
            var field = document.Get(section.Name, key);
            if (string.IsNullOrWhiteSpace(field.Value))
                Report(PackSeverity.Error, document.File, field.Line, $"缺少必填项 [{section.Name}] {key}");
        }

        void Report(PackSeverity severity, string file, int line, string message)
        {
            file = file.TrimStart('/');
            line = Math.Max(1, line);
            if (issues.Any(issue => Names.Equals(issue.File, file) && issue.Line == line &&
                issue.Message == message && issue.Severity == severity)) return;
            issues.Add(new PackDiagnostic(severity, file, line, message));
        }

        static HashSet<string> Effects(params CnsDocument[] documents) => new HashSet<string>(documents
            .Where(document => document != null).SelectMany(document => document.Sections)
            .Where(section => section.Name.StartsWith("Effect ", StringComparison.OrdinalIgnoreCase) &&
                section.Fields.Values.Any(field => !string.IsNullOrWhiteSpace(field.Value)))
            .Select(section => section.Name.Substring(7).Trim()), Names);

        static bool RefersToEffect(string group, string key)
        {
            if (Names.Equals(group, "Reward")) return Names.Equals(key, "teamEffect") || Names.Equals(key, "killerEffect");
            if (Names.Equals(group, "State") || Names.Equals(group, "Active") || Names.Equals(group, "Passive"))
                if (Names.Equals(key, "effects")) return true;
            return (Names.Equals(group, "Effect") || Names.Equals(group, "Active") || Names.Equals(group, "Passive")) &&
                EffectLinks.Contains(key);
        }

        static string Join(string prefix, string name) => string.IsNullOrEmpty(prefix) ? name : prefix + "/" + name;
    }
}
