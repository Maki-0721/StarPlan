using System;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class MatchView
    {
        readonly Slot[] summonerSlots = new Slot[2];
        RectTransform summonerChoices;
        Text travelStatus, summonerFeedback;
        float feedbackUntil;

        void MakeSummonerHud(RectTransform deck)
        {
            for (int i = 0; i < summonerSlots.Length; i++)
            {
                int index = i;
                var tile = Fixed(deck, "Summoner spell " + (i + 1), .365f + i * .069f, 1.28f, 56, 56);
                summonerSlots[i] = MakeSlot(tile, "", true);
                summonerSlots[i].Name.fontSize = 17;
                combatTooltip.Bind(tile, () =>
                {
                    var spell = match?.Player.Actor.Skill(SummonerSpells.Slot(index));
                    return spell == null ? null : spell.DisplayName + "  [" +
                        DesktopOptions.Label(GameplayBinding.Summoner1 + index) + "]\n" + spell.Description +
                        "\n冷却 " + spell.CooldownAt(1).ToString("0") + " 秒";
                });
            }
            travelStatus = Label(hud, "", 23, .32f, .228f, .68f, .268f, TextAnchor.MiddleCenter, Gold, title: true);
            travelStatus.gameObject.name = "Travel channel";
            travelStatus.gameObject.AddComponent<Outline>().effectColor = Background;
            summonerFeedback = Label(hud, "", 19, .28f, .269f, .72f, .307f, TextAnchor.MiddleCenter, TitleColor);
            summonerFeedback.gameObject.AddComponent<Outline>().effectColor = Background;
        }

        void RefreshSummonerHud(BattleActor actor)
        {
            for (int i = 0; i < summonerSlots.Length; i++)
            {
                string slot = SummonerSpells.Slot(i);
                var spell = actor.Skill(slot);
                var tile = summonerSlots[i];
                DrawSlot(tile, spell == null ? "" : ShortName(spell.DisplayName), null,
                    actor.Cooldown(slot), spell?.CooldownAt(1) ?? 0,
                    spell != null && (spell.Name == SummonerSpells.Revive ? !actor.Alive : actor.Alive));
                tile.Shortcut.text = DesktopOptions.Label(GameplayBinding.Summoner1 + i);
                tile.Shortcut.enabled = spell != null;
            }
            travelStatus.text = match.Traveling
                ? (match.Recalling ? "回城" : "传送") + "    " + match.TravelSeconds.ToString("0.0") + " 秒" : "";
            if (Time.unscaledTime >= feedbackUntil) summonerFeedback.text = "";
        }

        internal void ShowSummonerFeedback(string message)
        {
            summonerFeedback.text = message;
            feedbackUntil = Time.unscaledTime + 1.6f;
        }

        void DrawSummonerChoices(Action<int, string> choose)
        {
            Label(draft, "召唤师技能", 21, .236f, .012f, .347f, .066f, TextAnchor.MiddleRight, Muted);
            for (int i = 0; i < 2; i++)
            {
                int index = i;
                var spell = SummonerSpells.Skill(DesktopOptions.SummonerAt(i));
                float x = .353f + i * .136f;
                Button(draft, DesktopOptions.Label(GameplayBinding.Summoner1 + i) + "   " + spell.DisplayName,
                    x, .013f, x + .126f, .064f, () => OpenSummonerChoices(index, choose), Panel, TextColor, 20);
            }
        }

        void OpenSummonerChoices(int index, Action<int, string> choose)
        {
            CloseSummonerChoices();
            summonerChoices = Rect(draft, "Summoner selection", 0, 0, 1, 1, Overlay);
            summonerChoices.GetComponent<Image>().raycastTarget = true;
            var panel = Box(summonerChoices, "Summoner catalogue", .195f, .168f, .805f, .833f);
            Label(panel, "选择召唤师技能  ·  " + DesktopOptions.Label(GameplayBinding.Summoner1 + index),
                29, .04f, .88f, .79f, .98f, TextAnchor.MiddleLeft, title: true);
            Button(panel, "关闭", .84f, .898f, .96f, .972f, () => CloseSummonerChoices(), Panel, TextColor, 20);
            for (int i = 0; i < SummonerSpells.Ids.Length; i++)
            {
                string id = SummonerSpells.Ids[i];
                var spell = SummonerSpells.Skill(id);
                float x = .035f + i % 2 * .476f;
                float y = .035f + (4 - i / 2) * .168f;
                var hit = Rect(panel, "Summoner option " + id, x, y, x + .454f, y + .154f);
                StarTheme.PanelImage(hit, Background, 10);
                AttachButton(hit, () => choose(index, id), "ui_confirm");
                Label(hit, spell.DisplayName, 22, .035f, .54f, .95f, .93f, TextAnchor.MiddleLeft, Gold, title: true);
                Label(hit, spell.Description, 16, .035f, .06f, .960f, .55f, TextAnchor.MiddleLeft, TextColor);
            }
        }

        internal bool CloseSummonerChoices()
        {
            if (!summonerChoices) return false;
            summonerChoices.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(summonerChoices.gameObject);
            summonerChoices = null;
            return true;
        }
    }
}
