using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace StarPlan
{
    internal static class LayoutReader
    {
        const string ReadButton = "readButton";
        static readonly StringComparer Names = PackFiles.NameComparer;
        static readonly HashSet<string> Controls = new HashSet<string>(Names)
        {
            "background", "logo", "title", "pathField", ReadButton, "pickFolder", "pickZip",
            "roleTabs", "charList", "preview", "skinPicker", "mapList", "results", "startButton"
        };

        internal static LayoutData Read(CnsDocument document, Func<CnsDocument.Field, string> imagePath,
            Action<CnsDocument, int, string> warn)
        {
            var common = new Dictionary<string, LobbyLayoutElement>(Names);
            var desktop = new Dictionary<string, LobbyLayoutElement>(Names);
            int commonReadLine = 1, desktopReadLine = 1;

            foreach (var section in document.Sections)
            {
                int space = section.Name.IndexOf(' ');
                string layer = space < 0 ? section.Name : section.Name.Substring(0, space);
                bool forDesktop = Names.Equals(layer, "Desktop");
                if (Names.Equals(section.Name, "Info")) continue;
                if (!forDesktop && !Names.Equals(layer, "Element"))
                {
                    warn(document, section.Line, "未识别的布局段 [" + section.Name + "]，已忽略");
                    continue;
                }

                string name = space < 0 ? "" : section.Name.Substring(space + 1).Trim();
                if (!Controls.Contains(name))
                {
                    warn(document, section.Line, "未识别的大厅控件 [" + section.Name + "]，已忽略");
                    continue;
                }

                var element = new LobbyLayoutElement();
                foreach (var pair in section.Fields)
                {
                    var field = pair.Value;
                    string value = field.Value;
                    string key = pair.Key.ToLowerInvariant();
                    switch (key)
                    {
                        case "anchor":
                            if (Enum.TryParse(value, true, out LayoutAnchor anchor) && Names.Equals(anchor.ToString(), value))
                                element.Anchor = anchor;
                            else Invalid("须填写有效的锚点");
                            break;
                        case "x": element.X = Percent(false); break;
                        case "y": element.Y = Percent(false); break;
                        case "w": element.W = Percent(true); break;
                        case "h": element.H = Percent(true); break;
                        case "fontsize": element.FontSize = Percent(true); break;
                        case "visible":
                            if (!bool.TryParse(value, out bool visible)) Invalid("须写 true 或 false");
                            else if (Names.Equals(name, ReadButton) && !visible)
                                warn(document, field.Line, "[" + section.Name + "] 读取按钮必须可见，已恢复显示");
                            else element.Visible = visible;
                            break;
                        case "text": element.Text = value; break;
                        case "textcolor": element.TextColor = ReadColor(); break;
                        case "color": element.Color = ReadColor(); break;
                        case "image":
                            if (string.IsNullOrWhiteSpace(value)) break;
                            try
                            {
                                // The UI package is rooted at ui/; the spec also permits the ui/ prefix.
                                string relative = value.Replace('\\', '/');
                                if (relative.StartsWith("ui/", StringComparison.OrdinalIgnoreCase)) relative = relative.Substring(3);
                                if (string.IsNullOrWhiteSpace(relative)) Invalid("须指向包内图片文件");
                                else element.ImagePath = imagePath(new CnsDocument.Field(relative, field.Line));
                            }
                            catch (PackReadException exception) { Invalid(exception.Message); }
                            break;
                        default:
                            warn(document, field.Line, "[" + section.Name + "] 未识别的字段 " + pair.Key + "，已忽略");
                            break;
                    }

                    void Invalid(string cause) =>
                        warn(document, field.Line, "[" + section.Name + "] " + pair.Key + " " + cause + "，已回退");

                    float? Percent(bool positive)
                    {
                        bool number = float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float amount);
                        if (number && !float.IsNaN(amount) && !float.IsInfinity(amount) && (!positive || amount > 0))
                            return amount;
                        Invalid(positive ? "须写正数百分比" : "须写有效的数字百分比");
                        return null;
                    }

                    Color? ReadColor()
                    {
                        if (TryColor(value, out Color color)) return color;
                        Invalid("须写 #RRGGBB 或 #RRGGBBAA");
                        return null;
                    }
                }

                (forDesktop ? desktop : common)[name] = element;
                if (Names.Equals(name, ReadButton))
                {
                    if (forDesktop) desktopReadLine = section.Line;
                    else commonReadLine = section.Line;
                }
            }

            common.TryGetValue(ReadButton, out var sharedButton);
            desktop.TryGetValue(ReadButton, out var desktopButton);
            ProtectButton(sharedButton, null, "Element", commonReadLine);
            ProtectButton(desktopButton, sharedButton, "Desktop", desktopReadLine);

            var mergedDesktop = new Dictionary<string, LobbyLayoutElement>(Names);
            foreach (var pair in desktop)
            {
                common.TryGetValue(pair.Key, out var basis);
                mergedDesktop.Add(pair.Key, LobbyLayoutElement.Merge(basis, pair.Value));
            }
            return new LayoutData(common, mergedDesktop);

            void ProtectButton(LobbyLayoutElement layer, LobbyLayoutElement basis, string section, int line)
            {
                if (layer == null || !layer.HasBounds) return;
                var value = LobbyLayoutElement.Merge(basis, layer);
                var bounds = LayoutBounds.FromAnchor(value.Anchor ?? LayoutBounds.ReadButtonAnchor,
                    value.X ?? LayoutBounds.ReadButtonX, value.Y ?? LayoutBounds.ReadButtonY,
                    value.W ?? LayoutBounds.ReadButtonW, value.H ?? LayoutBounds.ReadButtonH);
                if (bounds.IsFullyVisible) return;
                layer.ClearBounds();
                warn(document, line, "[" + section + " readButton] 读取按钮超出屏幕，已恢复位置与大小");
            }
        }

        static bool TryColor(string text, out Color color)
        {
            color = default;
            if (string.IsNullOrEmpty(text) || text[0] != '#' || text.Length != 7 && text.Length != 9 ||
                !uint.TryParse(text.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint bits))
                return false;
            if (text.Length == 7) bits = bits << 8 | 255u;
            color = new Color((bits >> 24) / 255f, (bits >> 16 & 255u) / 255f, (bits >> 8 & 255u) / 255f, (bits & 255u) / 255f);
            return true;
        }
    }
}

