using System;
using System.IO;
using System.Linq;

namespace StarPlan
{
    internal sealed class StarBackgroundChoice
    {
        static readonly StarBackgroundChoice Automatic = new StarBackgroundChoice(null, null, true);
        static readonly StarBackgroundChoice Nebula = new StarBackgroundChoice(null, null);

        internal string HeroId { get; }
        internal string SkinId { get; }
        internal bool UseSplash { get; }
        readonly bool automatic;

        StarBackgroundChoice(string hero, string skin, bool automatic = false, bool useSplash = false)
        {
            HeroId = hero;
            SkinId = skin;
            this.automatic = automatic;
            UseSplash = automatic || useSplash;
        }

        internal static StarBackgroundChoice Load(string path)
        {
            if (!File.Exists(path)) return Automatic;
            try
            {
                string[] lines = File.ReadAllLines(path);
                if (lines.Length == 0) return Automatic;
                string hero = lines[0].Trim();
                string skin = lines.Length > 1 ? lines[1].Trim() : "";
                string style = lines.Length > 2 ? lines[2].Trim() : "";
                if (hero.Length == 0) return skin.Length == 0 && style.Length == 0 ? Nebula : Automatic;
                bool useSplash = string.Equals(style, "splash", StringComparison.OrdinalIgnoreCase);
                return style.Length == 0 || useSplash
                    ? new StarBackgroundChoice(hero, skin.Length == 0 ? null : skin, useSplash: useSplash)
                    : Automatic;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return Automatic;
            }
        }

        internal static StarBackgroundChoice From(HeroPack hero, SkinPack skin, bool useSplash = false) =>
            hero == null ? Nebula : new StarBackgroundChoice(hero.Id, skin?.Id, useSplash: useSplash);

        internal static StarBackgroundChoice Save(string path, HeroPack hero, SkinPack skin, bool useSplash = false)
        {
            var choice = From(hero, skin, useSplash);
            path = Path.GetFullPath(path);
            string folder = Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            string temporary = Path.Combine(folder, ".background-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.WriteAllLines(temporary, new[] { choice.HeroId ?? "", choice.SkinId ?? "", choice.UseSplash ? "splash" : "" });
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            return choice;
        }

        internal bool UsesSplashFor(HeroPack hero, SkinPack skin) =>
            UseSplash && (!automatic || hero?.SplashFor(skin) != null);

        internal bool TryResolve(PackSnapshot snapshot, out HeroPack hero, out SkinPack skin)
        {
            if (automatic)
            {
                hero = snapshot?.Heroes.FirstOrDefault(item => item.SplashPath != null);
                skin = null;
                if (hero != null) return true;
                hero = snapshot?.Heroes.FirstOrDefault(item => item.Skins.Any(variant => variant.SplashPath != null));
                if (hero != null)
                {
                    skin = hero.Skins.First(variant => variant.SplashPath != null);
                    return true;
                }
                hero = snapshot?.Heroes.FirstOrDefault(item => item.ModelPath != null);
                if (hero != null) return true;
                hero = snapshot?.Heroes.FirstOrDefault(item => item.Skins.Any(variant => !variant.Cube && variant.ModelPath != null));
                skin = hero?.Skins.First(variant => !variant.Cube && variant.ModelPath != null);
                if (hero != null) return true;
                hero = snapshot?.Heroes.FirstOrDefault();
                return hero != null;
            }
            hero = snapshot?.Heroes.FirstOrDefault(item => PackFiles.NameComparer.Equals(item.Id, HeroId));
            skin = hero?.Skins.FirstOrDefault(item => PackFiles.NameComparer.Equals(item.Id, SkinId));
            if (hero != null && (SkinId == null || skin != null)) return true;
            hero = null;
            return false;
        }
    }
}
