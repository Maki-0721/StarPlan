using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    public enum PackSeverity { Info, Warning, Error }

    public sealed class PackDiagnostic
    {
        public PackSeverity Severity { get; }
        public string File { get; }
        public int Line { get; }
        public string Message { get; }

        public PackDiagnostic(PackSeverity severity, string file, int line, string message)
        {
            Severity = severity;
            File = file;
            Line = line;
            Message = message;
        }

        public override string ToString()
        {
            string label = Severity == PackSeverity.Error ? "错误" : Severity == PackSeverity.Warning ? "提示" : "信息";
            return Line > 0 ? $"[{label}] {File}:{Line} {Message}" : $"[{label}] {File} {Message}";
        }
    }

    public abstract class ContentPack
    {
        public string Id { get; }
        public string Name { get; }
        public int Format { get; }
        public string SourceFile { get; }
        public string PackageRoot { get; }

        protected ContentPack(string id, string name, int format, string sourceFile, string packageRoot)
        {
            Id = id;
            Name = name;
            Format = format;
            SourceFile = sourceFile;
            PackageRoot = packageRoot;
        }
    }

    public enum HeroMaterialMode { Painted, Lit, Toon }

    public sealed class HeroPack : ContentPack
    {
        public IReadOnlyList<string> Roles { get; }
        public float MoveSpeed { get; }
        public string ModelPath { get; }
        public string PortraitPath { get; }
        public string SplashPath { get; }
        public Vector2? SplashFocus { get; }
        public bool Primitive => ModelPath == null;
        public HeroMaterialMode Material { get; }
        public float ModelScale { get; }
        public float ModelYaw { get; }
        public float PortraitYaw { get; }
        public string WeaponNode { get; }
        public float ModelScaleFor(SkinPack skin) => skin?.ModelScale ?? ModelScale;
        public float ModelYawFor(SkinPack skin) => skin?.ModelYaw ?? ModelYaw;
        public float PortraitYawFor(SkinPack skin) => skin?.PortraitYaw ?? PortraitYaw;
        public string SplashFor(SkinPack skin) => skin == null ? SplashPath : skin.SplashPath;
        public Vector2? SplashFocusFor(SkinPack skin) => skin == null ? SplashFocus : skin.SplashFocus;
        public HeroMaterialMode MaterialFor(SkinPack skin) => skin?.Material ?? Material;
        public IReadOnlyDictionary<string, string> Animations { get; }
        public IReadOnlyList<string> HiddenModelNodes { get; }

        public IReadOnlyDictionary<string, string> Textures { get; }
        public IReadOnlyDictionary<string, string> Sounds { get; }
        public IReadOnlyDictionary<string, string> VfxColors { get; }
        public IReadOnlyList<SkinPack> Skins { get; }
        public BattleBook Battle { get; }
        public HeroAiProfile Ai { get; private set; } = HeroAiProfile.Default;
        public IReadOnlyList<string> RecommendedItemIds { get; private set; } = Array.Empty<string>();
        internal IReadOnlyList<ShopItem> OwnedShopItems { get; private set; } = Array.Empty<ShopItem>();

        internal void ReadShopData(IReadOnlyList<string> recommendations, IReadOnlyList<ShopItem> items)
        {
            RecommendedItemIds = recommendations;
            OwnedShopItems = items;
        }

        internal void ReadAiProfile(HeroAiProfile profile) => Ai = profile;

        internal HeroPack(string id, string name, int format, string file, string packageRoot, IReadOnlyList<string> roles, float moveSpeed,
            string modelPath, string portraitPath, IReadOnlyDictionary<string, string> animations,
            IReadOnlyDictionary<string, string> textures, IReadOnlyDictionary<string, string> sounds,
            IReadOnlyDictionary<string, string> vfxColors, IReadOnlyList<SkinPack> skins, BattleBook battle,
            IReadOnlyList<string> hiddenModelNodes, HeroMaterialMode? material = null, float modelScale = 1,
            string weaponNode = null, float modelYaw = 0, float portraitYaw = 0, string splashPath = null, Vector2? splashFocus = null)
            : base(id, name, format, file, packageRoot)
        {
            Roles = roles;
            MoveSpeed = moveSpeed;
            ModelPath = modelPath;
            Material = material ?? (modelPath == null ? HeroMaterialMode.Lit : HeroMaterialMode.Painted);
            ModelScale = modelScale;
            WeaponNode = weaponNode;
            ModelYaw = modelYaw;
            PortraitYaw = portraitYaw;
            PortraitPath = portraitPath;
            SplashPath = splashPath;
            SplashFocus = splashFocus;
            Animations = animations;
            HiddenModelNodes = hiddenModelNodes;
            Textures = textures;
            Sounds = sounds;
            VfxColors = vfxColors;
            Skins = skins;
            Battle = battle;
        }
    }

    public enum MapLightPreset { Day, Night }

    public sealed class MapPack : ContentPack
    {
        public Vector3 TeamASpawn { get; }
        public Vector3 TeamBSpawn { get; }
        public Vector3 TeamACrystal { get; }
        public Vector3 TeamBCrystal { get; }
        public Vector3 CameraMin { get; }
        public Vector3 CameraMax { get; }
        public float CrystalHealth { get; }
        public float ShopRadius { get; }
        public string PreviewPath { get; }
        public MapLightPreset LightPreset { get; }
        public float CameraYaw { get; }
        public float UnitScale { get; }
        public string MusicPath { get; }
        public string SkyboxPath { get; }
        public string FlowNode { get; }
        public float FlowSpeed { get; }
        public string ScenePath { get; }
        public string CollisionPath { get; }
        public bool Primitive => ScenePath == null && CollisionPath == null;
        public IReadOnlyList<MapBox> Boxes { get; }
        public MatchMapData Match { get; }
        public IReadOnlyList<string> Tags { get; }

        internal MapPack(string id, string name, int format, string file, string packageRoot, Vector3 teamASpawn, Vector3 teamBSpawn,
            Vector3 teamACrystal, Vector3 teamBCrystal, Vector3 cameraMin, Vector3 cameraMax, float crystalHealth,
            float shopRadius, string scenePath, string collisionPath, IReadOnlyList<MapBox> boxes, string previewPath,
            MapLightPreset lightPreset, MatchMapData match, IReadOnlyList<string> tags,
            string skyboxPath = null, string flowNode = null, float flowSpeed = 0, float cameraYaw = 0, float unitScale = 1f, string musicPath = null)
            : base(id, name, format, file, packageRoot)
        {
            TeamASpawn = teamASpawn;
            TeamBSpawn = teamBSpawn;
            TeamACrystal = teamACrystal;
            TeamBCrystal = teamBCrystal;
            CameraMin = cameraMin;
            CameraMax = cameraMax;
            CrystalHealth = crystalHealth;
            ShopRadius = shopRadius;
            PreviewPath = previewPath;
            LightPreset = lightPreset;
            CameraYaw = cameraYaw;
            UnitScale = unitScale;
            SkyboxPath = skyboxPath;
            MusicPath = musicPath;
            FlowNode = flowNode;
            FlowSpeed = flowSpeed;
            ScenePath = scenePath;
            CollisionPath = collisionPath;
            Boxes = boxes;
            Match = match;
            Tags = tags;
        }
    }

    public readonly struct MapBox
    {
        public Vector3 Center { get; }
        public Vector3 Size { get; }
        public bool Walkable { get; }

        internal MapBox(Vector3 center, Vector3 size, bool walkable)
        {
            Center = center;
            Size = size;
            Walkable = walkable;
        }
    }

    public sealed class EquipmentPack : ContentPack
    {
        public string ConfigPath { get; }
        internal ShopItem ShopItem { get; }

        internal EquipmentPack(string id, string name, int format, string file, string packageRoot, string configPath,
            ShopItem shopItem) : base(id, name, format, file, packageRoot)
        {
            ConfigPath = configPath;
            ShopItem = shopItem;
        }
    }

    public sealed class LayoutPack : ContentPack
    {
        readonly LayoutData data;
        public string ConfigPath { get; }

        internal LayoutPack(string id, string name, int format, string file, string packageRoot, string configPath, LayoutData data)
            : base(id, name, format, file, packageRoot)
        {
            ConfigPath = configPath;
            this.data = data;
        }

        public LobbyLayoutElement Element(string name, bool desktop) => data.Element(name, desktop);
    }

    public sealed class PackSnapshot
    {
        public IReadOnlyList<HeroPack> Heroes { get; }
        public IReadOnlyList<MapPack> Maps { get; }
        public IReadOnlyList<ModePack> Modes { get; }
        public IReadOnlyList<EquipmentPack> Equipment { get; }
        public LayoutPack Layout { get; }
        public ShopCatalog Shop { get; }

        internal PackSnapshot(IReadOnlyList<HeroPack> heroes, IReadOnlyList<MapPack> maps,
            IReadOnlyList<EquipmentPack> equipment, LayoutPack layout, ShopCatalog shop, IReadOnlyList<ModePack> modes)
        {
            Heroes = heroes;
            Maps = maps;
            Modes = modes;
            Equipment = equipment;
            Layout = layout;
            Shop = shop;
        }

        internal static PackSnapshot Empty { get; } =
            new PackSnapshot(Array.Empty<HeroPack>(), Array.Empty<MapPack>(), Array.Empty<EquipmentPack>(), null,
                ShopCatalog.Empty, Array.Empty<ModePack>());
    }

    public sealed class PackRefreshResult
    {
        public PackSnapshot Snapshot { get; }
        public IReadOnlyList<PackDiagnostic> Diagnostics { get; }
        public bool SourceAvailable { get; }
        public int Added { get; }
        public int Updated { get; }
        public int Removed { get; }
        public int Failed { get; }
        internal bool ImportedMap { get; }

        internal PackRefreshResult(PackSnapshot snapshot, IReadOnlyList<PackDiagnostic> diagnostics, bool sourceAvailable,
            int added, int updated, int removed, int failed, bool importedMap = false)
        {
            Snapshot = snapshot;
            Diagnostics = diagnostics;
            SourceAvailable = sourceAvailable;
            Added = added;
            Updated = updated;
            Removed = removed;
            Failed = failed;
            ImportedMap = importedMap;
        }
    }
}
