using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class StarSettingsView
    {
        static readonly int[] FrameLimits = { 60, 120, -1 };

        readonly Text resolution;
        readonly Image[] windowModes, qualities, frameLimits, damageModes, edgeModes;
        readonly Slider master, effects, music, ui, cameraSpeed;
        readonly Text masterValue, effectsValue, musicValue, uiValue, cameraSpeedValue;
        Vector2Int[] resolutions = Array.Empty<Vector2Int>();
        DesktopSettings draft;
        int resolutionIndex;

        internal StarSettingsView(RectTransform panel, Action close, Action<DesktopSettings> save,
            Action background, Action resetBackground)
        {
            Caption(panel, "Settings title", "设置", 46, .049f, .024f, .78f, .139f, StarTheme.Title, heading: true);
            Button(panel, "关闭设置", "×", .918f, .035f, .969f, .114f, close, sound: null);

            var display = Panel(panel, "Display settings", .049f, .165f, .508f, .685f);
            Caption(display, "Display title", "画面", 30, .056f, .030f, .943f, .161f, StarTheme.Title, heading: true);
            Caption(display, "Resolution title", "分辨率", 22, .056f, .191f, .359f, .297f, StarTheme.Ink);
            Button(display, "上一分辨率", "‹", .337f, .180f, .440f, .309f, () => ChangeResolution(-1));
            var resolutionWell = StarTheme.Node(display, "Resolution display", .463f, .180f, .821f, .309f);
            StarTheme.PanelImage(resolutionWell, StarTheme.Space, 13);
            resolution = Caption(resolutionWell, "Resolution value", "", 21, .02f, 0, .98f, 1,
                StarTheme.Title, TextAnchor.MiddleCenter);
            Button(display, "下一分辨率", "›", .843f, .180f, .943f, .309f, () => ChangeResolution(1));

            Caption(display, "Window title", "显示模式", 22, .056f, .374f, .378f, .486f, StarTheme.Ink);
            windowModes = Segments(display, new[] { "窗口", "全屏" }, .337f, .374f, .943f, .486f,
                value => { draft.fullscreen = value == 1; Refresh(); });
            Caption(display, "Quality title", "画质", 22, .056f, .553f, .378f, .668f, StarTheme.Ink);
            qualities = Segments(display, new[] { "低", "中", "高" }, .337f, .553f, .943f, .668f,
                value => { draft.quality = value; Refresh(); });
            Caption(display, "Frame title", "帧率上限", 22, .056f, .744f, .36f, .859f, StarTheme.Ink);
            frameLimits = Segments(display, new[] { "60", "120", "不限" }, .337f, .744f, .943f, .859f,
                value => { draft.frameLimit = FrameLimits[value]; Refresh(); });

            var sound = Panel(panel, "Sound and feedback", .525f, .165f, .951f, .685f);
            Caption(sound, "Sound title", "声音与提示", 30, .056f, .030f, .943f, .161f, StarTheme.Title, heading: true);
            master = Level(sound, "主音量", .186f, amount => draft.master = amount, out masterValue);
            music = Level(sound, "音乐", .326f, amount => draft.music = amount, out musicValue);
            effects = Level(sound, "音效", .466f, amount => draft.effects = amount, out effectsValue);
            ui = Level(sound, "界面音", .606f, amount => draft.ui = amount, out uiValue);
            Caption(sound, "Damage title", "伤害数字", 22, .056f, .787f, .374f, .902f, StarTheme.Ink);
            damageModes = Segments(sound, new[] { "显示", "隐藏" }, .398f, .787f, .943f, .902f,
                value => { draft.damageNumbers = value == 0; Refresh(); });

            var camera = Panel(panel, "Camera settings", .049f, .707f, .951f, .819f);
            Caption(camera, "Edge pan title", "贴边移镜头", 22, .028f, .13f, .189f, .87f, StarTheme.Ink);
            edgeModes = Segments(camera, new[] { "开", "关" }, .180f, .22f, .374f, .78f,
                value => { draft.edgePan = value == 0; Refresh(); });
            Caption(camera, "Camera speed title", "镜头移动速度", 22, .448f, .13f, .626f, .87f, StarTheme.Ink);
            cameraSpeed = Track(camera, "镜头移动速度", .635f, .20f, .883f, .80f, .4f, 2,
                amount => draft.cameraSpeed = amount);
            cameraSpeedValue = Caption(camera, "Camera speed value", "", 19, .899f, .13f, .972f, .87f,
                StarTheme.Title, TextAnchor.MiddleRight);

            Caption(panel, "Background title", "菜单和大厅背景", 22, .049f, .844f, .232f, .944f, StarTheme.Title, heading: true);
            Button(panel, "设置背景", "更换背景", .235f, .852f, .394f, .944f, background);
            Button(panel, "清除背景", "恢复星云", .406f, .852f, .566f, .944f, resetBackground);
            Button(panel, "应用设置", "应用", .797f, .847f, .951f, .947f,
                () => { save(draft); close(); }, primary: true, sound: null);
        }

        internal void Open()
        {
            draft = DesktopOptions.Copy();
            if (draft.width == 0)
            {
                draft.width = Screen.width;
                draft.height = Screen.height;
                draft.fullscreen = Screen.fullScreen;
            }
            var current = new Vector2Int(draft.width, draft.height);
            resolutions = Screen.resolutions.Select(mode => new Vector2Int(mode.width, mode.height))
                .Concat(new[] { new Vector2Int(1280, 720), new Vector2Int(1920, 1080), current })
                .Distinct().OrderBy(mode => mode.x).ThenBy(mode => mode.y).ToArray();
            resolutionIndex = Array.IndexOf(resolutions, current);
            master.SetValueWithoutNotify(draft.master);
            effects.SetValueWithoutNotify(draft.effects);
            music.SetValueWithoutNotify(draft.music);
            ui.SetValueWithoutNotify(draft.ui);
            cameraSpeed.SetValueWithoutNotify(draft.cameraSpeed);
            Refresh();
        }

        void ChangeResolution(int step)
        {
            resolutionIndex = (resolutionIndex + step + resolutions.Length) % resolutions.Length;
            var size = resolutions[resolutionIndex];
            draft.width = size.x;
            draft.height = size.y;
            Refresh();
        }

        void Refresh()
        {
            resolution.text = draft.width + " × " + draft.height;
            Highlight(windowModes, draft.fullscreen ? 1 : 0);
            Highlight(qualities, draft.quality);
            Highlight(frameLimits, Array.IndexOf(FrameLimits, draft.frameLimit));
            Highlight(damageModes, draft.damageNumbers ? 0 : 1);
            masterValue.text = FormatPercent(draft.master);
            effectsValue.text = FormatPercent(draft.effects);
            musicValue.text = FormatPercent(draft.music);
            uiValue.text = FormatPercent(draft.ui);
            Highlight(edgeModes, draft.edgePan ? 0 : 1);
            cameraSpeedValue.text = FormatPercent(draft.cameraSpeed);
        }

        static void Highlight(Image[] images, int selected)
        {
            for (int i = 0; i < images.Length; i++)
            {
                images[i].color = i == selected ? StarTheme.Gold : new Color32(27, 30, 69, 243);
                images[i].GetComponentInChildren<Text>().color = i == selected ? StarTheme.Space : StarTheme.Ink;
            }
        }

        Slider Level(RectTransform owner, string name, float top, Action<float> apply, out Text value)
        {
            Caption(owner, name + " label", name, 22, .056f, top, .36f, top + .104f, StarTheme.Ink);
            value = Caption(owner, name + " value", "", 19, .839f, top, .943f, top + .104f,
                StarTheme.Title, TextAnchor.MiddleRight);
            return Track(owner, name, .323f, top, .821f, top + .105f, 0, 1, apply);
        }

        Slider Track(RectTransform owner, string name, float left, float top, float right, float bottom,
            float minimum, float maximum, Action<float> apply)
        {
            var sliderRoot = StarTheme.Node(owner, name, left, top, right, bottom);
            var barRoot = StarTheme.Node(sliderRoot, name + " track", 0, .38f, 1, .62f);
            StarTheme.PanelImage(barRoot, StarTheme.Space, 6);
            var range = StarTheme.Node(barRoot, "Volume fill space", .018f, .10f, .982f, .90f);
            var rangeFill = StarTheme.Node(range, "Volume fill", 0, 0, 1, 1).gameObject.AddComponent<Image>();
            rangeFill.color = StarTheme.Gold;
            rangeFill.raycastTarget = false;
            var handles = StarTheme.Node(sliderRoot, "Volume handle space", .02f, .15f, .98f, .85f);
            var knob = StarTheme.Node(handles, "Volume knob", 0, 0, 0, 1);
            knob.sizeDelta = new Vector2(23, 0);
            var knobImage = StarTheme.Star(knob);
            knobImage.raycastTarget = true;
            var slider = sliderRoot.gameObject.AddComponent<Slider>();
            var hit = sliderRoot.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            slider.targetGraphic = knobImage;
            slider.fillRect = rangeFill.rectTransform;
            slider.handleRect = knob;
            slider.minValue = minimum;
            slider.maxValue = maximum;
            slider.onValueChanged.AddListener(amount => { apply(amount); Refresh(); });
            return slider;
        }

        static string FormatPercent(float amount) => Mathf.RoundToInt(amount * 100) + "%";

        static RectTransform Panel(RectTransform parent, string name, float left, float top, float right, float bottom)
        {
            var area = StarTheme.Node(parent, name, left, top, right, bottom);
            StarTheme.PanelImage(area, new Color32(7, 10, 32, 200));
            return area;
        }

        static Image[] Segments(RectTransform parent, string[] labels, float left, float top, float right, float bottom,
            Action<int> choose)
        {
            var images = new Image[labels.Length];
            float width = (right - left) / labels.Length;
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                float x = left + i * width;
                images[i] = Button(parent, labels[i], labels[i], x, top, x + width - .015f, bottom, () => choose(index));
            }
            return images;
        }

        static Image Button(RectTransform parent, string name, string caption, float left, float top,
            float right, float bottom, Action click, bool primary = false, string sound = "ui_click")
        {
            var node = StarTheme.Node(parent, name, left, top, right, bottom);
            Color fill = primary ? StarTheme.Gold : new Color32(27, 30, 69, 243);
            var image = StarTheme.PanelImage(node, fill, 17);
            UiSound.AddButton(node, image, click, sound);
            Caption(node, "Label", caption, primary ? 25 : 21, 0, 0, 1, 1,
                primary ? StarTheme.Space : StarTheme.Ink, TextAnchor.MiddleCenter);
            return image;
        }

        static Text Caption(RectTransform parent, string node, string text, int size,
            float left, float top, float right, float bottom, Color tint, TextAnchor align = TextAnchor.MiddleLeft,
            bool heading = false)
        {
            var value = StarTheme.Node(parent, node, left, top, right, bottom).gameObject.AddComponent<Text>();
            value.font = heading ? StarTheme.TitleFont : StarTheme.BodyFont;
            value.fontSize = size;
            value.text = text;
            value.alignment = align;
            value.color = tint;
            value.verticalOverflow = VerticalWrapMode.Overflow;
            value.raycastTarget = false;
            value.supportRichText = false;
            return value;
        }
    }
}
