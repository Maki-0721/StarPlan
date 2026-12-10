using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class SelfTestRun : IDisposable
    {
        const int ThumbWidth = 336, ThumbHeight = 189;
        readonly SelfTestConfig config;
        readonly SelfTestInput input;
        readonly List<Frame> frames = new List<Frame>();
        readonly List<string> cases = new List<string>();
        readonly List<MatchPerformance> performance = new List<MatchPerformance>();
        int passed, failed, skipped;

        sealed class Frame
        {
            internal string Title, Detail, File;
            internal bool Failed;
            internal Texture2D Thumbnail;
        }

        sealed class MatchPerformance
        {
            internal string Map, Quality;
            internal MatchDifficulty Difficulty;
            internal int Width, Height, Frames;
            internal FullScreenMode WindowMode;
            internal float MatchStart, MatchEnd;
            internal double Window, Slowest;
            internal double Average => Frames / Window;
            internal double Minimum => 1 / Slowest;

            internal string Caption => FormattableString.Invariant(
                $"{Map}　7 对 7　{Width}×{Height} {Quality}　平均 {Average:0.00} FPS　最低 {Minimum:0.00} FPS　{Frames} 帧 / {Window:0.00} 秒");
        }

        internal SelfTestRun(SelfTestConfig config)
        {
            this.config = config;
            Directory.CreateDirectory(Path.Combine(config.RunDirectory, "shots"));
            input = new SelfTestInput();
        }

        internal bool Focused => input.Focused;
        internal int Failures => failed;

        internal void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal IEnumerator Wait(Func<bool> ready, string message, float seconds = 10)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (!ready())
            {
                if (Time.realtimeSinceStartupAsDouble >= until) throw new TimeoutException(message);
                yield return null;
            }
        }

        internal IEnumerator Pause(float seconds = .15f)
        {
            yield return new WaitForSecondsRealtime(seconds);
        }

        internal IEnumerator Move(Vector2 at)
        {
            input.Move(at);
            yield return null;
            yield return null;
        }

        internal IEnumerator Click(Vector2 at, bool right = false)
        {
            yield return Move(at);
            input.Button(right, true);
            try { yield return Pause(.055f); }
            finally { input.Release(); }
            yield return null;
        }

        internal IEnumerator Drag(Vector2 from, Vector2 to)
        {
            yield return Move(from);
            input.Button(false, true);
            try
            {
                for (int i = 1; i <= 4; i++) yield return Move(Vector2.Lerp(from, to, i / 4f));
                yield return Pause();
            }
            finally { input.Release(); }
            yield return null;
        }

        internal IEnumerator Key(KeyCode key) => Hold(key, .065f);

        internal IEnumerator Hold(KeyCode key, float seconds)
        {
            input.Key(key, true);
            try { yield return Pause(seconds); }
            finally { input.Release(); }
            yield return null;
        }

        internal IEnumerator Hold(KeyCode key, IEnumerator action)
        {
            input.Key(key, true);
            try { yield return action; }
            finally { input.Release(); }
            yield return null;
        }

        internal RectTransform FindUi(string name)
        {
            Canvas.ForceUpdateCanvases();
            var matches = Object.FindObjectsOfType<RectTransform>()
                .Where(rect => rect.name == name && rect.gameObject.activeInHierarchy);
            return matches.FirstOrDefault(rect => rect.GetComponent<Button>()?.interactable == true)
                ?? matches.FirstOrDefault();
        }

        internal Vector2 Ui(string name)
        {
            var rect = FindUi(name);
            Require(rect, "找不到可见控件：" + name);
            return ScreenCenter(rect);
        }

        internal static Vector2 ScreenCenter(RectTransform rect)
        {
            var canvas = rect.GetComponentInParent<Canvas>();
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
        }

        internal IEnumerator ScrollTo(RectTransform rect)
        {
            var scroll = rect.GetComponentInParent<ScrollRect>();
            if (scroll && scroll.vertical && scroll.viewport && scroll.content)
            {
                Canvas.ForceUpdateCanvases();
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, rect);
                if (!scroll.viewport.rect.Contains(bounds.center))
                {
                    scroll.StopMovement();
                    float delta = scroll.viewport.rect.center.y - bounds.center.y;
                    scroll.content.anchoredPosition += Vector2.up * delta;
                    yield return null;
                    Canvas.ForceUpdateCanvases();
                }
            }
        }

        internal IEnumerator Case(string title, IEnumerator action)
        {
            int first = frames.Count;
            Exception error = null;
            yield return Guard(action, ex => error = ex);
            if (error != null)
            {
                input.Release();
                RecordFailure(title, error);
                yield return Capture(title, error.Message, true);
                yield break;
            }
            if (frames.Count == first) yield return Shot(title);
            passed++;
            cases.Add("PASS\t" + Field(title) + "\t" + (first + 1) + "–" + frames.Count);
            Debug.Log("[SelfTest] PASS " + title);
        }

        internal void Skip(string title, string explanation)
        {
            skipped++;
            cases.Add("SKIP\t" + Field(title) + "\t" + Field(explanation));
            Debug.Log("[SelfTest] SKIP " + title + " · " + explanation);
        }

        internal void RecordFailure(string title, Exception error)
        {
            failed++;
            cases.Add("FAIL\t" + Field(title) + "\t" + Field(error.Message));
            Debug.LogWarning("[SelfTest] FAIL " + title + " · " + error);
        }

        internal IEnumerator Shot(string title, string detail = null) => Capture(title, detail, false);

        internal IEnumerator MeasureMatchFrames(MatchSession session, MatchDifficulty difficulty, float seconds,
            Func<bool> activeMatch)
        {
            var frameEnd = new WaitForEndOfFrame();
            yield return frameEnd;
            int quality = QualitySettings.GetQualityLevel();
            var sample = new MatchPerformance
            {
                Map = session.Map.Name, Difficulty = difficulty, Quality = QualitySettings.names[quality],
                Width = Screen.width, Height = Screen.height, WindowMode = Screen.fullScreenMode,
                MatchStart = session.TimeSeconds
            };

            double begin = Time.realtimeSinceStartupAsDouble;
            double previous = begin;
            do
            {
                yield return frameEnd;
                double now = Time.realtimeSinceStartupAsDouble;
                Require(activeMatch() && Application.isFocused && Time.timeScale == 1,
                    "采样期间对局保持运行，游戏窗口保持前台。");
                Require(Screen.width == sample.Width && Screen.height == sample.Height &&
                    Screen.fullScreenMode == sample.WindowMode && QualitySettings.GetQualityLevel() == quality &&
                    Application.targetFrameRate == -1 && QualitySettings.vSyncCount == 0,
                    "采样期间分辨率、画质和帧率设置保持固定。");
                sample.Frames++;
                sample.Slowest = Math.Max(sample.Slowest, now - previous);
                sample.Window = now - begin;
                previous = now;
            }
            while (sample.Window < seconds);

            sample.MatchEnd = session.TimeSeconds;
            performance.Add(sample);
            Debug.Log("[SelfTest] " + sample.Caption);
            yield return Shot(sample.Map + " · 7 对 7 帧率", sample.Caption + "。首波自然出生后，同条件在中路己方侧采样。");
        }

        IEnumerator Capture(string title, string detail, bool error)
        {
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            if (!shot) throw new InvalidOperationException("无法截取游戏画面。");
            try
            {
                int number = frames.Count + 1;
                string file = "shots/" + number.ToString("D3") + ".png";
                File.WriteAllBytes(Path.Combine(config.RunDirectory, file), shot.EncodeToPNG());
                frames.Add(new Frame
                {
                    Title = title,
                    Detail = detail,
                    File = file,
                    Failed = error,
                    Thumbnail = Resize(shot, ThumbWidth, ThumbHeight)
                });
            }
            finally { Object.Destroy(shot); }
        }

        static Texture2D Resize(Texture source, int width, int height)
        {
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            try
            {
                Graphics.Blit(source, target);
                return Readback(target);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        static Texture2D Readback(RenderTexture from)
        {
            RenderTexture.active = from;
            var result = new Texture2D(from.width, from.height, TextureFormat.RGB24, false);
            result.ReadPixels(new Rect(0, 0, from.width, from.height), 0, 0);
            result.Apply(false);
            return result;
        }

        internal void Finish()
        {
            string score = $"通过 {passed}    失败 {failed}    跳过 {skipped}    截图 {frames.Count}";
            var summary = new StringBuilder("星计划 " + Application.version + " 一键自检\n" + score + "\n\n");
            summary.AppendLine("用例结果\t用例\t截图或原因");
            foreach (string line in cases) summary.AppendLine(line);
            summary.AppendLine().AppendLine("编号\t结果\t标题\t说明\t截图");
            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                summary.AppendLine($"{i + 1:D3}\t{(frame.Failed ? "FAIL" : "OK")}\t{Field(frame.Title)}\t{Field(frame.Detail)}\t{frame.File}");
            }
            if (performance.Count != 0)
            {
                summary.AppendLine().AppendLine("7 对 7 帧率采样\t首波自然出生后约 2 秒，从中路己方侧观察；关闭垂直同步、帧率不限，采样窗内无输入、暂停或截图。");
                summary.AppendLine("平均 FPS = 帧数 / 实测秒数；最低 FPS = 最慢单帧间隔的倒数。");
                summary.AppendLine("CPU\t" + Field(SystemInfo.processorType) + "\tGPU\t" + Field(SystemInfo.graphicsDeviceName));
                summary.AppendLine("地图\t分辨率\t窗口模式\t画质\t难度\t对局起点(秒)\t对局终点(秒)\t实测窗(秒)\t帧数\t平均FPS\t最低FPS\t最慢帧(毫秒)");
                foreach (var sample in performance)
                    summary.AppendLine(FormattableString.Invariant(
                        $"{Field(sample.Map)}\t{sample.Width}×{sample.Height}\t{sample.WindowMode}\t{sample.Quality}\t{sample.Difficulty}\t{sample.MatchStart:0.00}\t{sample.MatchEnd:0.00}\t{sample.Window:0.000}\t{sample.Frames}\t{sample.Average:0.00}\t{sample.Minimum:0.00}\t{sample.Slowest * 1000:0.00}"));
            }
            File.WriteAllText(Path.Combine(config.RunDirectory, "results.tsv"), summary.ToString(), Encoding.UTF8);
            if (frames.Count != 0) BuildOverview(score);
            File.WriteAllText(Path.Combine(Directory.GetParent(config.RunDirectory).FullName, "latest.txt"),
                Path.GetFileName(config.RunDirectory) + Environment.NewLine, Encoding.UTF8);
            Debug.Log("[SelfTest] " + score + " · " + config.RunDirectory);
        }

        void BuildOverview(string score)
        {
            const int margin = 20, gap = 14;
            int header = 86 + performance.Count * 24;
            const int tileHeight = ThumbHeight + 39, layer = 31;
            // Widen the overview for combined local/official runs before approaching the GPU height limit.
            int columns = Math.Max(4, (frames.Count + 23) / 24);
            int rows = (frames.Count + columns - 1) / columns;
            int width = margin * 2 + (ThumbWidth + gap) * columns - gap;
            int height = header + (tileHeight + gap) * rows + margin;
            Require(width <= SystemInfo.maxTextureSize && height <= SystemInfo.maxTextureSize, "截图总览超过显卡尺寸上限。");
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var plane = new GameObject("Self-test overview", typeof(RectTransform), typeof(Canvas)) { layer = layer };
            var cameraNode = new GameObject("Self-test overview camera", typeof(Camera));
            try
            {
                var origin = new Vector3(90000, 90000, 0);
                var canvas = plane.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                var root = plane.GetComponent<RectTransform>();
                root.position = origin;
                root.sizeDelta = new Vector2(width, height);
                var camera = cameraNode.GetComponent<Camera>();
                camera.enabled = false;
                camera.transform.position = origin + Vector3.back * 100;
                camera.cullingMask = 1 << layer;
                camera.orthographic = true;
                camera.orthographicSize = height * .5f;
                camera.nearClipPlane = .1f;
                camera.farClipPlane = 200;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color32(13, 16, 32, 255);
                camera.targetTexture = target;

                Label(root, "星计划 " + Application.version + "   一键自检", margin, 4, width - margin * 2, 45, 25, StarTheme.Title)
                    .verticalOverflow = VerticalWrapMode.Overflow;
                Label(root, score, margin, 49, width - margin * 2, 28, 18, StarTheme.Ink);
                for (int i = 0; i < performance.Count; i++)
                    Label(root, performance[i].Caption, margin, 79 + i * 24, width - margin * 2, 24, 16, StarTheme.Ink);
                for (int i = 0; i < frames.Count; i++)
                {
                    var frame = frames[i];
                    int x = margin + i % columns * (ThumbWidth + gap);
                    int top = header + i / columns * (tileHeight + gap);
                    Tile(root, x, top, ThumbWidth, ThumbHeight).gameObject.AddComponent<RawImage>().texture = frame.Thumbnail;
                    Color ink = frame.Failed ? new Color32(255, 125, 131, 255) : StarTheme.Title;
                    Label(root, $"{i + 1:D3}  {frame.Title}", x, top + ThumbHeight, ThumbWidth, 39, 17, ink);
                }
                Canvas.ForceUpdateCanvases();
                camera.Render();
                var image = Readback(target);
                try { File.WriteAllBytes(Path.Combine(config.RunDirectory, "overview.png"), image.EncodeToPNG()); }
                finally { Object.Destroy(image); }
                camera.targetTexture = null;
            }
            finally
            {
                Object.Destroy(plane);
                Object.Destroy(cameraNode);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        static RectTransform Tile(RectTransform root, int left, int top, int width, int height)
        {
            var node = new GameObject("Evidence", typeof(RectTransform)) { layer = root.gameObject.layer };
            var area = node.GetComponent<RectTransform>();
            area.SetParent(root, false);
            area.anchorMin = area.anchorMax = area.pivot = new Vector2(0, 1);
            area.anchoredPosition = new Vector2(left, -top);
            area.sizeDelta = new Vector2(width, height);
            return area;
        }

        static Text Label(RectTransform root, string value, int x, int y, int width, int height, int size, Color ink)
        {
            var label = Tile(root, x, y, width, height).gameObject.AddComponent<Text>();
            label.font = StarTheme.BodyFont;
            label.fontSize = size;
            label.color = ink;
            label.alignment = TextAnchor.MiddleLeft;
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.text = value;
            return label;
        }

        static string Field(string value) => (value ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        internal static IEnumerator Guard(IEnumerator routine, Action<Exception> onError)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            try
            {
                while (stack.Count != 0)
                {
                    var current = stack.Peek();
                    object next;
                    try
                    {
                        if (!current.MoveNext())
                        {
                            (stack.Pop() as IDisposable)?.Dispose();
                            continue;
                        }
                        next = current.Current;
                    }
                    catch (Exception error) { onError(error); break; }

                    if (next is IEnumerator nested && !(next is CustomYieldInstruction)) stack.Push(nested);
                    else yield return next;
                }
            }
            finally
            {
                while (stack.Count != 0) (stack.Pop() as IDisposable)?.Dispose();
            }
        }

        public void Dispose()
        {
            input.Dispose();
            foreach (var frame in frames) if (frame.Thumbnail) Object.Destroy(frame.Thumbnail);
        }
    }
}
