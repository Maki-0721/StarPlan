using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class UiSound : MonoBehaviour, IPointerEnterHandler
    {
        Button button;

        internal static Button AddButton(RectTransform area, Graphic target, Action click, string sound = "ui_click")
        {
            var button = area.gameObject.AddComponent<Button>();
            button.targetGraphic = target;
            target.raycastTarget = true;
            area.gameObject.AddComponent<UiSound>().button = button;
            button.onClick.AddListener(() =>
            {
                if (sound != null) StarAudio.PlayUi(sound);
                click();
            });
            return button;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (button.IsActive() && button.IsInteractable()) StarAudio.PlayUi("ui_hover");
        }

        internal static void SetPanel(RectTransform panel, bool open)
        {
            if (panel.gameObject.activeSelf == open) return;
            panel.gameObject.SetActive(open);
            if (panel.parent.gameObject.activeInHierarchy) StarAudio.PlayUi(open ? "ui_open" : "ui_close");
        }
    }
}
