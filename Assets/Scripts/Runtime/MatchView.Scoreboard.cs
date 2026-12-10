using System;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class MatchView
    {
        sealed class ScoreItem
        {
            internal RawImage Art;
            internal Text Fallback, Count;
            internal ShopItem Item;
            internal string Path;
        }

        sealed class ScoreRow
        {
            internal MatchPlayer Player;
            internal Text Level, Kda, Gold, Earned, Damage, Initial, Respawn;
            internal RawImage Portrait;
            internal readonly ScoreItem[] Items = new ScoreItem[ShopInventory.SlotCount];
            internal long LevelValue = -1, GoldValue = -1, EarnedValue = -1, DamageValue = -1;
            internal int Deaths = -1, Kills = -1, Assists = -1, RespawnValue = -1;
            internal bool? Alive;
        }

        sealed class ScoreTeam
        {
            internal ScoreRow[] Rows;
            internal Text Balance, Earned;
            internal long BalanceValue = -1, EarnedValue = -1;
        }

        MatchSession scoreSession;
        ScoreTeam scoreAllies, scoreEnemies;
        Text scoreTitle, scoreMap, scoreClock, scoreAlliedKills, scoreEnemyKills;
        Button scoreBack;
        Action scoreReturn;
        Material fallenPortrait;
        float scoreTime;

        internal RectTransform ScoreboardRows => scoreRows;

        internal void ShowScore(bool show)
        {
            if (IsResult || score.gameObject.activeSelf == show) return;
            UiSound.SetPanel(score, show);
            if (!show || match == null) return;
            combatTooltip.Hide();
            ConfigureScoreboard(match, false);
        }

        internal void ShowResult(MatchSession session, Action back)
        {
            match = null;
            ReleaseMap();
            SetScreen(draft);
            IsResult = true;
            Clear(draft);
            StarTheme.PaintBackground(draft);
            scoreReturn = back;
            ConfigureScoreboard(session, true);
            score.gameObject.SetActive(true);
        }

        void ConfigureScoreboard(MatchSession session, bool final)
        {
            if (scoreSession != session)
            {
                ResetScoreboard();
                scoreSession = session;
                BuildScoreboard(session);
            }
            if (!scoreBack)
                scoreBack = Button(score, "回大厅", .422f, .035f, .578f, .111f,
                    () => scoreReturn?.Invoke(), Gold, Background, 28);
            scoreBack.gameObject.SetActive(final);
            score.GetComponent<Image>().color = final ? Color.clear : Overlay;
            bool defeat = final && session.Result != BattleResult.Draw && session.WinningTeam != session.Player.Team;
            scoreTitle.text = !final ? "计分板" : session.Result == BattleResult.Draw ? "平局" : defeat ? "失败" : "胜利";
            scoreTitle.color = defeat ? Enemy : TitleColor;
            RefreshScoreboard(session);
        }

        void BuildScoreboard(MatchSession session)
        {
            var friends = session.Roster.Where(player => player.Team == session.Player.Team).ToArray();
            var foes = session.Roster.Where(player => player.Team != session.Player.Team).ToArray();
            scoreTitle = Label(scoreRows, "", 44, .025f, .883f, .29f, .987f, TextAnchor.MiddleLeft, title: true);
            scoreMap = Label(scoreRows, $"{session.Map.Name}  ·  {friends.Length} 对 {foes.Length}", 20,
                .668f, .883f, .975f, .987f, TextAnchor.MiddleRight, Muted);
            FitScoreText(scoreMap);
            var summary = Rect(scoreRows, "Scoreboard totals", .373f, .89f, .627f, .97f);
            StarTheme.PanelImage(summary, Background, 20);
            scoreAlliedKills = Label(summary, "", 31, .025f, 0, .32f, 1, TextAnchor.MiddleCenter, Primary, title: true);
            scoreClock = Label(summary, "", 22, .32f, 0, .68f, 1, TextAnchor.MiddleCenter, TitleColor);
            scoreEnemyKills = Label(summary, "", 31, .68f, 0, .975f, 1, TextAnchor.MiddleCenter, Enemy, title: true);
            Rect(scoreRows, "Scoreboard team divider", .4997f, .042f, .5003f, .857f, StarTheme.Border);

            int seats = Mathf.Max(1, Mathf.Max(friends.Length, foes.Length));
            scoreAllies = BuildScoreTeam(friends, seats, true);
            scoreEnemies = BuildScoreTeam(foes, seats, false);
        }

        ScoreTeam BuildScoreTeam(MatchPlayer[] players, int seats, bool friendly)
        {
            Color accent = friendly ? Primary : Enemy;
            var column = friendly ? Rect(scoreRows, "Scoreboard allies", .024f, .044f, .489f, .854f) :
                Rect(scoreRows, "Scoreboard enemies", .511f, .044f, .976f, .854f);
            var banner = Rect(column, "Scoreboard team header", 0, .904f, 1, 1);
            StarTheme.PanelImage(banner, friendly ? new Color32(22, 39, 73, 255) : new Color32(60, 32, 62, 255), 8);
            Rect(banner, "Team accent", 0, .17f, .004f, .83f, accent);
            Label(banner, friendly ? "我方" : "敌方", 25, .025f, 0, .24f, 1, TextAnchor.MiddleLeft, accent, title: true);
            var team = new ScoreTeam
            {
                Rows = new ScoreRow[players.Length],
                Balance = Label(banner, "", 16, .26f, 0, .624f, 1, TextAnchor.MiddleRight, Muted),
                Earned = Label(banner, "", 16, .634f, 0, .981f, 1, TextAnchor.MiddleRight, Gold)
            };
            FitScoreText(team.Balance);
            FitScoreText(team.Earned);

            Header("玩家 / 英雄", .014f, .217f, TextAnchor.MiddleLeft);
            Header("等级", .22f, .286f);
            Header("K / D / A", .287f, .416f);
            Header("装备", .42f, .663f);
            Header("当前金币", .668f, .774f);
            Header("累计收入", .778f, .889f);
            Header("输出", .89f, .984f);

            float step = .835f / seats;
            for (int i = 0; i < players.Length; i++)
            {
                float top = .843f - i * step;
                team.Rows[i] = BuildScoreRow(column, players[i], i, accent, top - step * .91f, top);
            }
            return team;

            void Header(string title, float left, float right, TextAnchor align = TextAnchor.MiddleCenter) =>
                FitScoreText(Label(column, title, 17, left, .851f, right, .898f, align, Muted));
        }

        ScoreRow BuildScoreRow(RectTransform parent, MatchPlayer player, int index, Color accent, float bottom, float top)
        {
            var row = Rect(parent, "Score row", 0, bottom, 1, top);
            Color fill = player.IsPlayer ? new Color32(50, 61, 103, 255) :
                index % 2 == 0 ? new Color32(29, 32, 66, 255) : new Color32(22, 25, 57, 255);
            StarTheme.PanelImage(row, fill, 7);
            if (player.IsPlayer) Rect(row, "Local player accent", 0, .15f, .004f, .85f, accent);

            var face = StarTheme.Square(Rect(row, "Score portrait well", .014f, .092f, .088f, .908f));
            StarTheme.PanelImage(face, Background, 5);
            var initial = Label(face, StringInfo.GetNextTextElement(player.Hero.Name), 25, 0, 0, 1, 1,
                TextAnchor.MiddleCenter, TitleColor, title: true);
            var portrait = Rect(face, "Score portrait", .035f, .035f, .965f, .965f).gameObject.AddComponent<RawImage>();
            portrait.raycastTarget = portrait.enabled = false;
            portraits.Apply(portrait, null, initial, player.Hero, player.Skin);

            var countdown = Label(face, "", 19, 0, 0, 1, 1, TextAnchor.MiddleCenter, Enemy, title: true);
            countdown.name = "Score respawn";
            countdown.enabled = false;
            countdown.gameObject.AddComponent<Outline>().effectColor = StarTheme.Space;
            FitScoreText(countdown);

            FitScoreText(Label(row, player.Hero.Name, 22, .101f, .43f, .222f, .951f, TextAnchor.MiddleLeft, TitleColor));
            FitScoreText(Label(row, player.IsPlayer ? "你" : $"AI {index + 1:00}", 15, .101f, .056f, .222f, .443f,
                TextAnchor.MiddleLeft, player.IsPlayer ? accent : Muted));
            var entry = new ScoreRow
            {
                Player = player, Portrait = portrait, Initial = initial, Respawn = countdown,
                Level = ScoreCell("Score level", .22f, .286f, TextColor),
                Kda = ScoreCell("Score K/D/A", .287f, .416f, TextColor),
                Gold = ScoreCell("Score current gold", .668f, .774f, Gold),
                Earned = ScoreCell("Score earned gold", .778f, .889f, TitleColor),
                Damage = ScoreCell("Score damage", .89f, .984f, TextColor)
            };
            float slotWidth = .243f / entry.Items.Length;
            for (int i = 0; i < entry.Items.Length; i++)
            {
                float left = .42f + i * slotWidth;
                var well = StarTheme.Square(Rect(row, "Score item slot", left, .15f, left + slotWidth * .88f, .85f));
                StarTheme.PanelImage(well, Background, 5);
                var glyph = Label(well, "", 12, 0, 0, 1, 1, TextAnchor.MiddleCenter, TitleColor);
                var art = Rect(well, "Score item icon", .075f, .075f, .925f, .925f).gameObject.AddComponent<RawImage>();
                art.raycastTarget = art.enabled = false;
                var count = Label(well, "", 11, .13f, .015f, .946f, .5f, TextAnchor.LowerRight, TitleColor);
                count.gameObject.AddComponent<Outline>().effectColor = StarTheme.Space;
                entry.Items[i] = new ScoreItem { Fallback = glyph, Art = art, Count = count };
            }
            return entry;

            Text ScoreCell(string name, float left, float right, Color color)
            {
                var text = Label(row, "", 18, left, .05f, right, .95f, TextAnchor.MiddleCenter, color);
                text.name = name;
                FitScoreText(text);
                return text;
            }
        }

        static void FitScoreText(Text text)
        {
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 9;
            text.resizeTextMaxSize = text.fontSize;
            text.verticalOverflow = VerticalWrapMode.Truncate;
        }

        void RefreshLiveScoreboard()
        {
            if (ScoreOpen && Time.unscaledTime >= scoreTime) RefreshScoreboard(match);
        }

        void RefreshScoreboard(MatchSession session)
        {
            scoreTime = Time.unscaledTime + .5f;
            SetScoreText(scoreClock, MatchTime(session.TimeSeconds));
            SetScoreText(scoreAlliedKills, session.Kills(session.Player.Team).ToString());
            SetScoreText(scoreEnemyKills, session.Kills(1 - session.Player.Team).ToString());
            RefreshScoreTeam(scoreAllies);
            RefreshScoreTeam(scoreEnemies);
        }

        void RefreshScoreTeam(ScoreTeam team)
        {
            long balance = 0, income = 0;
            foreach (var row in team.Rows)
            {
                var player = row.Player;
                balance += player.Gold;
                income += player.GoldEarned;
                ScoreNumber(row.Level, player.Level, ref row.LevelValue);
                ScoreNumber(row.Gold, player.Gold, ref row.GoldValue);
                ScoreNumber(row.Earned, player.GoldEarned, ref row.EarnedValue);
                ScoreNumber(row.Damage, (long)Math.Round(player.DamageDealt), ref row.DamageValue);
                if (row.Kills != player.Kills || row.Deaths != player.Deaths || row.Assists != player.Assists)
                {
                    row.Kills = player.Kills;
                    row.Deaths = player.Deaths;
                    row.Assists = player.Assists;
                    row.Kda.text = $"{row.Kills} / {row.Deaths} / {row.Assists}";
                }
                RefreshScorePortrait(row);
                for (int i = 0; i < row.Items.Length; i++) RefreshScoreItem(row.Items[i], player.Inventory.Slots[i]);
            }
            ScoreNumber(team.Balance, balance, ref team.BalanceValue, "团队当前 ");
            ScoreNumber(team.Earned, income, ref team.EarnedValue, "团队累计 ");
        }

        void RefreshScorePortrait(ScoreRow row)
        {
            bool alive = row.Player.Actor.Alive;
            if (row.Alive != alive)
            {
                row.Alive = alive;
                row.Portrait.material = alive ? null : FallenPortraitMaterial();
                row.Portrait.color = alive ? Color.white : new Color32(183, 183, 183, 255);
                row.Initial.color = alive ? TitleColor : new Color32(185, 185, 185, 255);
                row.Respawn.enabled = !alive;
            }
            int seconds = !IsResult && !alive && !float.IsInfinity(row.Player.RespawnSeconds)
                ? Mathf.Max(0, Mathf.CeilToInt(row.Player.RespawnSeconds)) : 0;
            if (row.RespawnValue == seconds) return;
            row.RespawnValue = seconds;
            row.Respawn.text = seconds > 0 ? $"{seconds}秒" : "阵亡";
        }

        Material FallenPortraitMaterial()
        {
            if (!fallenPortrait)
            {
                var shader = Resources.Load<Shader>("Shaders/StarPlanPortraitGray");
                if (shader && shader.isSupported) fallenPortrait = new Material(shader);
            }
            return fallenPortrait;
        }

        void RefreshScoreItem(ScoreItem cell, ShopSlot stock)
        {
            var item = stock?.Item;
            if (cell.Item != item)
            {
                cell.Item = item;
                cell.Path = item?.IconPath ?? item?.Active?.IconPath;
                cell.Fallback.text = item == null ? "" : StringInfo.GetNextTextElement(item.Name);
                cell.Fallback.enabled = item != null;
                _ = ApplyScoreIcon(cell, item);
            }
            SetScoreText(cell.Count, stock?.Count > 1 ? stock.Count.ToString() : "");
        }

        async System.Threading.Tasks.Task ApplyScoreIcon(ScoreItem cell, ShopItem item)
        {
            await ApplyTexture(cell.Art, cell.Path, () => cell.Path);
            if (cell.Art && cell.Item == item) cell.Fallback.enabled = item != null && !cell.Art.enabled;
        }

        static void ScoreNumber(Text label, long value, ref long shown, string prefix = "")
        {
            if (shown == value) return;
            shown = value;
            label.text = prefix + value.ToString("N0", CultureInfo.InvariantCulture);
        }

        static void SetScoreText(Text label, string value)
        {
            if (label.text != value) label.text = value;
        }

        void ResetScoreboard()
        {
            scoreSession = null;
            scoreAllies = scoreEnemies = null;
            Clear(scoreRows);
        }
    }
}
