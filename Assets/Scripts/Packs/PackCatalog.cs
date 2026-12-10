using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StarPlan
{
    public sealed class PackCatalog
    {
        sealed class Source
        {
            internal readonly PackKind Kind;
            internal readonly string Key, Path, Display, MainFile, DefaultId;
            internal readonly bool IsZip, IsFile, CaseCollision;

            internal Source(PackKind kind, string key, string path, string display, string mainFile, string defaultId,
                bool isZip = false, bool isFile = false, bool caseCollision = false)
            {
                Kind = kind;
                Key = key;
                Path = path;
                Display = display;
                MainFile = mainFile;
                DefaultId = defaultId;
                IsZip = isZip;
                IsFile = isFile;
                CaseCollision = caseCollision;
            }

            internal string MainDisplay => (IsFile ? ParentDisplay : Display) + "/" + MainFile;
            internal string ParentDisplay => Display.Substring(0, Display.LastIndexOf('/'));
        }

        sealed class Loaded
        {
            internal readonly string Fingerprint, MainFile, DefaultId, Display;
            internal readonly PackKind Kind;
            internal readonly int IdLine;
            internal readonly ContentPack Pack;

            internal Loaded(string fingerprint, PackKind kind, string mainFile, string defaultId, string display, int idLine, ContentPack pack)
            {
                Fingerprint = fingerprint;
                Kind = kind;
                MainFile = mainFile;
                DefaultId = defaultId;
                Display = display;
                IdLine = idLine;
                Pack = pack;
            }
        }

        readonly object refreshLock = new object();
        readonly string cacheRoot;
        readonly IReadOnlyList<MapPack> builtInMaps;
        readonly IReadOnlyList<EquipmentPack> builtInEquipment;
        readonly IReadOnlyList<ModePack> bundledModes;
        internal IReadOnlyList<PackDiagnostic> BuiltInNotes { get; }
        Dictionary<string, Loaded> previous = new Dictionary<string, Loaded>(PackFiles.NameComparer);
        public PackSnapshot Current { get; private set; } = PackSnapshot.Empty;

        public PackCatalog(string cacheRoot, string builtInRoot = null, string bundledModeRoot = null)
        {
            this.cacheRoot = Path.GetFullPath(cacheRoot);
            var notes = new List<PackDiagnostic>();
            builtInMaps = ReadBuiltIn<MapPack>(builtInRoot, PackKind.Map, "内置地图", notes);
            builtInEquipment = ReadBuiltIn<EquipmentPack>(builtInRoot, PackKind.Equipment, "内置装备", notes);
            bundledModes = ReadBuiltIn<ModePack>(bundledModeRoot, PackKind.Mode, "随包模式", notes);
            if (builtInMaps.Count > 0 || builtInEquipment.Count > 0 || bundledModes.Count > 0)
                Current = CreateSnapshot(Array.Empty<ContentPack>(), notes, out _);
            BuiltInNotes = notes.AsReadOnly();
            RestoreIndex();
        }

        static IReadOnlyList<T> ReadBuiltIn<T>(string root, PackKind kind, string label, List<PackDiagnostic> notes)
            where T : ContentPack
        {
            var packs = new List<T>();
            if (!Directory.Exists(root)) return packs;
            try
            {
                foreach (var source in Discover(root, "内置/", kind))
                {
                    try
                    {
                        string directory = source.IsFile ? Path.GetDirectoryName(source.Path) : source.Path;
                        string display = source.IsFile ? source.ParentDisplay : source.Display;
                        var reader = new PackReader(directory, directory, display, notes);
                        var pack = (T)reader.Read(kind, source.MainFile, source.DefaultId);
                        if (packs.Any(other => PackFiles.NameComparer.Equals(other.Id, pack.Id)))
                            throw new PackReadException(pack.SourceFile, reader.IdLine, "重复的" + label + " ID：" + pack.Id);
                        packs.Add(pack);
                    }
                    catch (PackReadException error)
                    {
                        notes.Add(new PackDiagnostic(PackSeverity.Error, error.File, error.Line, error.Message));
                    }
                    catch (Exception error) when (PackFiles.IsReadError(error))
                    {
                        notes.Add(new PackDiagnostic(PackSeverity.Error, source.MainDisplay, 0, PackFiles.DescribeError(error)));
                    }
                }
            }
            catch (Exception error) when (PackFiles.IsReadError(error))
            {
                notes.Add(new PackDiagnostic(PackSeverity.Error, label, 0, PackFiles.DescribeError(error)));
            }
            return packs.AsReadOnly();
        }

        public PackRefreshResult Refresh(string sourcePath)
        {
            lock (refreshLock)
            {
                var diagnostics = new List<PackDiagnostic>();
                string temporary = Path.Combine(cacheRoot, "refresh-" + Guid.NewGuid().ToString("N"));
                try
                {
                    string root = OpenSource(sourcePath, temporary, out string logicalPrefix);
                    var sources = Discover(root, logicalPrefix);
                    string folder = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (logicalPrefix.Length == 0 && sources.Count == 0 &&
                        (PackFiles.NameComparer.Equals(Path.GetFileName(Path.GetDirectoryName(folder)), "map") ||
                         File.Exists(PackFiles.Find(root, "map.cns"))))
                    {
                        string name = Path.GetFileName(folder);
                        string display = "map/" + name;
                        sources.Add(new Source(PackKind.Map, display, root, display, "map.cns", name));
                        return Load(sources, temporary, diagnostics, mergeMap: true);
                    }
                    return Load(sources, temporary, diagnostics);
                }
                catch (Exception exception) when (PackFiles.IsReadError(exception))
                {
                    diagnostics.Add(new PackDiagnostic(PackSeverity.Error, RootLabel(sourcePath), 0,
                        PackFiles.DescribeError(exception) + "（保留当前内容）"));
                    return new PackRefreshResult(Current, diagnostics.AsReadOnly(), false, 0, 0, 0, 1);
                }
                finally
                {
                    RemoveTemporary(temporary);
                }
            }
        }

        public PackRefreshResult RefreshHero(string sourcePath, HeroPack selected)
        {
            lock (refreshLock)
            {
                var diagnostics = new List<PackDiagnostic>();
                if (selected == null) return Failure("chars", 0, "没有选择人物包", false);
                string key = previous.FirstOrDefault(pair => pair.Value.Pack is HeroPack hero &&
                    (ReferenceEquals(hero, selected) || PackFiles.NameComparer.Equals(hero.SourceFile, selected.SourceFile) &&
                     PackFiles.NameComparer.Equals(hero.Id, selected.Id))).Key;
                if (key == null) return Failure(selected.SourceFile, 1, "找不到当前人物包的登记", false);

                string temporary = Path.Combine(cacheRoot, "refresh-" + Guid.NewGuid().ToString("N"));
                try
                {
                    string root = OpenSource(sourcePath, temporary, out string logicalPrefix);
                    var source = Discover(root, logicalPrefix, PackKind.Hero)
                        .FirstOrDefault(candidate => PackFiles.NameComparer.Equals(candidate.Key, key));
                    if (source == null) return Failure(selected.SourceFile, 1, "人物包已从源目录移除", true);

                    Loaded next;
                    try { next = LoadSource(source, Path.Combine(temporary, "package"), diagnostics); }
                    catch (PackReadException exception) { return Failure(exception.File, exception.Line, exception.Message, true); }
                    catch (Exception exception) when (PackFiles.IsReadError(exception))
                    { return Failure(source.MainDisplay, 1, PackFiles.DescribeError(exception), true); }

                    var conflicting = previous.FirstOrDefault(pair => pair.Value.Pack is HeroPack &&
                        !PackFiles.NameComparer.Equals(pair.Key, key) && PackFiles.NameComparer.Equals(pair.Value.Pack.Id, next.Pack.Id)).Value;
                    if (conflicting != null)
                        return Failure(next.Pack.SourceFile, next.IdLine,
                            $"重复 ID {next.Pack.Id}，现有人物包在 {conflicting.Pack.SourceFile}", true);

                    bool updated = !StringComparer.Ordinal.Equals(previous[key].Fingerprint, next.Fingerprint);
                    var entries = new Dictionary<string, Loaded>(previous, PackFiles.NameComparer) { [key] = next };
                    SaveAvailableIndex(entries, temporary, diagnostics);
                    previous = entries;
                    Current = CreateSnapshot(entries.OrderBy(pair => pair.Value.Kind)
                        .ThenBy(pair => pair.Key, PackFiles.NameComparer).Select(pair => pair.Value.Pack), diagnostics, out _);
                    return new PackRefreshResult(Current, diagnostics.AsReadOnly(), true, 0, updated ? 1 : 0, 0, 0);
                }
                catch (Exception exception) when (PackFiles.IsReadError(exception))
                {
                    return Failure(RootLabel(sourcePath), 0, PackFiles.DescribeError(exception), false);
                }
                finally { RemoveTemporary(temporary); }

                PackRefreshResult Failure(string file, int line, string message, bool sourceAvailable)
                {
                    diagnostics.Add(new PackDiagnostic(PackSeverity.Error, file, line, message + "（保留当前内容）"));
                    return new PackRefreshResult(Current, diagnostics.AsReadOnly(), sourceAvailable, 0, 0, 0, 1);
                }
            }
        }

        static string OpenSource(string sourcePath, string temporary, out string logicalPrefix)
        {
            logicalPrefix = "";
            if (string.IsNullOrWhiteSpace(sourcePath)) throw new PackFileException("没有选择包目录或 ZIP");
            string source = Path.GetFullPath(sourcePath);
            if (Directory.Exists(source)) return source;
            if (!File.Exists(source) || !PackFiles.NameComparer.Equals(Path.GetExtension(source), ".zip"))
                throw new PackFileException("无法访问包目录或 ZIP");

            string root = Path.Combine(temporary, "archive");
            PackFiles.ExtractZip(source, root);
            logicalPrefix = RootLabel(source) + "!/";
            // Compression utilities can include the selected root folder in its own ZIP.
            if (ContainsPackDirectories(root)) return root;
            var children = PackFiles.Entries(root);
            if (children.Length != 1 || !PackFiles.IsFolder(children[0]) || !ContainsPackDirectories(children[0])) return root;
            logicalPrefix += Path.GetFileName(children[0]) + "/";
            return children[0];
        }

        PackRefreshResult Load(List<Source> sources, string temporary, List<PackDiagnostic> diagnostics, bool mergeMap = false)
        {
            var current = new Dictionary<string, Loaded>(PackFiles.NameComparer);
            var ids = new Dictionary<PackKind, Dictionary<string, Loaded>>();
            foreach (PackKind kind in Enum.GetValues(typeof(PackKind)))
                ids.Add(kind, new Dictionary<string, Loaded>(PackFiles.NameComparer));

            if (mergeMap)
            {
                foreach (var pair in previous)
                {
                    if (PackFiles.NameComparer.Equals(pair.Key, sources[0].Key)) continue;
                    current.Add(pair.Key, pair.Value);
                    ids[pair.Value.Kind].Add(pair.Value.Pack.Id, pair.Value);
                }
            }

            int added = 0, updated = 0, failed = 0;
            for (int index = 0; index < sources.Count; index++)
            {
                Source source = sources[index];
                previous.TryGetValue(source.Key, out var lastGood);
                int failedBeforeRead = failed;
                int noteStart = diagnostics.Count;
                Loaded item;
                try
                {
                    item = LoadSource(source, Path.Combine(temporary, "package-" + index), diagnostics);
                    for (int note = noteStart; note < diagnostics.Count; note++)
                        if (diagnostics[note].Severity == PackSeverity.Error) failed++;
                }
                catch (PackReadException exception)
                {
                    ReportFailure(exception.File, exception.Line, exception.Message, lastGood);
                    item = lastGood;
                }
                catch (Exception exception) when (PackFiles.IsReadError(exception))
                {
                    ReportFailure(source.MainDisplay, 1, PackFiles.DescribeError(exception), lastGood);
                    item = lastGood;
                }

                if (item == null || current.ContainsKey(source.Key)) continue;
                var selectedIds = ids[source.Kind];
                if (selectedIds.TryGetValue(item.Pack.Id, out var earlier))
                {
                    bool canRetain = lastGood != null && !ReferenceEquals(item, lastGood) && !selectedIds.ContainsKey(lastGood.Pack.Id);
                    string retained = canRetain ? "（保留上一次可用版本）" : "";
                    diagnostics.Add(new PackDiagnostic(PackSeverity.Error, item.Pack.SourceFile, item.IdLine,
                        $"重复 ID {item.Pack.Id}，先读取的包在 {earlier.Pack.SourceFile}{retained}"));
                    if (failed == failedBeforeRead) failed++;
                    if (!canRetain) continue;
                    item = lastGood;
                }

                selectedIds.Add(item.Pack.Id, item);
                current.Add(source.Key, item);
                if (lastGood == null) added++;
                else if (!StringComparer.Ordinal.Equals(lastGood.Fingerprint, item.Fingerprint)) updated++;
            }

            int removed = previous.Keys.Count(key => !current.ContainsKey(key));
            var snapshot = CreateSnapshot(current.Values.Select(item => item.Pack), diagnostics, out int rejectedEquipment);
            failed += rejectedEquipment;
            SaveAvailableIndex(current, temporary, diagnostics);
            previous = current;
            Current = snapshot;
            return new PackRefreshResult(snapshot, diagnostics.AsReadOnly(), true, added, updated, removed, failed, mergeMap);

            void ReportFailure(string file, int line, string message, Loaded lastGood)
            {
                string retained = lastGood == null ? "" : "（保留上一次可用版本）";
                diagnostics.Add(new PackDiagnostic(PackSeverity.Error, file, line, message + retained));
                failed++;
            }
        }

        Loaded LoadSource(Source source, string packageTemporary, List<PackDiagnostic> diagnostics)
        {
            if (source.CaseCollision)
                throw new PackFileException("同一文件夹内存在仅大小写不同的包名：" + Path.GetFileName(source.Path));
            bool folder = PackFiles.IsFolder(source.Path);
            string display = source.IsFile ? source.ParentDisplay : source.Display;
            if (source.IsZip)
            {
                if (folder) throw new PackFileException("人物 ZIP 路径指向了文件夹");
                PackFiles.ExtractZip(source.Path, packageTemporary);
                if (PackFiles.Find(packageTemporary, "hero.cns") == null)
                {
                    var children = PackFiles.Entries(packageTemporary);
                    if (children.Length == 1 && PackFiles.IsFolder(children[0]))
                    {
                        packageTemporary = children[0];
                        display += "/" + Path.GetFileName(packageTemporary);
                    }
                }
            }
            else if (source.IsFile)
            {
                if (folder) throw new PackFileException("装备配置路径指向了文件夹");
                Directory.CreateDirectory(packageTemporary);
                File.Copy(source.Path, Path.Combine(packageTemporary, source.MainFile));
            }
            else
            {
                if (!folder) throw new PackFileException("包路径须是文件夹");
                PackFiles.CopyFolder(source.Path, packageTemporary);
            }

            string fingerprint = PackFiles.Fingerprint(packageTemporary);
            string assetRoot = Path.Combine(cacheRoot, "pack-" + fingerprint);
            var reader = new PackReader(packageTemporary, assetRoot, display, diagnostics);
            ContentPack pack = reader.Read(source.Kind, source.MainFile, source.DefaultId);
            if (!Directory.Exists(assetRoot))
            {
                try { Directory.Move(packageTemporary, assetRoot); }
                catch (IOException) when (Directory.Exists(assetRoot)) { }
            }
            return new Loaded(fingerprint, source.Kind, source.MainFile, source.DefaultId, display, reader.IdLine, pack);
        }

        const int IndexVersion = 2;
        string IndexPath => Path.Combine(cacheRoot, "index.bin");

        void SaveAvailableIndex(Dictionary<string, Loaded> entries, string temporary, List<PackDiagnostic> diagnostics)
        {
            try { SaveIndex(entries, temporary); }
            catch (Exception exception) when (PackFiles.IsReadError(exception))
            {
                diagnostics.Add(new PackDiagnostic(PackSeverity.Warning, "包缓存", 0, "无法保存上一次可用版本的索引"));
            }
        }

        void SaveIndex(Dictionary<string, Loaded> entries, string temporary)
        {
            Directory.CreateDirectory(temporary);
            string next = Path.Combine(temporary, "index.bin");
            using (var stream = File.Create(next))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(IndexVersion);
                writer.Write(entries.Count);
                foreach (var pair in entries.OrderBy(pair => pair.Value.Kind).ThenBy(pair => pair.Key, PackFiles.NameComparer))
                {
                    writer.Write(pair.Key);
                    writer.Write(pair.Value.Fingerprint);
                    writer.Write((int)pair.Value.Kind);
                    writer.Write(pair.Value.MainFile);
                    writer.Write(pair.Value.DefaultId);
                    writer.Write(pair.Value.Display);
                }
                writer.Flush();
                stream.Flush(true);
            }
            if (File.Exists(IndexPath)) File.Replace(next, IndexPath, null);
            else File.Move(next, IndexPath);
        }

        void RestoreIndex()
        {
            if (!File.Exists(IndexPath)) return;
            var restored = new Dictionary<string, Loaded>(PackFiles.NameComparer);
            var packs = new List<ContentPack>();
            var notes = new List<PackDiagnostic>();
            try
            {
                using (var stream = File.OpenRead(IndexPath))
                using (var reader = new BinaryReader(stream))
                {
                    int version = reader.ReadInt32();
                    if (version != 1 && version != IndexVersion) return;
                    int count = reader.ReadInt32();
                    for (int index = 0; index < count; index++)
                    {
                        string key = reader.ReadString();
                        string fingerprint = reader.ReadString();
                        var kind = (PackKind)reader.ReadInt32();
                        string mainFile = reader.ReadString();
                        string defaultId = reader.ReadString();
                        string display = reader.ReadString();
                        if (fingerprint.Length != 64 || fingerprint.Any(character => !Uri.IsHexDigit(character)) ||
                            !Enum.IsDefined(typeof(PackKind), kind)) continue;
                        if (version == 1) display = RestoreLegacyDisplay(display, key, mainFile, kind);
                        string assetRoot = Path.Combine(cacheRoot, "pack-" + fingerprint);
                        try
                        {
                            var packReader = new PackReader(assetRoot, assetRoot, display, notes);
                            ContentPack pack = packReader.Read(kind, mainFile, defaultId);
                            restored[key] = new Loaded(fingerprint, kind, mainFile, defaultId, display, packReader.IdLine, pack);
                            packs.Add(pack);
                        }
                        catch (Exception exception) when (exception is PackReadException || PackFiles.IsReadError(exception)) { }
                    }
                }
            }
            catch (Exception exception) when (PackFiles.IsReadError(exception)) { }
            previous = restored;
            Current = CreateSnapshot(packs, null, out _);
        }

        static string RestoreLegacyDisplay(string display, string key, string mainFile, PackKind kind)
        {
            int archive = display.IndexOf(".zip!/", StringComparison.OrdinalIgnoreCase);
            if (archive >= 0) return display.Substring(display.LastIndexOf('/', archive) + 1);

            if (kind == PackKind.Equipment && PackFiles.NameComparer.Equals(Path.GetFileName(key), mainFile) &&
                !display.EndsWith("/" + key, StringComparison.OrdinalIgnoreCase))
                return key.Substring(0, key.LastIndexOf('/'));

            return display.EndsWith("!", StringComparison.Ordinal) ? key + "!" : key;
        }

        static string RootLabel(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "包根目录";
            string normalized = path.Replace('\\', '/').TrimEnd('/');
            string name = normalized.Substring(normalized.LastIndexOf('/') + 1);
            return name.Length == 0 || name.Contains(":") ? "包根目录" : name;
        }

        PackSnapshot CreateSnapshot(IEnumerable<ContentPack> source, List<PackDiagnostic> diagnostics, out int rejectedEquipment)
        {
            var packs = source.ToArray();
            var heroes = packs.OfType<HeroPack>().ToArray();
            var equipment = packs.OfType<EquipmentPack>().ToList();
            var externalEquipmentIds = new HashSet<string>(equipment.Select(pack => pack.Id), PackFiles.NameComparer);
            equipment.AddRange(builtInEquipment.Where(pack => !externalEquipmentIds.Contains(pack.Id)));
            var shop = ShopCatalog.Build(equipment.Select(pack => pack.ShopItem).Concat(heroes.SelectMany(hero => hero.OwnedShopItems)),
                diagnostics, out rejectedEquipment);
            // 同 ID 的外部地图盖过内置地图，和装备、模式一致；留在内置地图原来的位置，默认选中的地图不变。
            var externalMaps = packs.OfType<MapPack>().ToArray();
            var builtInIds = new HashSet<string>(builtInMaps.Select(map => map.Id), PackFiles.NameComparer);
            var maps = builtInMaps.Select(map => externalMaps.FirstOrDefault(item => PackFiles.NameComparer.Equals(item.Id, map.Id)) ?? map)
                .Concat(externalMaps.Where(map => !builtInIds.Contains(map.Id))).ToArray();
            var modes = packs.OfType<ModePack>().ToList();
            var selectedModeIds = new HashSet<string>(modes.Select(mode => mode.Id), PackFiles.NameComparer);
            modes.AddRange(bundledModes.Where(mode => !selectedModeIds.Contains(mode.Id)));
            return new PackSnapshot(Array.AsReadOnly(heroes), Array.AsReadOnly(maps),
                Array.AsReadOnly(equipment.Where(pack => shop.Find(pack.Id, null) != null).ToArray()),
                packs.OfType<LayoutPack>().FirstOrDefault(), shop, modes.AsReadOnly());
        }

        static List<Source> Discover(string root, string logicalPrefix, PackKind? only = null)
        {
            var sources = new List<Source>();
            AddDirectory(PackKind.Hero, "chars", "hero.cns");
            AddDirectory(PackKind.Map, "map", "map.cns");
            AddDirectory(PackKind.Equipment, "Equipment", "equip.cns");
            AddDirectory(PackKind.Mode, "modes", "mode.cns");

            string ui = only == null || only == PackKind.Layout ? PackFiles.Find(root, "ui") : null;
            if (ui != null) sources.Add(new Source(PackKind.Layout, "ui", ui,
                logicalPrefix + Path.GetFileName(ui), "layout.cns", "layout"));
            return sources;

            void AddDirectory(PackKind kind, string directory, string mainFile)
            {
                if (only.HasValue && only != kind) return;
                string group = PackFiles.Find(root, directory);
                if (group == null) return;
                string groupName = Path.GetFileName(group);
                var members = PackFiles.Entries(group);
                var collisions = new HashSet<string>(members.GroupBy(Path.GetFileName, PackFiles.NameComparer)
                    .Where(names => names.Count() > 1).Select(names => names.Key), PackFiles.NameComparer);

                foreach (string path in members)
                {
                    string name = Path.GetFileName(path);
                    bool isDirectory = (File.GetAttributes(path) & FileAttributes.Directory) != 0;
                    bool zip = !isDirectory && kind == PackKind.Hero && PackFiles.NameComparer.Equals(Path.GetExtension(path), ".zip");
                    bool file = !isDirectory && kind == PackKind.Equipment && PackFiles.NameComparer.Equals(Path.GetExtension(path), ".cns");
                    if (!isDirectory && !zip && !file) continue;
                    string relative = groupName + "/" + name;
                    sources.Add(new Source(kind, relative, path, logicalPrefix + relative + (zip ? "!" : ""),
                        file ? name : mainFile, zip || file ? Path.GetFileNameWithoutExtension(name) : name,
                        zip, file, collisions.Contains(name)));
                }
            }
        }

        static bool ContainsPackDirectories(string path) =>
            PackFiles.Find(path, "chars") != null || PackFiles.Find(path, "Equipment") != null ||
            PackFiles.Find(path, "ui") != null || PackFiles.Find(path, "map") != null || PackFiles.Find(path, "modes") != null;

        void RemoveTemporary(string temporary)
        {
            string resolved = Path.GetFullPath(temporary);
            string cachePrefix = cacheRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!resolved.StartsWith(cachePrefix, StringComparison.Ordinal) || !Directory.Exists(resolved)) return;
            try { Directory.Delete(resolved, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

    }
}
