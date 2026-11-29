using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed partial class MatchView : IDisposable
    {
        static readonly Color Background = StarTheme.Space;
        static readonly Color Panel = StarTheme.Panel;
        static readonly Color Edge = new Color32(33, 38, 79, 181);
        static readonly Color Primary = StarTheme.Blue;
        static readonly Color Gold = StarTheme.Gold;
        static readonly Color TextColor = StarTheme.Ink;
        static readonly Color TitleColor = StarTheme.Title;
        static readonly Color Muted = StarTheme.Muted;
        static readonly Color Enemy = StarTheme.Red;
        static readonly Color Overlay = new Color32(7, 10, 28, 187);
        static readonly Color Health = new Color32(61, 191, 126, 255);
        static readonly Color HealthLight = new Color32(159, 240, 196, 255);
        static readonly Color Mana = new Color32(111, 170, 254, 255);
        const int FeedRows = 4;
        const float FeedSeconds = 5f;
        const float AnnouncementSeconds = 2.5f;
        static readonly int DoubleKillTicks = Mathf.RoundToInt(5 / BattleSession.TickSeconds);
        static readonly string[] SkillSlots = { "Q", "W", "E", "R" };
        static readonly string[] Difficulties = { "简单", "普通", "困难" };

        sealed class Slot
        {
            internal RawImage Art;
            internal Text Name, Time, Cost, Shortcut;
            internal Image Shade, Glow, Frame;
            internal MatchEmptyItemFrame Empty;
            internal string Icon;
        }

        sealed class KillNotice
        {
            internal BattleActor Killer, Victim;
            internal float Expires;
        }

        readonly Canvas canvas;
        readonly RectTransform root, draft, loading, hud, score, scoreRows, escape, confirmation, manaBar, feed;
        readonly RectTransform countdown, announcement, escapeMenu, settingsRoot;
        readonly StarSettingsView settingsView;
        readonly Text loadText, allies, enemies, clock, identity, level, healthText, manaText, goldText, status;
        readonly Text countdownText, announcementTitle, announcementDetail;
        readonly MatchCountdownMotion countdownMotion;
        readonly Image loadFill, healthFill, shieldFill, manaFill;
        readonly RawImage minimap;
        readonly HeroPortraits portraits;
        readonly HeroPortraitBadge portrait;
        readonly MatchStatsPanel stats;
        readonly CombatTooltip combatTooltip;
        readonly MatchMapMarkers markers;
        readonly MatchMapPointer mapInput;
        readonly MatchMapViewport mapViewport;
        readonly Slot[] skills = new Slot[4], items = new Slot[6];
        readonly SkillBadges auxiliarySkills;
        readonly Button[] upgrades = new Button[4];
        readonly Font font;
        readonly Sprite healthGradient;
        readonly Shader minimapShader;
        Material minimapMaterial;
        readonly List<KillNotice> notices = new List<KillNotice>(FeedRows);
        readonly Queue<(string Title, string Detail, int Team)> announcements = new Queue<(string, string, int)>();
        readonly Dictionary<BattleActor, (long Tick, int Count)> killStreaks = new Dictionary<BattleActor, (long, int)>();
        readonly Dictionary<string, Task<Texture2D>> textures = new Dictionary<string, Task<Texture2D>>(StringComparer.Ordinal);
        Camera mapCamera;
        RenderTexture mapTarget;
        MatchVisionPresentation fog;
        MatchSession match;
        float refreshTime;
        float scoreTime;
        float announcementUntil;
        int countdownValue = -1;
        long lastEventTick = -1;
        bool firstBlood, disposed;

        internal RectTransform Marks { get; }
        internal RectTransform ShopRoot { get; }
        internal bool EscapeOpen => escape.gameObject.activeSelf;
        internal bool ScoreOpen => score.gameObject.activeSelf;
        internal bool IsDraft => draft.gameObject.activeSelf;
        internal bool IsResult { get; private set; }

        internal MatchView(Transform parent, Font font, Action closeMenu, Action surrender, Action<string> levelSkill,
            HeroPortraits portraits, Action<DesktopSettings> saveSettings)
        {
            this.font = StarTheme.BodyFont ?? font;
            this.portraits = portraits;
            healthGradient = Gradient(Health, HealthLight);
            var stage = new GameObject("Match UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            stage.transform.SetParent(parent, false);
            canvas = stage.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = stage.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            root = stage.GetComponent<RectTransform>();

            draft = Rect(root, "Team seats", 0, 0, 1, 1, Background);
            loading = Rect(root, "Loading match", 0, 0, 1, 1, Background);
            StarTheme.PaintBackground(loading);
            loadingRoster = Rect(loading, "Loading rosters", 0, 0, 1, 1);
            var loadPanel = Box(loading, "Loading panel", .268f, .40f, .732f, .64f);
            loadText = Label(loadPanel, "", 38, .05f, .45f, .95f, .88f, TextAnchor.MiddleCenter, title: true);
            var loadingBar = Rect(loadPanel, "Loading progress", .11f, .28f, .89f, .39f);
            StarTheme.PanelImage(loadingBar, Background, 9);
            loadFill = Rect(loadingBar, "Loading fill", 0, 0, 1, 1, Gold).GetComponent<Image>();
            loadFill.sprite = StarTheme.GoldGradient(9);
            loadFill.type = Image.Type.Sliced;
            loadFill.color = Color.white;

            Marks = Rect(root, "Match readouts", 0, 0, 1, 1);
            hud = Rect(root, "Match HUD", 0, 0, 1, 1);
            stats = new MatchStatsPanel(hud, this.font);
            combatTooltip = CombatTooltip.Create(hud, this.font);
            var top = Fixed(hud, "Match score", .5f, 1, 298, 68, 0, -54);
            StarTheme.PanelImage(top, radius: 34);
            allies = Label(top, "", 31, .02f, .18f, .38f, .88f, TextAnchor.MiddleCenter, Primary, title: true);
            enemies = Label(top, "", 31, .62f, .18f, .98f, .88f, TextAnchor.MiddleCenter, Enemy, title: true);
            StarTheme.Star(Fixed(top, "Score star", .5f, .68f, 32, 32));
            clock = Label(top, "", 17, .37f, .09f, .63f, .43f, TextAnchor.MiddleCenter, Muted);
            feed = Rect(hud, "Kill feed", 1, 1, 1, 1);

            announcement = Fixed(hud, "Match announcement", .5f, 1, 454, 90, 0, -148);
            StarTheme.PanelImage(announcement, radius: 28);
            StarTheme.Star(Fixed(announcement, "Announcement star", .095f, .5f, 28, 28));
            StarTheme.Star(Fixed(announcement, "Announcement star", .905f, .5f, 28, 28));
            announcementTitle = Label(announcement, "", 35, .15f, .44f, .85f, .94f, TextAnchor.MiddleCenter, title: true);
            announcementDetail = Label(announcement, "", 17, .16f, .095f, .84f, .42f, TextAnchor.MiddleCenter, Muted);

            countdown = Fixed(hud, "Match countdown", .5f, .5f, 460, 265);
            StarTheme.Image(Fixed(countdown, "Star light", .5f, .5f, 288, 288), "star_gold",
                new Color(1f, .71f, .22f, .26f));
            StarTheme.Star(Fixed(countdown, "Left sparkle", .5f, .5f, 36, 36, -109, 47));
            StarTheme.Star(Fixed(countdown, "Right sparkle", .5f, .5f, 25, 25, 115, -41));
            countdownText = Label(countdown, "", 176, 0, 0, 1, 1, TextAnchor.MiddleCenter,
                new Color32(255, 220, 125, 255), title: true);
            var glow = countdownText.gameObject.AddComponent<Outline>();
            glow.effectColor = new Color(1f, .56f, .09f, .52f);
            glow.effectDistance = new Vector2(4, 4);
            var edge = countdownText.gameObject.AddComponent<Outline>();
            edge.effectColor = new Color(.24f, .09f, .03f, .91f);
            edge.effectDistance = new Vector2(1.5f, 1.5f);
            countdownMotion = countdown.gameObject.AddComponent<MatchCountdownMotion>();

            var deck = Box(hud, "Skills and equipment", .241f, .028f, .779f, .153f);
            auxiliarySkills = new SkillBadges(Fixed(deck, "Passive and basic attack", .214f, 1.28f, 0, 0), 41, false);
            var portraitPanel = Fixed(deck, "Player portrait", .011f, .84f, 110, 110);
            portrait = new HeroPortraitBadge(portraitPanel, 40);
            var statusHit = Rect(portraitPanel, "查看属性", 0, 0, 1, 1, Color.clear);
            statusHit.GetComponent<Image>().raycastTarget = true;
            AttachButton(statusHit, ToggleStats);
            var badge = Fixed(portraitPanel, "Level badge", .90f, .12f, 50, 50);
            var badgeDisk = Rect(badge, "Level backing", .17f, .17f, .83f, .83f, Background).GetComponent<Image>();
            badgeDisk.sprite = StarTheme.Disk;
            StarTheme.Image(Rect(badge, "Level star", 0, 0, 1, 1), "level_badge");
            level = Label(badge, "", 20, .16f, .16f, .84f, .87f, TextAnchor.MiddleCenter, title: true);
            identity = Label(deck, "", 24, .087f, .745f, .301f, .97f, TextAnchor.MiddleLeft, title: true);
            var healthBar = Rect(deck, "Health", .087f, .50f, .303f, .722f);
            healthFill = Bar(healthBar, Health, out shieldFill, out healthText, healthGradient);
            manaBar = Rect(deck, "Mana", .087f, .256f, .303f, .469f);
            manaFill = Bar(manaBar, Mana, out _, out manaText);
            StarTheme.Image(Fixed(deck, "Coin star", .018f, .15f, 25, 25), "coin_star");
            goldText = Label(deck, "", 19, .034f, .022f, .15f, .275f, TextAnchor.MiddleLeft, Gold);
            status = Label(deck, "", 17, .158f, .022f, .305f, .275f, TextAnchor.MiddleRight, Muted);

            for (int i = 0; i < skills.Length; i++)
            {
                string key = SkillSlots[i];
                var binding = GameplayBindings.Skill(i);
                float x = .361f + i * .077f;
                float diameter = i == 3 ? 80 : 68;
                var skill = Fixed(deck, key + " slot", x, .513f, diameter, diameter);
                skills[i] = MakeSlot(skill, key, true);
                combatTooltip.Bind(skill, () =>
                {
                    var actor = match?.Player.Actor;
                    return actor == null ? null : CombatDescriptions.Skill(actor.SkillBook(key),
                        actor.Skill(key), DesktopOptions.Label(binding), actor.SkillRank(key), actor);
                });
                skills[i].Cost = Label(deck, "", 16, x - .027f, .014f, x + .027f, .184f, TextAnchor.MiddleCenter, Primary);
                skills[i].Cost.name = "Mana cost " + key;
                var upgrade = Fixed(deck, "Upgrade " + key, x, .923f, 28, 26);
                upgrades[i] = PaintButton(upgrade, "+", () => levelSkill(key), Gold, Background, 18, 9);
            }
            for (int i = 0; i < items.Length; i++)
            {
                string key = (i + 1).ToString();
                float x = .662f + i * .058f;
                var item = Fixed(deck, key + " slot", x, .52f, 49, 49);
                items[i] = MakeSlot(item, key, false);
                int slotIndex = i;
                var binding = GameplayBindings.Item(i);
                combatTooltip.Bind(item, () =>
                {
                    var player = match?.Player;
                    return player == null ? null : CombatDescriptions.Item(player.Inventory.Slots[slotIndex]?.Item,
                        DesktopOptions.Label(binding), player.Actor);
                });
                items[i].Shortcut = Label(deck, key, 14, x - .028f, .089f, x + .028f, .236f,
                    TextAnchor.MiddleCenter, Muted);
                items[i].Shortcut.resizeTextForBestFit = true;
                items[i].Shortcut.resizeTextMinSize = 8;
                items[i].Shortcut.resizeTextMaxSize = 14;
            }

            var mapFrame = Fixed(hud, "Minimap", 1, 0, 292, 292, -163, 161);
            var mapRect = Rect(mapFrame, "Minimap round mask", .075f, .075f, .925f, .925f);
            StarTheme.RoundMask(mapRect);
            minimap = Rect(mapRect, "Orthographic map portrait", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            minimapShader = Resources.Load<Shader>("Minimap/StarPlanMinimap");
            markers = Rect(mapRect, "Unit markers", 0, 0, 1, 1).gameObject.AddComponent<MatchMapMarkers>();
            markers.raycastTarget = false;
            mapInput = mapRect.gameObject.AddComponent<MatchMapPointer>();
            mapViewport = Rect(mapRect, "Camera viewport", 0, 0, 1, 1).gameObject.AddComponent<MatchMapViewport>();
            mapViewport.raycastTarget = false;
            StarTheme.Rotation(StarTheme.Image(Rect(mapFrame, "Minimap ring", 0, 0, 1, 1), "minimap_ring"), 105);

            score = Rect(root, "Scoreboard", 0, 0, 1, 1, Overlay);
            scoreRows = Box(score, "Scoreboard table", .105f, .073f, .895f, .928f);
            ShopRoot = Rect(root, "Match shop root", 0, 0, 1, 1);
            escape = Rect(root, "Match menu", 0, 0, 1, 1, Overlay);
            escapeMenu = Box(escape, "Escape panel", .371f, .272f, .629f, .728f);
            Label(escapeMenu, "对局菜单", 36, .05f, .755f, .95f, .94f, TextAnchor.MiddleCenter, title: true);
            Button(escapeMenu, "继续", .1f, .532f, .9f, .71f, closeMenu, Gold, Background, sound: null);
            Button(escapeMenu, "设置", .1f, .308f, .9f, .486f, OpenSettings, Edge, TextColor, sound: null);
            Button(escapeMenu, "投降", .1f, .084f, .9f, .262f, OpenConfirmation, Edge, Enemy, sound: null);
            confirmation = Rect(escape, "Confirm surrender", 0, 0, 1, 1, Overlay);
            var confirm = Box(confirmation, "Surrender confirmation", .347f, .35f, .653f, .65f);
            Label(confirm, "确认投降？本队将判负。", 30, .06f, .50f, .94f, .91f, TextAnchor.MiddleCenter, title: true);
            Button(confirm, "取消", .07f, .15f, .48f, .454f,
                () => UiSound.SetPanel(confirmation, false), Edge, TextColor, sound: null);
            Button(confirm, "确认投降", .52f, .15f, .93f, .454f, surrender, Gold, Background);
            settingsRoot = StarTheme.Node(escape, "Match settings", .194f, .136f, .806f, .878f);
            StarTheme.PanelImage(settingsRoot, new Color32(17, 19, 52, 250)).raycastTarget = true;
            settingsRoot.gameObject.AddComponent<StarModalSurface>();
            StarTheme.Corners(settingsRoot);
            settingsView = new StarSettingsView(settingsRoot, CloseSettings, saveSettings);
            Hide();
        }

        internal void ShowDraft(MapPack map, MatchDraft picks, MatchDifficulty difficulty, IReadOnlyList<string> eligible,
            Action<string> moveSeat, Action<MatchDifficulty> setDifficulty, Action enter, Action back, SkinPack playerSkin)
        {
            SetScreen(draft);
            Clear(draft);
            StarTheme.PaintBackground(draft);
            Label(draft, "选择席位", 48, .086f, .865f, .48f, .96f, TextAnchor.MiddleLeft, title: true);
            StarTheme.Constellation(Rect(draft, "Seat title stars", .206f, .884f, .298f, .942f));
            Label(draft, map.Name, 27, .52f, .872f, .914f, .955f, TextAnchor.MiddleRight, Muted);
            DrawSeats(picks.TeamA, .085f, "我方", Primary, eligible, moveSeat, playerSkin);
            DrawSeats(picks.TeamB, .515f, "敌方", Enemy, Array.Empty<string>(), moveSeat, null);
            Label(draft, picks.RepeatedHeroes ? "人物包不足，部分席位使用重复人物。" : "",
                19, .085f, .168f, .914f, .206f, TextAnchor.MiddleLeft, Muted);
            Label(draft, "人机难度", 23, .243f, .091f, .337f, .149f, TextAnchor.MiddleRight);
            for (int i = 0; i < 3; i++)
            {
                var option = (MatchDifficulty)i;
                float x = .353f + i * .091f;
                bool current = option == difficulty;
                Button(draft, Difficulties[i], x, .091f, x + .083f, .151f,
                    () => setDifficulty(option), current ? Gold : Panel, current ? Background : TextColor);
            }
            Button(draft, "回大厅", .085f, .067f, .205f, .15f, back, Panel, TextColor);
            Button(draft, "进入", .77f, .067f, .915f, .15f, enter, Gold, Background, 30, "ui_confirm");
        }

        void DrawSeats(IReadOnlyList<MatchSeatPick> picks, float x, string team, Color color,
            IReadOnlyList<string> eligible, Action<string> moveSeat, SkinPack playerSkin)
        {
            var panel = Box(draft, team, x, .211f, x + .400f, .849f);
            Label(panel, team, 28, .037f, .883f, .97f, .985f, TextAnchor.MiddleLeft, color, title: true);
            float step = .832f / Mathf.Max(1, picks.Count);
            for (int i = 0; i < picks.Count; i++)
            {
                var pick = picks[i];
                bool movable = !pick.IsPlayer && eligible.Contains(pick.Seat.Id, StringComparer.OrdinalIgnoreCase);
                float top = .866f - i * step;
                float bottom = top - Mathf.Min(step * .84f, .155f);
                var row = Rect(panel, pick.Seat.Id, .025f, bottom, .975f, top);
                StarTheme.PanelImage(row, pick.IsPlayer ? Gold : Edge, 8);
                if (movable) AttachButton(row, () => moveSeat(pick.Seat.Id), "ui_confirm");
                Color ink = pick.IsPlayer ? Background : TextColor;
                Label(row, SeatCaption(pick), 21, .02f, 0, .323f, 1, TextAnchor.MiddleLeft, ink);
                var image = StarTheme.Square(Rect(row, "Seat portrait", .345f, .075f, .428f, .925f));
                new HeroPortraitBadge(image, 23).Set(portraits, pick.Hero, pick.IsPlayer ? playerSkin : null);
                Label(row, pick.Hero.Name, 23, .45f, 0, .83f, 1, TextAnchor.MiddleLeft, ink);
                Label(row, pick.IsPlayer ? "玩家" : movable ? "可换" : "AI", 17, .82f, 0, .98f, 1,
                    TextAnchor.MiddleRight, pick.IsPlayer ? Background : movable ? Primary : Muted);
            }
        }

        static string SeatCaption(MatchSeatPick pick)
        {
            string lane = pick.Seat.Route?.ToLowerInvariant() switch
            {
                "top" => "上路", "mid" => "中路", "bottom" => "下路", "jungle" => "野区",
                _ => pick.Seat.Route ?? pick.Seat.Id
            };
            string role = pick.Role?.ToLowerInvariant() switch
            {
                "fighter" => "战士", "mage" => "法师", "marksman" => "射手", "tank" => "坦克",
                "assassin" => "刺客", "support" => "辅助", "jungle" => "打野", _ => pick.Role
            };
            return string.IsNullOrEmpty(role) ? lane : lane + " · " + role;
        }

        internal void Loading(string text, float percent)
        {
            SetScreen(loading);
            loadText.text = text;
            SetFill(loadFill, percent);
        }

        internal bool MinimapDragging => mapInput.Dragging;
        internal void TrackCamera(Camera gameCamera, TrainingWorld world)
        {
            mapViewport.Track(gameCamera, world);
            fog?.Track(gameCamera, world.CameraGroundY);
        }

        internal void StartBattle(MatchSession session, TrainingWorld world, Action<Vector2, bool> focus, Action<Vector2> move)
        {
            ReleaseMap();
            match = session;
            SetScreen(hud);
            Marks.gameObject.SetActive(true);
            notices.Clear();
            Clear(feed);
            killStreaks.Clear();
            lastEventTick = -1;
            firstBlood = false;
            foreach (var item in skills.Concat(items))
            {
                item.Icon = null;
                item.Art.enabled = false;
                item.Art.texture = null;
            }
            portrait.Set(portraits, session.Player.Hero, session.Player.Skin);
            refreshTime = 0;
            var projection = new MatchMapProjection(world.MinimapMin, world.MinimapMax, world.CameraMapMin,
                world.CameraMapMax, world.CameraRight, world.CameraUp);
            mapInput.Configure(projection, focus, move);
            markers.Configure(session, projection);
            mapViewport.Configure(projection);
            if (minimapShader && minimapShader.isSupported)
            {
                // The UI mask caches a material copy. Each match gets its own fog texture binding.
                minimapMaterial = new Material(minimapShader);
                minimapMaterial.SetColor("_Space", Background);
                minimapMaterial.SetColor("_Grid", Muted);
                minimap.material = minimapMaterial;
            }

            mapTarget = new RenderTexture(384, 384, 16, RenderTextureFormat.ARGB32)
            {
                name = "Cached terrain minimap",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var cameraObject = new GameObject("Minimap overhead camera", typeof(Camera));
            cameraObject.transform.SetParent(world.Root, false);
            mapCamera = cameraObject.GetComponent<Camera>();
            mapCamera.orthographic = true;
            mapCamera.cullingMask = TrainingWorld.TerrainMask;
            mapCamera.clearFlags = CameraClearFlags.SolidColor;
            mapCamera.backgroundColor = minimapMaterial ? Color.clear : Background;
            mapCamera.targetTexture = mapTarget;
            mapCamera.useOcclusionCulling = false;
            Vector2 origin = projection.Center * .01f;
            float halfSpan = projection.Diameter * .005f;
            Bounds bounds = world.CollisionBounds;
            float clearance = Mathf.Max(30f, halfSpan);
            cameraObject.transform.SetPositionAndRotation(new Vector3(origin.x, bounds.max.y + clearance, origin.y),
                Quaternion.LookRotation(Vector3.down, new Vector3(projection.Up.x, 0, projection.Up.y)));
            mapCamera.orthographicSize = halfSpan;
            mapCamera.aspect = 1;
            mapCamera.nearClipPlane = .1f;
            mapCamera.farClipPlane = bounds.size.y + 2 * clearance;
            mapCamera.enabled = false;
            mapCamera.Render();
            minimap.texture = mapTarget;
            fog = new MatchVisionPresentation(session, world, projection, minimapMaterial);
            minimap.SetMaterialDirty();
            Tick(true);
        }

        internal void CollectEvents()
        {
            if (match == null || lastEventTick == match.Battle.Tick) return;
            lastEventTick = match.Battle.Tick;
            if (match.Battle.DeathEvents.Count == 0) return;
            bool changed = false;
            int heroDeaths = 0;
            foreach (var death in match.Battle.DeathEvents)
            {
                var victim = death.Victim;
                if (victim.Kind == BattleUnitKind.Tower)
                {
                    announcements.Enqueue(("摧毁防御塔", TeamName(victim.Team) + " · " + victim.Name, 1 - victim.Team));
                    continue;
                }
                if (victim.Kind != BattleUnitKind.Hero) continue;
                BattleActor killer = death.Killer;
                while (killer?.Owner != null) killer = killer.Owner;
                if (match.Roster.Any(player => player.Actor == victim))
                {
                    heroDeaths |= 1 << victim.Team;
                    RecordHeroKill(death.Killer, victim.Team);
                }
                notices.Insert(0, new KillNotice
                {
                    Killer = killer,
                    Victim = victim,
                    Expires = Time.unscaledTime + FeedSeconds
                });
                if (notices.Count > FeedRows) notices.RemoveAt(FeedRows);
                changed = true;
            }
            for (int team = 0; team < 2; team++)
            {
                if ((heroDeaths & (1 << team)) != 0 && !match.Roster.Any(player => player.Team == team && player.Actor.Alive))
                    announcements.Enqueue(("团灭", TeamName(team) + "英雄全部阵亡", 1 - team));
            }
            if (changed) DrawFeed();
            AdvanceAnnouncement();
        }

        void RecordHeroKill(BattleActor source, int victimTeam)
        {
            while (source != null && !match.Roster.Any(player => player.Actor == source)) source = source.Owner;
            if (source == null || source.Team == victimTeam) return;
            if (!firstBlood)
            {
                firstBlood = true;
                announcements.Enqueue(("第一滴血", source.Name, source.Team));
            }
            int count = killStreaks.TryGetValue(source, out var streak) && lastEventTick - streak.Tick <= DoubleKillTicks
                ? streak.Count + 1 : 1;
            killStreaks[source] = (lastEventTick, count);
            if (count == 2) announcements.Enqueue(("双杀", source.Name, source.Team));
        }

        string TeamName(int team) => team == match.Player.Team ? "我方" : "敌方";

        void AdvanceAnnouncement()
        {
            float now = Time.unscaledTime;
            if (now < announcementUntil) return;
            if (announcements.Count == 0)
            {
                if (announcement.gameObject.activeSelf) announcement.gameObject.SetActive(false);
                return;
            }
            var next = announcements.Dequeue();
            announcementTitle.text = next.Title;
            announcementDetail.text = next.Detail;
            announcementDetail.color = next.Team == match.Player.Team ? Primary : Enemy;
            announcement.gameObject.SetActive(true);
            announcementUntil = now + AnnouncementSeconds;
            StarAudio.PlayUi("announcement");
        }

        internal void ShowCountdown(int value)
        {
            if (value == countdownValue) return;
            countdownValue = value;
            countdownText.fontSize = value == 0 ? 112 : 176;
            countdownText.text = value == 0 ? "开战" : value.ToString();
            countdown.SetAsLastSibling();
            countdown.gameObject.SetActive(true);
            countdownMotion.Play(value == 0 ? .65f : 1f);
            StarAudio.PlayUi(value == 0 ? "countdown_start" : "countdown");
        }

        internal void HideCountdown()
        {
            countdownValue = -1;
            countdown.gameObject.SetActive(false);
        }

        void DrawFeed()
        {
            Clear(feed);
            for (int i = 0; i < notices.Count; i++)
            {
                var notice = notices[i];
                var capsule = Fixed(feed, "Kill notice", 1, 1, 338, 43, -187, -52 - 50 * i);
                StarTheme.PanelImage(capsule, radius: 21);
                StarTheme.Star(Fixed(capsule, "Kill star", .5f, .5f, 26, 26));
                if (notice.Killer == null)
                {
                    Label(capsule, notice.Victim.Name, 19, .075f, 0, .426f, 1, TextAnchor.MiddleRight, NoticeColor(notice.Victim));
                    Label(capsule, "阵亡", 19, .574f, 0, .925f, 1, TextAnchor.MiddleLeft, Muted);
                }
                else
                {
                    Label(capsule, notice.Killer.Name, 19, .075f, 0, .426f, 1, TextAnchor.MiddleRight, NoticeColor(notice.Killer));
                    Label(capsule, notice.Victim.Name, 19, .574f, 0, .925f, 1, TextAnchor.MiddleLeft, NoticeColor(notice.Victim));
                }
            }
        }

        Color NoticeColor(BattleActor actor) => actor.Team < 0 ? Muted : actor.Team == match.Player.Team ? Primary : Enemy;

        internal void ToggleStats()
        {
            if (match != null && !IsResult) stats.Toggle(match.Player.Actor);
        }

        internal bool StatsOpen => stats.IsOpen;
        internal void HideStats() => stats.Hide();

        internal void Tick(bool immediate = false)
        {
            if (match == null) return;
            AdvanceAnnouncement();
            if (!immediate && Time.unscaledTime < refreshTime) return;
            refreshTime = Time.unscaledTime + .1f;
            var player = match.Player;
            var actor = player.Actor;
            stats.Refresh(actor);
            allies.text = match.Kills(player.Team).ToString();
            enemies.text = match.Kills(1 - player.Team).ToString();
            clock.text = MatchTime(match.TimeSeconds);
            identity.text = player.Hero.Name;
            level.text = player.Level.ToString();
            float maximumMana = actor.Stat("maxMana");
            healthText.text = $"{actor.Health:0} / {actor.MaxHealth:0}";
            float total = Mathf.Max(1f, actor.MaxHealth);
            float health = Mathf.Clamp01(actor.Health / total);
            float shield = Mathf.Clamp01(actor.Shield / total);
            SetFill(healthFill, health);
            float shieldStart = Mathf.Min(health, 1f - shield);
            SetFill(shieldFill, shieldStart + shield, shieldStart);
            manaBar.gameObject.SetActive(maximumMana > 0);
            manaText.text = maximumMana > 0 ? $"{actor.Mana:0} / {maximumMana:0}" : "";
            if (maximumMana > 0) SetFill(manaFill, actor.Mana / maximumMana);
            goldText.text = player.Inventory.Gold.ToString();
            status.text = actor.Alive ? "" : $"复活 {player.RespawnSeconds:0.0} 秒";
            for (int i = 0; i < skills.Length; i++)
            {
                string key = SkillSlots[i];
                var skill = actor.Skill(key);
                int rank = actor.SkillRank(key);
                float cost = skill?.CostAt(rank) ?? 0;
                skills[i].Cost.enabled = cost > 0;
                skills[i].Cost.text = cost > 0 ? cost.ToString("0.##", CultureInfo.InvariantCulture) : "";
                string shortcut = DesktopOptions.Label(GameplayBindings.Skill(i));
                skills[i].Shortcut.text = shortcut;
                DrawSlot(skills[i], shortcut, skill?.IconPath, actor.Cooldown(key), skill?.CooldownAt(rank) ?? 0,
                    skill != null && actor.Alive);
                upgrades[i].gameObject.SetActive(skill != null && player.SkillPoints > 0);
            }
            auxiliarySkills.Refresh(actor);
            for (int i = 0; i < items.Length; i++)
            {
                var item = player.Inventory.Slots[i]?.Item;
                float cooldown = actor.ItemCooldown(i + 1);
                DrawSlot(items[i], item == null ? "" : ShortName(item.Name), item?.Active?.IconPath, cooldown,
                    item?.Active?.CooldownAt(1) ?? 0, item != null);
                items[i].Shortcut.enabled = true;
                items[i].Shortcut.text = DesktopOptions.Label(GameplayBindings.Item(i));
            }
            if (notices.RemoveAll(notice => Time.unscaledTime >= notice.Expires) > 0) DrawFeed();
            markers.SetVerticesDirty();
            if (mapCamera && mapTarget && !mapTarget.IsCreated()) mapCamera.Render();
            if (ScoreOpen && Time.unscaledTime >= scoreTime)
            {
                scoreTime = Time.unscaledTime + .5f;
                DrawScore(scoreRows, match, false);
            }
        }

        static string ShortName(string name)
        {
            int first = name.Length > 1 && char.IsSurrogatePair(name, 0) ? 2 : 1;
            if (name.Length <= first) return name;
            int second = first + (name.Length > first + 1 && char.IsSurrogatePair(name, first) ? 2 : 1);
            return name.Substring(0, second);
        }

        void DrawSlot(Slot slot, string name, string icon, float remaining, float period, bool available)
        {
            slot.Name.text = name;
            if (slot.Icon != icon)
            {
                slot.Icon = icon;
                _ = ApplyTexture(slot.Art, icon, () => slot.Icon);
            }
            slot.Name.enabled = !slot.Art.enabled && remaining <= 0;
            if (slot.Shortcut) slot.Shortcut.enabled = !slot.Name.enabled;
            slot.Time.text = remaining > 0 ? (remaining >= 1 ? Mathf.CeilToInt(remaining).ToString() : remaining.ToString("0.0")) : "";
            slot.Shade.enabled = remaining > 0;
            slot.Shade.fillAmount = Mathf.Clamp01(remaining / Mathf.Max(.001f, period));
            if (slot.Glow) slot.Glow.enabled = available && remaining <= 0;
            if (slot.Empty) slot.Empty.enabled = !available;
            if (slot.Empty) slot.Frame.color = available ? Color.white : new Color(1, 1, 1, .26f);
        }

        internal void ShowScore(bool show)
        {
            if (score.gameObject.activeSelf == show) return;
            UiSound.SetPanel(score, show);
            if (show && match != null)
            {
                DrawScore(scoreRows, match, false);
                scoreTime = Time.unscaledTime + .5f;
            }
        }

        internal void OpenMenu()
        {
            ShowScore(false);
            confirmation.gameObject.SetActive(false);
            settingsRoot.gameObject.SetActive(false);
            escapeMenu.gameObject.SetActive(true);
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            UiSound.SetPanel(escape, true);
        }

        internal void CloseMenu()
        {
            if (settingsRoot.gameObject.activeSelf) { CloseSettings(); return; }
            UiSound.SetPanel(confirmation.gameObject.activeSelf ? confirmation : escape, false);
        }

        internal bool HandleSettingsCapture() => settingsView.HandleKeyCapture();

        void OpenSettings()
        {
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            settingsView.Open();
            escapeMenu.gameObject.SetActive(false);
            UiSound.SetPanel(settingsRoot, true);
        }

        void CloseSettings()
        {
            UiSound.SetPanel(settingsRoot, false);
            escapeMenu.gameObject.SetActive(true);
        }

        void OpenConfirmation() => UiSound.SetPanel(confirmation, true);

        internal void ShowResult(MatchSession session, Action back)
        {
            match = null;
            ReleaseMap();
            SetScreen(draft);
            IsResult = true;
            Clear(draft);
            StarTheme.PaintBackground(draft);
            var panel = Box(draft, "Final results", .106f, .151f, .894f, .957f);
            DrawScore(panel, session, true);
            Button(draft, "回大厅", .422f, .04f, .578f, .126f, back, Gold, Background, 28);
        }

        void DrawScore(RectTransform panel, MatchSession session, bool final)
        {
            Clear(panel);
            StarTheme.Corners(panel);
            string heading = !final ? "计分板" : session.Result == BattleResult.Draw ? "平局" :
                session.WinningTeam == session.Player.Team ? "胜利" : "失败";
            Label(panel, heading, 39, .024f, .9f, .45f, .988f, TextAnchor.MiddleLeft,
                final && session.Result != BattleResult.Draw && session.WinningTeam != session.Player.Team ? Enemy : TitleColor, title: true);
            Label(panel, session.Map.Name + "  ·  " + MatchTime(session.TimeSeconds), 21,
                .48f, .9f, .977f, .988f, TextAnchor.MiddleRight, Muted);
            DrawScoreTeam(panel, session, session.Player.Team, .481f, .885f, "我方", Primary);
            DrawScoreTeam(panel, session, 1 - session.Player.Team, .028f, .465f, "敌方", Enemy);
        }

        void DrawScoreTeam(RectTransform parent, MatchSession session, int team, float bottom, float top,
            string name, Color color)
        {
            var box = Rect(parent, name, .025f, bottom, .975f, top);
            Label(box, name + "  " + session.Kills(team), 24, 0, .86f, .19f, 1, TextAnchor.MiddleLeft, color, title: true);
            Label(box, "等级", 16, .204f, .86f, .278f, 1, TextAnchor.MiddleCenter, Muted);
            Label(box, "K/D/A", 16, .282f, .86f, .389f, 1, TextAnchor.MiddleCenter, Muted);
            Label(box, "装备", 16, .409f, .86f, .74f, 1, TextAnchor.MiddleLeft, Muted);
            Label(box, "金币", 16, .76f, .86f, .873f, 1, TextAnchor.MiddleCenter, Muted);
            Label(box, "输出", 16, .879f, .86f, .999f, 1, TextAnchor.MiddleCenter, Muted);
            var roster = session.Roster.Where(p => p.Team == team).ToArray();
            float row = .846f / Mathf.Max(1, roster.Length);
            for (int i = 0; i < roster.Length; i++)
            {
                var p = roster[i];
                float y = .852f - i * row;
                var item = Rect(box, p.Hero.Name, 0, y - row * .91f, 1, y);
                StarTheme.PanelImage(item, p == session.Player ? new Color32(67, 68, 105, 201) : Edge, 6);
                Label(item, p.Hero.Name, 19, .008f, 0, .197f, 1, TextAnchor.MiddleLeft);
                Label(item, p.Level.ToString(), 18, .204f, 0, .278f, 1, TextAnchor.MiddleCenter);
                Label(item, $"{p.Kills}/{p.Deaths}/{p.Assists}", 18, .282f, 0, .389f, 1, TextAnchor.MiddleCenter);
                string equipment = string.Join("  /  ", p.Inventory.Slots.Where(slot => slot != null).Select(slot => slot.Item.Name));
                Label(item, equipment.Length == 0 ? "–" : equipment, 16, .409f, 0, .745f, 1, TextAnchor.MiddleLeft, Muted);
                Label(item, $"{p.GoldEarned:0}", 18, .76f, 0, .873f, 1, TextAnchor.MiddleCenter, Gold);
                Label(item, $"{p.DamageDealt:0}", 18, .879f, 0, .999f, 1, TextAnchor.MiddleCenter);
            }
        }

        static string MatchTime(float seconds) => $"{(int)seconds / 60:00}:{(int)seconds % 60:00}";

        void SetScreen(RectTransform screen)
        {
            ClearCallouts();
            root.gameObject.SetActive(true);
            draft.gameObject.SetActive(screen == draft);
            loading.gameObject.SetActive(screen == loading);
            hud.gameObject.SetActive(screen == hud);
            Marks.gameObject.SetActive(false);
            score.gameObject.SetActive(false);
            escape.gameObject.SetActive(false);
            IsResult = false;
        }

        internal void Hide()
        {
            ClearCallouts();
            ReleaseMap();
            draft.gameObject.SetActive(false);
            root.gameObject.SetActive(false);
            IsResult = false;
            match = null;
            portrait.Clear();
        }

        void ClearCallouts()
        {
            HideCountdown();
            stats.Hide();
            combatTooltip.Hide();
            announcements.Clear();
            announcementUntil = 0;
            announcement.gameObject.SetActive(false);
        }

        void ReleaseMap()
        {
            fog?.Dispose();
            fog = null;
            minimap.texture = null;
            minimap.material = null;
            if (minimapMaterial) Object.Destroy(minimapMaterial);
            minimapMaterial = null;
            mapInput.Configure(default, null, null);
            markers.Configure(null, default);
            mapViewport.Configure(default);
            if (mapCamera) Object.Destroy(mapCamera.gameObject);
            if (mapTarget)
            {
                mapTarget.Release();
                Object.Destroy(mapTarget);
            }
            mapCamera = null;
            mapTarget = null;
        }

        async Task ApplyTexture(RawImage target, string path, Func<string> current)
        {
            target.enabled = false;
            target.texture = null;
            if (string.IsNullOrEmpty(path)) return;
            if (!textures.TryGetValue(path, out var task)) textures[path] = task = ReadTexture(path);
            var texture = await task;
            if (!disposed && target && texture && current() == path)
            {
                target.texture = texture;
                float width = Mathf.Min(1f, texture.height / (float)texture.width);
                float height = Mathf.Min(1f, texture.width / (float)texture.height);
                target.uvRect = new Rect((1f - width) * .5f, (1f - height) * .5f, width, height);
                target.enabled = true;
            }
        }

        async Task<Texture2D> ReadTexture(string path)
        {
            try
            {
                byte[] bytes = await Task.Run(() => File.ReadAllBytes(path));
                if (disposed) return null;
                var texture = new Texture2D(2, 2);
                if (ImageConversion.LoadImage(texture, bytes, true)) return texture;
                Object.Destroy(texture);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is UnityException)
            {
                Debug.LogWarning("[StarPlan] 无法显示对局中的包内图像。");
            }
            return null;
        }

        RectTransform Box(RectTransform parent, string name, float x1, float y1, float x2, float y2)
        {
            var outer = Rect(parent, name, x1, y1, x2, y2);
            StarTheme.PanelImage(outer);
            var inner = Rect(outer, "Panel", 0, 0, 1, 1);
            StarTheme.Corners(outer);
            return inner;
        }

        Image Bar(RectTransform bar, Color color, out Image shield, out Text caption, Sprite gradient = null)
        {
            StarTheme.PanelImage(bar, new Color32(7, 10, 28, 215), 8);
            bar.gameObject.AddComponent<Mask>();
            var interior = Rect(bar, "Resource fill area", 0, 0, 1, 1);
            interior.offsetMin = Vector2.one;
            interior.offsetMax = -Vector2.one;
            var fill = Rect(interior, "Resource fill", 0, 0, 1, 1, gradient ? Color.white : color).GetComponent<Image>();
            fill.sprite = gradient;
            shield = gradient ? Rect(interior, "Shield fill", 0, 0, 1, 1, TextColor).GetComponent<Image>() : null;
            caption = Label(bar, "", 16, 0, 0, 1, 1, TextAnchor.MiddleCenter);
            var outline = caption.gameObject.AddComponent<Outline>();
            outline.effectColor = Background;
            outline.effectDistance = new Vector2(1, -1);
            return fill;
        }

        static void SetFill(Image image, float end, float start = 0)
        {
            image.rectTransform.anchorMin = new Vector2(Mathf.Clamp01(start), 0);
            image.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(end), 1);
            image.enabled = end > start;
        }

        Slot MakeSlot(RectTransform tile, string name, bool skill)
        {
            var well = Rect(tile, "Slot art", .10f, .10f, .90f, .90f);
            if (skill) StarTheme.RoundMask(well);
            else StarTheme.PanelImage(well, Background, 6);
            var backdrop = Rect(well, "Slot background", 0, 0, 1, 1, new Color32(14, 17, 42, 224)).GetComponent<Image>();
            if (skill) backdrop.sprite = StarTheme.Disk;
            var art = Rect(well, "Icon", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            art.raycastTarget = art.enabled = false;
            var label = Label(well, name, skill ? 22 : 16, 0, 0, 1, 1, TextAnchor.MiddleCenter,
                skill ? TitleColor : TextColor, title: skill);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            var shade = Rect(well, "Cooldown sweep", 0, 0, 1, 1, new Color32(7, 10, 28, 212)).GetComponent<Image>();
            shade.sprite = skill ? StarTheme.Disk : StarTheme.RoundFill(6);
            shade.type = Image.Type.Filled;
            shade.fillMethod = Image.FillMethod.Radial360;
            shade.fillOrigin = (int)Image.Origin360.Top;
            shade.enabled = false;
            var frame = StarTheme.Image(Rect(tile, "Slot frame", 0, 0, 1, 1), skill ? "skill_ring" : "item_frame");
            Image glow = null;
            MatchEmptyItemFrame empty = null;
            if (skill)
            {
                glow = StarTheme.Image(Rect(tile, "Skill ready glow", -.075f, -.075f, 1.075f, 1.075f), "skill_ring",
                    new Color(Gold.r, Gold.g, Gold.b, .73f));
                StarTheme.Pulse(glow, .19f);
            }
            else
            {
                empty = Rect(tile, "Empty item outline", .077f, .077f, .923f, .923f).gameObject.AddComponent<MatchEmptyItemFrame>();
                empty.raycastTarget = false;
            }
            var time = Label(tile, "", skill ? 20 : 16, 0, 0, 1, 1, TextAnchor.MiddleCenter);
            var outline = time.gameObject.AddComponent<Outline>();
            outline.effectColor = Background;
            Text shortcut = null;
            if (skill)
            {
                shortcut = Label(tile, name, 13, .12f, .12f, .88f, .34f, TextAnchor.MiddleCenter, TitleColor, title: true);
                shortcut.resizeTextForBestFit = true;
                shortcut.resizeTextMinSize = 8;
                shortcut.resizeTextMaxSize = 13;
                shortcut.gameObject.AddComponent<Outline>().effectColor = Background;
                shortcut.enabled = false;
            }
            return new Slot { Art = art, Name = label, Shade = shade, Time = time,
                Glow = glow, Frame = frame, Empty = empty, Shortcut = shortcut };
        }

        Button Button(RectTransform parent, string text, float x1, float y1, float x2, float y2,
            Action click, Color color, Color foreground, int size = 24, string sound = "ui_click")
        {
            var hit = Rect(parent, text, x1, y1, x2, y2);
            return PaintButton(hit, text, click, color, foreground, size, 14, sound);
        }

        Button PaintButton(RectTransform hit, string text, Action click, Color color, Color foreground, int size, int radius,
            string sound = "ui_click")
        {
            var fill = StarTheme.PanelImage(hit, color, radius);
            if (color == Gold)
            {
                fill.sprite = StarTheme.GoldGradient(radius);
                fill.color = Color.white;
            }
            Label(hit, text, size, .025f, 0, .975f, 1, TextAnchor.MiddleCenter, foreground);
            return AttachButton(hit, click, sound);
        }

        static Button AttachButton(RectTransform box, Action click, string sound = "ui_click") =>
            UiSound.AddButton(box, box.GetComponent<Image>(), click, sound);

        Text Label(RectTransform parent, string text, int size, float x1, float y1, float x2, float y2,
            TextAnchor anchor, Color? color = null, bool title = false)
        {
            var label = Rect(parent, "Text", x1, y1, x2, y2).gameObject.AddComponent<Text>();
            label.font = title ? StarTheme.TitleFont ?? font : font;
            label.fontSize = size;
            label.text = text;
            label.alignment = anchor;
            label.color = color ?? (title ? TitleColor : TextColor);
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.supportRichText = false;
            label.raycastTarget = false;
            return label;
        }

        static RectTransform Fixed(RectTransform parent, string name, float x, float y, float width, float height,
            float offsetX = 0, float offsetY = 0)
        {
            var box = Rect(parent, name, x, y, x, y);
            box.sizeDelta = new Vector2(width, height);
            box.anchoredPosition = new Vector2(offsetX, offsetY);
            return box;
        }

        static RectTransform Rect(RectTransform parent, string name, float x1, float y1, float x2, float y2, Color? color = null)
        {
            var box = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            box.SetParent(parent, false);
            box.anchorMin = new Vector2(x1, y1);
            box.anchorMax = new Vector2(x2, y2);
            box.offsetMin = box.offsetMax = Vector2.zero;
            if (color.HasValue)
            {
                var image = box.gameObject.AddComponent<Image>();
                image.color = color.Value;
                image.raycastTarget = false;
            }
            return box;
        }

        static void Clear(RectTransform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                var child = root.GetChild(i).gameObject;
                child.SetActive(false);
                Object.Destroy(child);
            }
        }

        static Sprite Gradient(Color left, Color right)
        {
            const int width = 64;
            var texture = new Texture2D(width, 2, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color[width * 2];
            for (int x = 0; x < width; x++) pixels[x] = pixels[x + width] = Color.Lerp(left, right, x / (width - 1f));
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, width, 2), new Vector2(.5f, .5f));
        }

        public void Dispose()
        {
            disposed = true;
            auxiliarySkills.Dispose();
            ReleaseMap();
            foreach (var task in textures.Values)
                if (task.Status == TaskStatus.RanToCompletion && task.Result) Object.Destroy(task.Result);
            Object.Destroy(healthGradient.texture);
            Object.Destroy(healthGradient);
        }
    }

    internal readonly struct MatchMapProjection
    {
        readonly Vector2 min, max;
        readonly Vector2 orderMin, orderMax;
        internal Vector2 Center { get; }
        internal float Diameter { get; }
        internal Vector2 Right { get; }
        internal Vector2 Up { get; }

        internal MatchMapProjection(Vector2 min, Vector2 max, Vector2 orderMin, Vector2 orderMax, Vector2 right, Vector2 up)
        {
            this.min = min;
            this.max = max;
            this.orderMin = orderMin;
            this.orderMax = orderMax;
            Right = right;
            Up = up;
            Center = (min + max) * .5f;
            float diagonal = (max - min).magnitude;
            Diameter = diagonal > 0 ? diagonal : 1f;
        }

        internal Vector2 MapUv(Vector2 world)
        {
            Vector2 displacement = (world - Center) / Diameter;
            return new Vector2(Vector2.Dot(displacement, Right), Vector2.Dot(displacement, Up)) + Vector2.one * .5f;
        }

        Vector2 WorldOffset(Vector2 offset) => Center + (Right * offset.x + Up * offset.y) * Diameter;

        internal bool TryWorld(Vector2 uv, out Vector2 world)
        {
            world = WorldOffset(uv - Vector2.one * .5f);
            return OnDisk(uv) && Contains(world);
        }

        internal bool Contains(Vector2 point) =>
            point.x >= orderMin.x && point.x <= orderMax.x && point.y >= orderMin.y && point.y <= orderMax.y;

        internal bool OnDisk(Vector2 uv) => Diameter > 0 && (uv - Vector2.one * .5f).sqrMagnitude <= .2500001f;

        internal Vector2 CameraPoint(Vector2 uv)
        {
            Vector2 world = WorldOffset(Vector2.ClampMagnitude(uv - Vector2.one * .5f, .5f));
            return new Vector2(Mathf.Clamp(world.x, min.x, max.x), Mathf.Clamp(world.y, min.y, max.y));
        }
    }

    internal sealed class MatchMapPointer : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IPointerClickHandler, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler,
        IEndDragHandler, ICanvasRaycastFilter
    {
        MatchMapProjection projection;
        Action<Vector2, bool> focus;
        Action<Vector2> move;
        int? heldPointer;
        internal bool Dragging { get; private set; }

        internal void Configure(MatchMapProjection projection, Action<Vector2, bool> focus, Action<Vector2> move)
        {
            this.projection = projection;
            this.focus = focus; this.move = move;
            ClearDrag();
        }

        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera) =>
            TryUv(screenPoint, eventCamera, out var uv) && projection.OnDisk(uv);

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left &&
                IsRaycastLocationValid(eventData.position, eventData.pressEventCamera))
                heldPointer = eventData.pointerId;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId == heldPointer) ClearDrag();
        }

        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) eventData.useDragThreshold = false;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != heldPointer) return;
            Dragging = true;
            MoveCamera(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (Dragging && eventData.pointerId == heldPointer) MoveCamera(eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (eventData.pointerId == heldPointer) ClearDrag();
        }

        void OnDisable() => ClearDrag();

        void ClearDrag()
        {
            heldPointer = null;
            Dragging = false;
        }

        void MoveCamera(PointerEventData eventData)
        {
            if (TryUv(eventData.position, eventData.pressEventCamera, out var uv))
                focus?.Invoke(projection.CameraPoint(uv), true);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!TryUv(eventData.position, eventData.pressEventCamera, out var uv)) return;
            if (eventData.button == PointerEventData.InputButton.Right && projection.TryWorld(uv, out var at)) move?.Invoke(at);
            if (eventData.button == PointerEventData.InputButton.Left && projection.OnDisk(uv))
                focus?.Invoke(projection.CameraPoint(uv), false);
        }

        bool TryUv(Vector2 screenPoint, Camera eventCamera, out Vector2 uv)
        {
            uv = default;
            var box = (RectTransform)transform;
            Rect rect = box.rect;
            if (rect.width <= 0 || rect.height <= 0 ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(box, screenPoint, eventCamera, out var point)) return false;
            uv = new Vector2((point.x - rect.xMin) / rect.width, (point.y - rect.yMin) / rect.height);
            return true;
        }
    }

    internal sealed class MatchMapMarkers : MaskableGraphic
    {
        MatchSession session;
        MatchMapProjection projection;

        internal void Configure(MatchSession value, MatchMapProjection projection)
        {
            session = value;
            this.projection = projection;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (session == null) return;
            Rect rect = rectTransform.rect;
            int team = session.Player.Team;
            foreach (var actor in session.Battle.Actors)
            {
                if (!projection.Contains(actor.Position)) continue;
                bool square = actor.IsStructure;
                bool remembered = false;
                bool visible = square ? session.PresentStructure(team, actor, out remembered) : session.IsVisible(team, actor);
                if (!visible) continue;
                Vector2 at = projection.MapUv(actor.Position);
                var point = new Vector2(rect.xMin + rect.width * at.x, rect.yMin + rect.height * at.y);
                Color32 color = actor.Kind == BattleUnitKind.Monster ? StarTheme.Gold :
                    actor.Team == team ? StarTheme.Blue : StarTheme.Red;
                if (remembered) color = Color.Lerp(color, StarTheme.Muted, .65f) * new Color(1, 1, 1, .65f);
                float radius = actor.Kind == BattleUnitKind.Hero || square ? 4.5f : 2.65f;
                int sides = square ? 4 : 10;
                int first = mesh.currentVertCount;
                mesh.AddVert(point, color, Vector2.zero);
                for (int i = 0; i < sides; i++)
                {
                    float angle = Mathf.PI * 2 * i / sides + (square ? Mathf.PI / 4 : 0);
                    mesh.AddVert(point + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius, color, Vector2.zero);
                    mesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % sides);
                }
            }
        }
    }

    [RequireComponent(typeof(CanvasGroup))]
    internal sealed class MatchCountdownMotion : MonoBehaviour
    {
        CanvasGroup group;
        float started, duration;

        internal void Play(float seconds)
        {
            if (!group)
            {
                group = GetComponent<CanvasGroup>();
                group.blocksRaycasts = false;
                group.interactable = false;
            }
            duration = seconds;
            started = Time.unscaledTime;
            Animate(0);
        }

        void LateUpdate()
        {
            if (group) Animate(Mathf.Clamp01((Time.unscaledTime - started) / duration));
        }

        void Animate(float progress)
        {
            float settle = Mathf.SmoothStep(0, 1, Mathf.Clamp01(progress / .24f));
            float fade = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.67f, .99f, progress));
            transform.localScale = Vector3.one * Mathf.Lerp(1.26f, 1f, settle);
            group.alpha = 1f - fade;
        }
    }

    internal sealed class MatchEmptyItemFrame : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            const float dash = 4f, gap = 3f;
            for (float x = rect.xMin + gap; x < rect.xMax - gap; x += dash + gap)
            {
                float end = Mathf.Min(x + dash, rect.xMax - gap);
                Dash(mesh, x, rect.yMin, end, rect.yMin + 1);
                Dash(mesh, x, rect.yMax - 1, end, rect.yMax);
            }
            for (float y = rect.yMin + gap; y < rect.yMax - gap; y += dash + gap)
            {
                float end = Mathf.Min(y + dash, rect.yMax - gap);
                Dash(mesh, rect.xMin, y, rect.xMin + 1, end);
                Dash(mesh, rect.xMax - 1, y, rect.xMax, end);
            }
        }

        static void Dash(VertexHelper mesh, float x0, float y0, float x1, float y1)
        {
            var color = new Color32(243, 217, 139, 121);
            int first = mesh.currentVertCount;
            mesh.AddVert(new Vector2(x0, y0), color, Vector2.zero);
            mesh.AddVert(new Vector2(x1, y0), color, Vector2.zero);
            mesh.AddVert(new Vector2(x1, y1), color, Vector2.zero);
            mesh.AddVert(new Vector2(x0, y1), color, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }
}
