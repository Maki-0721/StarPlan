using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    public sealed class SkinPack : ContentPack
    {
        public bool Cube { get; }
        public string ModelPath { get; }
        public HeroMaterialMode? Material { get; }
        public float? ModelScale { get; }
        public float? ModelYaw { get; }
        public float? PortraitYaw { get; }
        public string WeaponNode { get; }
        public string PortraitPath { get; }
        public string SplashPath { get; }
        public Vector2? SplashFocus { get; }
        public IReadOnlyDictionary<string, string> Animations { get; }
        public IReadOnlyList<string> HiddenModelNodes { get; }
        public IReadOnlyDictionary<string, string> Textures { get; }
        public IReadOnlyDictionary<string, string> Sounds { get; }
        public IReadOnlyDictionary<string, string> VfxColors { get; }

        internal SkinPack(string id, string name, int format, string file, string packageRoot, bool cube,
            string modelPath, string portraitPath, IReadOnlyDictionary<string, string> animations,
            IReadOnlyDictionary<string, string> textures, IReadOnlyDictionary<string, string> sounds,
            IReadOnlyDictionary<string, string> vfxColors, IReadOnlyList<string> hiddenModelNodes, HeroMaterialMode? material = null,
            float? modelScale = null, string weaponNode = null, float? modelYaw = null, float? portraitYaw = null,
            string splashPath = null, Vector2? splashFocus = null)
            : base(id, name, format, file, packageRoot)
        {
            Cube = cube;
            ModelPath = modelPath;
            Material = material;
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
        }
    }
}

