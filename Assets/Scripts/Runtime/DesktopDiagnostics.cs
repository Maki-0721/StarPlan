using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace StarPlan
{
    internal sealed class DesktopDiagnostics : MonoBehaviour
    {
        const string Closed = "[Session] normal exit";
        static readonly object FileGate = new object();

        sealed class Incident
        {
            internal readonly string Message, LogPath;
            internal Incident(string message, string logPath) { Message = message; LogPath = logPath; }
        }

        StreamWriter writer;
        string logPath;
        Incident pending;
        RectTransform alert;
        Text detail;
        string shownPath;
        bool finished;

        internal static string ApplicationDirectory => Path.GetDirectoryName(Application.dataPath);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Begin()
        {
            var owner = new GameObject("Star Plan diagnostics");
            DontDestroyOnLoad(owner);
            owner.AddComponent<DesktopDiagnostics>().Initialize();
        }

        void Initialize()
        {
            string folder = Path.Combine(ApplicationDirectory, "logs");
            try
            {
                Directory.CreateDirectory(folder);
                var previous = Logs(folder).FirstOrDefault();
                if (previous != null && EndedUnexpectedly(previous))
                    pending = new Incident("上次运行在写完日志前结束。", previous);

                int processId;
                using (var process = Process.GetCurrentProcess()) processId = process.Id;
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                logPath = Path.Combine(folder, $"StarPlan-{stamp}-{processId}.log");
                writer = new StreamWriter(new FileStream(logPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                { AutoFlush = true };
                writer.WriteLine("[Session] StarPlan " + Application.version + " started");
                writer.WriteLine("[Windows] " + SystemInfo.operatingSystem + " / " + SystemInfo.graphicsDeviceName);
                foreach (string old in Logs(folder).Skip(5))
                {
                    try { File.Delete(old); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogWarning("[StarPlan] 无法写入 exe 旁边的日志：" + error.Message);
            }

            Application.logMessageReceivedThreaded += OnLog;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
            TaskScheduler.UnobservedTaskException += OnUnobserved;
        }

        static string[] Logs(string folder) => Directory.GetFiles(folder, "StarPlan-*.log")
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToArray();

        static bool EndedUnexpectedly(string previous)
        {
            try
            {
                using var stream = new FileStream(previous, FileMode.Open, FileAccess.Read, FileShare.None);
                long start = Math.Max(0, stream.Length - 4096);
                stream.Seek(start, SeekOrigin.Begin);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd().IndexOf(Closed, StringComparison.Ordinal) < 0;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        void OnLog(string message, string stack, LogType type)
        {
            Record(type.ToString(), message, stack);
            if (type == LogType.Exception) Notice(message);
        }

        void OnUnhandled(object sender, UnhandledExceptionEventArgs error)
        {
            string message = error.ExceptionObject?.ToString() ?? "未捕获的错误";
            Record("Unhandled", message, "");
            Notice(message);
        }

        void OnUnobserved(object sender, UnobservedTaskExceptionEventArgs error)
        {
            Record("Task exception", error.Exception.ToString(), "");
            Notice(error.Exception.GetBaseException().Message);
            error.SetObserved();
        }

        void Record(string level, string message, string stack)
        {
            lock (FileGate)
            {
                if (writer == null) return;
                try
                {
                    writer.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) +
                        " [" + level + "] " + message);
                    if (!string.IsNullOrEmpty(stack)) writer.WriteLine(stack.TrimEnd());
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
        }

        void Notice(string message)
        {
            var incident = new Incident(message, logPath);
            Interlocked.CompareExchange(ref pending, incident, null);
        }

        void Update()
        {
            if (alert && alert.gameObject.activeSelf) return;
            var incident = Interlocked.Exchange(ref pending, null);
            if (incident == null) return;
            if (!alert) BuildAlert();
            shownPath = incident.LogPath;
            string oneLine = incident.Message?.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() ?? "程序遇到一个错误。";
            if (oneLine.Length > 165) oneLine = oneLine.Substring(0, 165) + "…";
            detail.text = oneLine + "\n\n日志位置\n" + (shownPath ?? Path.Combine(ApplicationDirectory, "logs"));
            alert.gameObject.SetActive(true);
        }

        void BuildAlert()
        {
            if (!EventSystem.current)
                new GameObject("Diagnostic input", typeof(EventSystem), typeof(StandaloneInputModule))
                    .transform.SetParent(transform, false);
            var canvasObject = new GameObject("Star Plan problem overlay", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.sortingOrder = short.MaxValue - 12;
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            alert = canvasObject.GetComponent<RectTransform>();
            alert.gameObject.AddComponent<Image>().color = new Color32(7, 10, 28, 190);
            var board = StarTheme.Node(alert, "错误提示", .233f, .268f, .767f, .733f);
            StarTheme.PanelImage(board, StarTheme.SolidPanel);
            StarTheme.Corners(board);
            StarTheme.Star(StarTheme.Square(StarTheme.Node(board, "Signal star", .064f, .081f, .149f, .219f)));
            Label(board, "运行提示", .162f, .079f, .936f, .226f, 38, true, StarTheme.Title);
            detail = Label(board, "", .069f, .274f, .934f, .698f, 22, false, StarTheme.Ink);
            detail.alignment = TextAnchor.UpperLeft;
            detail.horizontalOverflow = HorizontalWrapMode.Wrap;
            Button(board, "打开日志目录", .061f, .748f, .309f, .897f, OpenLogs, false);
            Button(board, "关闭提示", .777f, .748f, .939f, .897f,
                () => { Interlocked.Exchange(ref pending, null); alert.gameObject.SetActive(false); }, true);
        }

        void OpenLogs()
        {
            string folder = string.IsNullOrEmpty(shownPath) ? Path.Combine(ApplicationDirectory, "logs") : Path.GetDirectoryName(shownPath);
            if (Directory.Exists(folder)) Application.OpenURL(new Uri(folder + Path.DirectorySeparatorChar).AbsoluteUri);
        }

        static Text Label(RectTransform parent, string text, float left, float top,
            float right, float bottom, int size, bool heading, Color color)
        {
            var label = StarTheme.Node(parent, "Text", left, top, right, bottom).gameObject.AddComponent<Text>();
            label.text = text;
            label.font = heading ? StarTheme.TitleFont : StarTheme.BodyFont;
            label.fontSize = size;
            label.color = color;
            label.alignment = TextAnchor.MiddleLeft;
            label.raycastTarget = false;
            label.supportRichText = false;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        static void Button(RectTransform parent, string text, float left, float top, float right, float bottom, Action callback, bool primary)
        {
            var area = StarTheme.Node(parent, text, left, top, right, bottom);
            var fill = StarTheme.PanelImage(area, primary ? StarTheme.Gold : StarTheme.Panel);
            fill.raycastTarget = true;
            var button = area.gameObject.AddComponent<Button>();
            button.targetGraphic = fill;
            button.onClick.AddListener(() => callback());
            Label(area, text, 0, 0, 1, 1, 22, false, primary ? StarTheme.Space : StarTheme.Ink)
                .alignment = TextAnchor.MiddleCenter;
        }

        void OnApplicationQuit() => Close(true);
        void OnDestroy() => Close(false);

        void Close(bool normal)
        {
            if (finished) return;
            finished = true;
            Application.logMessageReceivedThreaded -= OnLog;
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
            lock (FileGate)
            {
                if (writer == null) return;
                try { if (normal) writer.WriteLine(Closed); }
                catch (IOException) { }
                finally { writer.Dispose(); writer = null; }
            }
        }
    }
}
