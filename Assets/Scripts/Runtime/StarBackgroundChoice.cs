using System;
using System.IO;
using System.Linq;

namespace StarPlan
{
    internal sealed class StarBackgroundChoice
    {
        internal static readonly StarBackgroundChoice Default = new StarBackgroundChoice(null, null);

        internal string HeroId { get; }
        internal string SkinId { get; }

        StarBackgroundChoice(string hero, string skin)
        {
            HeroId = hero;
            SkinId = skin;
        }

        internal static StarBackgroundChoice Load(string path)
        {
            if (!File.Exists(path)) return Default;
            try
            {
                string[] lines = File.ReadAllLines(path);
                return lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]) ? Default :
                    new StarBackgroundChoice(lines[0], lines.Length > 1 && lines[1].Length > 0 ? lines[1] : null);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return Default;
            }
        }

        internal static StarBackgroundChoice From(HeroPack hero, SkinPack skin) =>
            hero == null ? Default : new StarBackgroundChoice(hero.Id, skin?.Id);

        internal static StarBackgroundChoice Save(string path, HeroPack hero, SkinPack skin)
        {
            var choice = From(hero, skin);
            path = Path.GetFullPath(path);
            string folder = Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            string temporary = Path.Combine(folder, ".background-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.WriteAllLines(temporary, new[] { choice.HeroId ?? "", choice.SkinId ?? "" });
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            return choice;
        }

        internal bool TryResolve(PackSnapshot snapshot, out HeroPack hero, out SkinPack skin)
        {
            hero = snapshot?.Heroes.FirstOrDefault(item => PackFiles.NameComparer.Equals(item.Id, HeroId));
            skin = hero?.Skins.FirstOrDefault(item => PackFiles.NameComparer.Equals(item.Id, SkinId));
            if (hero != null && (SkinId == null || skin != null)) return true;
            hero = null;
            return false;
        }
    }
}
