using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class StarSettingsView
    {
        readonly Text resolution;
        readonly Image[] windowModes, qualities, frameLimits, syncModes, fpsModes, damageModes, edgeModes, cursorModes;
        readonly Image[] tabs, smartCastModes, bindingButtons = new Image[GameplayBindings.Count];
        readonly Text[] bindingLabels = new Text[GameplayBindings.Count];
        readonly Text bindingHint;
        readonly RectTransform generalPage, bindingPage;
        readonly Slider master, effects, music, ui, cameraSpeed;
        readonly Text masterValue, effectsValue, musicValue, uiValue, cameraSpeedValue;
        Vector2Int[] resolutions = Array.Empty<Vector2Int>();
        DesktopSettings draft;
        int resolutionIndex;
        int captureAction = -1, captureFrame;

        internal StarSettingsView(RectTransform panel, Action close, Action<DesktopSettings> save,
            Action background = null, Action resetBackground = null)
        {
            Caption(panel, "Settings title", "设置", 46, .049f, .024f, .78f, .139f, StarTheme.Title, heading: true);
            Button(panel, "关闭设置", "×", .918f, .035f, .969f, .114f, close, sound: null);
            tabs = Segments(panel, new[] { "常规", "按键" }, .610f, .036f, .886f, .117f, OpenTab);
            generalPage = StarTheme.Node(panel, "General settings", 0, 0, 1, 1);
            bindingPage = StarTheme.Node(panel, "Key bindings", 0, 0, 1, 1);

            var display = Panel(generalPage, "Display settings", .049f, .165f, .508f, .685f);
            Caption(display, "Display title", "画面", 30, .056f, .025f, .943f, .142f, StarTheme.Title, heading: true);
            Caption(display, "Resolution title", "分辨率", 22, .056f, .157f, .359f, .266f, StarTheme.Ink);
            Button(display, "上一分辨率", "‹", .337f, .157f, .440f, .266f, () => ChangeResolution(-1));
            var resolutionWell = StarTheme.Node(display, "Resolution display", .463f, .157f, .821f, .266f);
            StarTheme.PanelImage(resolutionWell, StarTheme.Space, 13);
            resolution = Caption(resolutionWell, "Resolution value", "", 21, .02f, 0, .98f, 1,
                StarTheme.Title, TextAnchor.MiddleCenter);
            Button(display, "下一分辨率", "›", .843f, .157f, .943f, .266f, () => ChangeResolution(1));

            Caption(display, "Window title", "显示模式", 22, .056f, .288f, .378f, .393f, StarTheme.Ink);
            windowModes = Segments(display, new[] { "窗口", "全屏" }, .337f, .288f, .943f, .393f,
                value => { draft.fullscreen = value == 1; Refresh(); });
            Caption(display, "Quality title", "画质", 22, .056f, .415f, .378f, .520f, StarTheme.Ink);
            qualities = Segments(display, new[] { "低", "中", "高" }, .337f, .415f, .943f, .520f,
                value => { draft.quality = value; Refresh(); });
            Caption(display, "Frame title", "帧率上限", 22, .056f, .542f, .33f, .751f, StarTheme.Ink);
            frameLimits = Segments(display, new[] { "30", "60", "120", "144" }, .337f, .542f, .943f, .642f,
                SetFrameLimit).Concat(Segments(display, new[] { "165", "240", "不限" }, .337f, .662f, .674f, .762f,
                value => SetFrameLimit(value + 4))).Concat(new[]
                {
                    Button(display, "跟随显示器刷新率", "显示器刷新率", .679f, .662f, .928f, .762f,
                        () => SetFrameLimit(7), fontSize: 19)
                }).ToArray();
            Caption(display, "VSync title", "垂直同步", 22, .056f, .837f, .257f, .942f, StarTheme.Ink);
            syncModes = Segments(display, new[] { "开", "关" }, .258f, .837f, .481f, .942f,
                value => { draft.vSync = value == 0; Refresh(); });
            Caption(display, "FPS title", "显示帧数", 22, .511f, .837f, .710f, .942f, StarTheme.Ink);
            fpsModes = Segments(display, new[] { "开", "关" }, .710f, .837f, .943f, .942f,
                value => { draft.showFps = value == 0; Refresh(); });

            var sound = Panel(generalPage, "Sound and feedback", .525f, .165f, .951f, .685f);
            Caption(sound, "Sound title", "声音与提示", 30, .056f, .030f, .943f, .161f, StarTheme.Title, heading: true);
            master = Level(sound, "主音量", .186f, amount => draft.master = amount, out masterValue);
            music = Level(sound, "音乐", .326f, amount => draft.music = amount, out musicValue);
            effects = Level(sound, "音效", .466f, amount => draft.effects = amount, out effectsValue);
            ui = Level(sound, "界面音", .606f, amount => draft.ui = amount, out uiValue);
            Caption(sound, "Damage title", "伤害数字", 22, .056f, .787f, .374f, .902f, StarTheme.Ink);
            damageModes = Segments(sound, new[] { "显示", "隐藏" }, .398f, .787f, .943f, .902f,
                value => { draft.damageNumbers = value == 0; Refresh(); });

            var camera = Panel(generalPage, "Camera settings", .049f, .702f, .951f, .848f);
            Caption(camera, "Edge pan title", "贴边移镜头", 22, .028f, .06f, .189f, .48f, StarTheme.Ink);
            edgeModes = Segments(camera, new[] { "开", "关" }, .228f, .08f, .439f, .47f,
                value => { draft.edgePan = value == 0; Refresh(); });
            Caption(camera, "Window cursor title", "鼠标锁定在窗口内", 22, .028f, .52f, .228f, .94f, StarTheme.Ink);
            cursorModes = Segments(camera, new[] { "开", "关" }, .228f, .54f, .439f, .92f,
                value => { draft.confineWindowCursor = value == 0; Refresh(); });
            Caption(camera, "Camera speed title", "镜头移动速度", 22, .490f, .06f, .646f, .48f, StarTheme.Ink);
            cameraSpeed = Track(camera, "镜头移动速度", .656f, .085f, .883f, .465f, .4f, 2,
                amount => draft.cameraSpeed = amount);
            cameraSpeedValue = Caption(camera, "Camera speed value", "", 19, .899f, .06f, .972f, .48f,
                StarTheme.Title, TextAnchor.MiddleRight);

            if (background != null)
            {
                Caption(generalPage, "Background title", "菜单和大厅背景", 22, .049f, .865f, .232f, .961f,
                    StarTheme.Title, heading: true);
                Button(generalPage, "设置背景", "更换背景", .235f, .872f, .394f, .963f, background);
                Button(generalPage, "清除背景", "恢复星云", .406f, .872f, .566f, .963f, resetBackground);
            }

            MakeBindingColumn("技能", 0, 6, .049f, .335f);
            MakeBindingColumn("装备", 6, 6, .357f, .643f);
            int operations = (int)GameplayBinding.Shop;
            MakeBindingColumn("对局操作", operations, GameplayBindings.Count - operations, .665f, .951f);
            var casting = Panel(bindingPage, "Casting settings", .049f, .733f, .951f, .851f);
            Caption(casting, "Smart cast title", "智能施法", 22, .027f, 0, .154f, 1, StarTheme.Title);
            smartCastModes = Segments(casting, new[] { "开", "关" }, .154f, .22f, .341f, .78f,
                value => { draft.smartCast = value == 0; Refresh(); });
            Caption(casting, "Casting help", "关闭后，指向类技能用左键确认，右键取消", 20,
                .355f, 0, .97f, 1, StarTheme.Muted);
            bindingHint = Caption(bindingPage, "Binding feedback", "", 21, .049f, .866f, .566f, .966f, StarTheme.Ink);
            Button(bindingPage, "恢复默认键位", "恢复默认", .597f, .866f, .771f, .966f, RestoreBindings);
            Button(panel, "应用设置", "应用", .797f, .866f, .951f, .966f,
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
            OpenTab(0);
            Refresh();
        }

        internal bool HandleKeyCapture()
        {
            if (captureAction < 0 || !bindingPage.gameObject.activeInHierarchy) return false;
            if (captureFrame == Time.frameCount) return true;
            var key = GameplayBindings.ReadPressedKey();
            if (key == KeyCode.None) return true;
            if (GameplayBindings.TryChange(draft.bindings, captureAction, key, out var error))
            {
                Feedback(GameplayBindings.ActionName(captureAction) + " · " + GameplayBindings.KeyName(key), StarTheme.Gold);
                captureAction = -1;
                RefreshBindings();
            }
            else if (error != null)
            {
                Feedback(error, StarTheme.Red);
            }
            return true;
        }

        void OpenTab(int tab)
        {
            captureAction = -1;
            generalPage.gameObject.SetActive(tab == 0);
            bindingPage.gameObject.SetActive(tab == 1);
            Highlight(tabs, tab);
            Feedback("选择键位，再按下新键", StarTheme.Muted);
            RefreshBindings();
        }

        void MakeBindingColumn(string heading, int first, int count, float left, float right)
        {
            var column = Panel(bindingPage, heading, left, .165f, right, .714f);
            Caption(column, "Group title", heading, 29, .085f, .032f, .93f, .166f, StarTheme.Title, heading: true);
            float rowStep = Mathf.Min(.132f, .792f / count);
            for (int i = 0; i < count; i++)
            {
                int action = first + i;
                string name = GameplayBindings.ActionName(action);
                float top = .188f + i * rowStep;
                Caption(column, name + " label", name, 21, .085f, top, .584f, top + rowStep - .029f, StarTheme.Ink);
                bindingButtons[action] = Button(column, name, "", .586f, top, .914f, top + rowStep - .021f,
                    () => CaptureBinding(action));
                bindingLabels[action] = bindingButtons[action].GetComponentInChildren<Text>();
                bindingLabels[action].resizeTextForBestFit = true;
                bindingLabels[action].resizeTextMinSize = 14;
                bindingLabels[action].resizeTextMaxSize = 21;
            }
        }

        void CaptureBinding(int action)
        {
            captureAction = action;
            captureFrame = Time.frameCount;
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            Feedback("按下新键 · " + GameplayBindings.ActionName(action), StarTheme.Gold);
            RefreshBindings();
        }

        void RestoreBindings()
        {
            draft.bindings = GameplayBindings.Defaults();
            captureAction = -1;
            Feedback("已恢复默认键位", StarTheme.Gold);
            RefreshBindings();
        }

        void Feedback(string message, Color color)
        {
            bindingHint.text = message;
            bindingHint.color = color;
        }

        void RefreshBindings()
        {
            for (int i = 0; i < bindingLabels.Length; i++)
            {
                bool active = i == captureAction;
                bindingButtons[i].color = active ? StarTheme.Gold : new Color32(27, 30, 69, 243);
                bindingLabels[i].color = active ? StarTheme.Space : StarTheme.Ink;
                bindingLabels[i].text = active ? "…" : GameplayBindings.KeyName(draft.bindings[i]);
            }
            Highlight(smartCastModes, draft.smartCast ? 0 : 1);
        }

        void SetFrameLimit(int choice)
        {
            draft.frameLimit = DesktopOptions.FrameLimits[choice];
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
            Highlight(frameLimits, Array.IndexOf(DesktopOptions.FrameLimits, draft.frameLimit));
            Highlight(syncModes, draft.vSync ? 0 : 1);
            Highlight(fpsModes, draft.showFps ? 0 : 1);
            Highlight(damageModes, draft.damageNumbers ? 0 : 1);
            masterValue.text = FormatPercent(draft.master);
            effectsValue.text = FormatPercent(draft.effects);
            musicValue.text = FormatPercent(draft.music);
            uiValue.text = FormatPercent(draft.ui);
            Highlight(edgeModes, draft.edgePan ? 0 : 1);
            Highlight(cursorModes, draft.confineWindowCursor ? 0 : 1);
            cameraSpeedValue.text = FormatPercent(draft.cameraSpeed);
            RefreshBindings();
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
            float right, float bottom, Action click, bool primary = false, string sound = "ui_click", int fontSize = 21)
        {
            var node = StarTheme.Node(parent, name, left, top, right, bottom);
            Color fill = primary ? StarTheme.Gold : new Color32(27, 30, 69, 243);
            var image = StarTheme.PanelImage(node, fill, 17);
            UiSound.AddButton(node, image, click, sound);
            Caption(node, "Label", caption, primary ? 25 : fontSize, 0, 0, 1, 1,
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
