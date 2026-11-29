using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class MatchView
    {
        readonly RectTransform loadingRoster;

        internal void ShowLoadingRoster(MatchDraft picks, SkinPack playerSkin)
        {
            Clear(loadingRoster);
            DrawLoadingTeam(picks.TeamA, "我方", Primary, .653f, .934f, playerSkin);
            DrawLoadingTeam(picks.TeamB, "敌方", Enemy, .057f, .338f, null);
        }

        void DrawLoadingTeam(IReadOnlyList<MatchSeatPick> picks, string team, Color tint, float bottom, float top, SkinPack playerSkin)
        {
            Label(loadingRoster, team, 25, .075f, top + .008f, .935f, top + .050f,
                TextAnchor.MiddleLeft, tint, title: true);
            if (picks.Count == 0) return;
            float spacing = Mathf.Min(.849f / picks.Count, .192f);
            float start = .5f - spacing * picks.Count * .5f;
            for (int index = 0; index < picks.Count; index++)
            {
                var pick = picks[index];
                float left = start + index * spacing;
                var card = Rect(loadingRoster, team + " · " + pick.Seat.Id, left + .004f, bottom, left + spacing - .004f, top);
                StarTheme.PanelImage(card, pick.IsPlayer ? new Color32(66, 53, 71, 255) : Panel, 19);
                var artHost = Rect(card, "Loading portrait", .037f, .198f, .963f, .968f);
                var sky = StarTheme.Image(artHost, "bg_nebula");
                var glyph = Label(artHost, System.Globalization.StringInfo.GetNextTextElement(pick.Hero.Name), 51,
                    0, 0, 1, 1, TextAnchor.MiddleCenter, tint, title: true);
                var art = Rect(artHost, "Splash art", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
                art.raycastTarget = art.enabled = false;
                const float designAspect = 1920f / 1080f;
                float aspect = (spacing - .008f) * .926f / ((top - bottom) * .770f) * designAspect;
                portraits.Apply(art, sky, glyph, pick.Hero, pick.IsPlayer ? playerSkin : null, aspect: aspect);
                Label(card, pick.Hero.Name, 22, .04f, .091f, .96f, .185f, TextAnchor.MiddleCenter, title: true);
                Label(card, SeatCaption(pick), 15, .04f, .016f, .96f, .093f, TextAnchor.MiddleCenter, tint);
            }
        }
    }
}
