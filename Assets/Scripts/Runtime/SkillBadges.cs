using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class SkillBadges : IDisposable
    {
        static readonly string[] Keys = { "Q", "W", "E", "R" };

        sealed class Badge
        {
            internal RectTransform Root;
            internal RawImage Art;
            internal Text Fallback, Key, Caption, Seconds;
            internal Image Cooldown;
            internal string Path;
        }

        readonly RectTransform root;
        readonly Dictionary<string, Task<Texture2D>> textures = new Dictionary<string, Task<Texture2D>>(PackFiles.NameComparer);
        readonly Badge passive, attack;
        readonly Badge[] skills;
        readonly float diameter;
        bool disposed;

        internal SkillBadges(RectTransform root, float diameter, bool includeSkills)
        {
            this.root = root;
            this.diameter = diameter;
            StarTheme.PanelImage(root, StarTheme.Panel, 13);
            passive = Create("Passive", "被", false);
            attack = Create("Basic attack", "普", false);
            skills = includeSkills ? Array.ConvertAll(Keys, key => Create(key, key, true)) : Array.Empty<Badge>();
            root.gameObject.SetActive(includeSkills);
        }

        internal static bool HasDetails(BattleState state) => state != null &&
            (!string.IsNullOrWhiteSpace(state.IconPath) || !string.IsNullOrWhiteSpace(state.DisplayName) ||
                !string.IsNullOrWhiteSpace(state.Description));

        internal static bool HasDetails(BattleSkill skill) => skill != null &&
            (!string.IsNullOrWhiteSpace(skill.IconPath) || !string.IsNullOrWhiteSpace(skill.DisplayName) ||
                !string.IsNullOrWhiteSpace(skill.Description));

        internal void Refresh(BattleActor actor)
        {
            BattleState passiveState = actor.Passive?.State;
            BattleSkill basic = actor.Attack;
            bool hasPassive = HasDetails(passiveState), hasAttack = HasDetails(basic);
            passive.Root.gameObject.SetActive(hasPassive);
            attack.Root.gameObject.SetActive(hasAttack);
            int visible = skills.Length + (hasPassive ? 1 : 0) + (hasAttack ? 1 : 0);
            root.gameObject.SetActive(visible > 0);
            if (visible == 0) return;

            float width = diameter + 9;
            root.sizeDelta = new Vector2(visible * width + 8, diameter + 24);
            float x = (1 - visible) * width * .5f;
            if (hasPassive) Place(passive, passiveState.IconPath, "被动");
            if (hasAttack) Place(attack, basic.IconPath, "普攻");
            for (int i = 0; i < skills.Length; i++)
            {
                string key = Keys[i];
                string binding = DesktopOptions.Label(GameplayBindings.Skill(i));
                skills[i].Fallback.text = binding;
                skills[i].Key.text = binding;
                int rank = actor.SkillRank(key);
                var skill = actor.Skill(key);
                float cost = skill?.CostAt(rank) ?? 0;
                Place(skills[i], skill?.IconPath, cost > 0 ? cost.ToString("0.##", CultureInfo.InvariantCulture) : "",
                    actor.Cooldown(key), actor.SkillCooldown(skill?.CooldownAt(rank) ?? 0));
            }

            void Place(Badge badge, string path, string caption, float remaining = 0, float period = 0)
            {
                badge.Root.anchoredPosition = new Vector2(x, 7);
                x += width;
                if (!PackFiles.NameComparer.Equals(badge.Path, path))
                {
                    badge.Path = path;
                    badge.Art.enabled = false;
                    badge.Art.texture = null;
                    if (!string.IsNullOrEmpty(path)) _ = ApplyArt(badge, path);
                }
                badge.Caption.text = caption;
                badge.Cooldown.enabled = remaining > 0;
                badge.Cooldown.fillAmount = Mathf.Clamp01(remaining / Mathf.Max(.001f, period));
                badge.Seconds.text = remaining >= 1 ? Mathf.CeilToInt(remaining).ToString(CultureInfo.InvariantCulture) :
                    remaining > 0 ? remaining.ToString("0.0", CultureInfo.InvariantCulture) : "";
                badge.Fallback.enabled = !badge.Art.enabled && remaining <= 0;
                if (badge.Key) badge.Key.enabled = !badge.Fallback.enabled;
            }
        }

        Badge Create(string name, string fallback, bool binding)
        {
            var tile = StarTheme.Node(root, "Skill badge " + name, .5f, .5f, .5f, .5f);
            tile.sizeDelta = new Vector2(diameter, diameter);
            var well = StarTheme.Node(tile, "Skill round mask", .105f, .105f, .895f, .895f);
            StarTheme.RoundMask(well);
            var back = StarTheme.Node(well, "Skill backing", 0, 0, 1, 1).gameObject.AddComponent<Image>();
            back.color = StarTheme.Space;
            back.raycastTarget = false;
            var art = StarTheme.Node(well, "Skill art", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            art.raycastTarget = art.enabled = false;
            var standIn = Text(well, "Skill fallback", fallback, binding ? 19 : 15, 0, 0, 1, 1, StarTheme.Title);
            var dark = StarTheme.Node(well, "Cooldown sweep", 0, 0, 1, 1).gameObject.AddComponent<Image>();
            dark.sprite = StarTheme.Disk;
            dark.type = Image.Type.Filled;
            dark.fillMethod = Image.FillMethod.Radial360;
            dark.fillOrigin = (int)Image.Origin360.Top;
            dark.color = new Color32(7, 10, 28, 212);
            dark.raycastTarget = dark.enabled = false;
            StarTheme.Image(StarTheme.Node(tile, "Skill ring", 0, 0, 1, 1), "skill_ring");
            var seconds = Text(tile, "Cooldown seconds", "", 17, 0, 0, 1, 1, StarTheme.Ink);
            var caption = Text(tile, "Skill badge caption", "", 12, -.15f, 1, 1.15f, 1.35f,
                binding ? StarTheme.Blue : StarTheme.Muted);
            return new Badge
            {
                Root = tile, Art = art, Fallback = standIn, Caption = caption, Cooldown = dark, Seconds = seconds,
                Key = binding ? Text(tile, "Skill key", fallback, 9, .28f, .65f, .72f, .94f, StarTheme.Title) : null
            };
        }

        static Text Text(RectTransform parent, string name, string value, int size, float left, float top, float right,
            float bottom, Color color)
        {
            var node = StarTheme.Node(parent, name, left, top, right, bottom);
            var text = node.gameObject.AddComponent<Text>();
            text.font = StarTheme.BodyFont;
            text.fontSize = size;
            text.text = value;
            text.color = color;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            node.gameObject.AddComponent<Outline>().effectColor = StarTheme.Space;
            return text;
        }

        async Task ApplyArt(Badge badge, string path)
        {
            if (!textures.TryGetValue(path, out var task)) textures[path] = task = StarHeroPreview.ReadImage(path);
            var texture = await task;
            if (disposed || !badge.Art || !texture || !PackFiles.NameComparer.Equals(badge.Path, path)) return;
            badge.Art.texture = texture;
            badge.Art.uvRect = StarHeroPreview.CenterCrop(texture, 1);
            badge.Art.enabled = true;
            badge.Fallback.enabled = false;
            if (badge.Key) badge.Key.enabled = true;
        }

        public void Dispose()
        {
            disposed = true;
            foreach (var task in textures.Values) _ = DestroyWhenLoaded(task);
            textures.Clear();
        }

        static async Task DestroyWhenLoaded(Task<Texture2D> task)
        {
            var texture = await task;
            if (texture) Object.Destroy(texture);
        }
    }
}
