using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TimerApp
{
    internal static class NativeMethods
    {
        public const int WM_NCCALCSIZE = 0x0083;
        public const int WM_NCHITTEST = 0x0084;
        public const int WM_NCLBUTTONDOWN = 0x00A1;
        public const int HTCAPTION = 2;
        public const int HTCLIENT = 1;

        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWCP_ROUND = 2;

        public static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);
    }

    internal sealed class WindowSettings
    {
        public int? x { get; set; }
        public int? y { get; set; }
        public bool topMost { get; set; }
        public string theme { get; set; }
    }

    internal sealed class TimerForm : Form
    {
        private readonly string _appDir;
        private readonly string _wwwDir;
        private readonly string _dataPath;
        private readonly string _windowPath;
        private readonly string _userDataDir;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        private WebView2 _webView;
        private NotifyIcon _notifyIcon;
        private WindowSettings _winSettings;
        private bool _isReadyForPositionSave;
        private string _currentTheme = "light";

        public TimerForm(string appDir)
        {
            _appDir = appDir;
            _wwwDir = Path.Combine(appDir, "www");
            _dataPath = Path.Combine(appDir, "data.json");
            _windowPath = Path.Combine(appDir, "window.json");
            _userDataDir = Path.Combine(appDir, ".webview2");

            _winSettings = LoadWindowSettings();
            _currentTheme = _winSettings.theme == "dark" ? "dark" : "light";

            Text = "Трекер времени";
            FormBorderStyle = FormBorderStyle.Sizable;
            ControlBox = false;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            TopMost = _winSettings.topMost;
            BackColor = GetThemeColor(_currentTheme);

            string icoPath = Path.Combine(appDir, "src", "app.ico");
            if (File.Exists(icoPath))
            {
                try { Icon = new Icon(icoPath); } catch { }
            }
            else
            {
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            }

            ApplyInitialSizeAndPosition();
            InitNotifyIcon();
            InitWebView();

            Shown += (s, e) =>
            {
                ApplyDwmEffects();
                _isReadyForPositionSave = true;
            };
            LocationChanged += (s, e) =>
            {
                if (_isReadyForPositionSave && WindowState == FormWindowState.Normal)
                {
                    _winSettings.x = Left;
                    _winSettings.y = Top;
                }
            };
            FormClosing += (s, e) =>
            {
                SaveWindowSettings();
                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                    _notifyIcon = null;
                }
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDwmEffects();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                // Убираем стандартную рамку и заголовок, сохраняя DWM-тень и скруглённые углы Windows 11
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == NativeMethods.WM_NCHITTEST)
            {
                m.Result = (IntPtr)NativeMethods.HTCLIENT;
                return;
            }
            base.WndProc(ref m);
        }

        private void ApplyDwmEffects()
        {
            if (!IsHandleCreated) return;
            try
            {
                int roundPref = NativeMethods.DWMWCP_ROUND;
                NativeMethods.DwmSetWindowAttribute(
                    Handle,
                    NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                    ref roundPref,
                    Marshal.SizeOf(typeof(int))
                );

                int darkMode = _currentTheme == "dark" ? 1 : 0;
                NativeMethods.DwmSetWindowAttribute(
                    Handle,
                    NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
                    ref darkMode,
                    Marshal.SizeOf(typeof(int))
                );

                var margins = new NativeMethods.MARGINS { Left = 0, Right = 0, Top = 1, Bottom = 0 };
                NativeMethods.DwmExtendFrameIntoClientArea(Handle, ref margins);
            }
            catch
            {
                // На старых сборках Windows DWM-атрибут может отсутствовать
            }
        }

        private static Color GetThemeColor(string theme)
        {
            return theme == "dark"
                ? Color.FromArgb(30, 32, 39)
                : Color.FromArgb(237, 234, 228);
        }

        private void ApplyInitialSizeAndPosition()
        {
            float scale = 1.0f;
            using (Graphics g = CreateGraphics())
            {
                scale = g.DpiX / 96.0f;
            }

            int width = (int)Math.Round(420 * scale);
            int height = (int)Math.Round(720 * scale);
            Size = new Size(width, height);
            MinimumSize = Size;
            MaximumSize = Size;

            if (_winSettings.x.HasValue && _winSettings.y.HasValue)
            {
                var candidate = new Rectangle(_winSettings.x.Value, _winSettings.y.Value, width, height);
                if (IsVisibleOnAnyScreen(candidate))
                {
                    Location = new Point(_winSettings.x.Value, _winSettings.y.Value);
                    return;
                }
            }

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(
                wa.Left + (wa.Width - width) / 2,
                wa.Top + (wa.Height - height) / 2
            );
        }

        private static bool IsVisibleOnAnyScreen(Rectangle rect)
        {
            foreach (Screen scr in Screen.AllScreens)
            {
                Rectangle inter = Rectangle.Intersect(scr.WorkingArea, rect);
                if (inter.Width >= 80 && inter.Height >= 80)
                {
                    return true;
                }
            }
            return false;
        }

        private void InitNotifyIcon()
        {
            _notifyIcon = new NotifyIcon
            {
                Icon = Icon ?? SystemIcons.Application,
                Text = "Трекер времени",
                Visible = false
            };
            _notifyIcon.BalloonTipClicked += (s, e) => BringWindowToFront();
            _notifyIcon.BalloonTipClosed += (s, e) =>
            {
                if (_notifyIcon != null) _notifyIcon.Visible = false;
            };
        }

        private async void InitWebView()
        {
            _webView = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = GetThemeColor(_currentTheme)
            };
            Controls.Add(_webView);

            try
            {
                var env = await CoreWebView2Environment.CreateAsync(null, _userDataDir);
                await _webView.EnsureCoreWebView2Async(env);

                var core = _webView.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;

                core.SetVirtualHostNameToFolderMapping(
                    "app.local",
                    _wwwDir,
                    CoreWebView2HostResourceAccessKind.Allow
                );

                core.WebMessageReceived += OnWebMessageReceived;
                core.Navigate("https://app.local/index.html");
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Не удалось инициализировать WebView2:\n" + ex.Message,
                    "Трекер времени",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var msg = _json.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson);
                if (msg == null || !msg.ContainsKey("type")) return;

                string type = Convert.ToString(msg["type"]);
                switch (type)
                {
                    case "ready":
                        SendInitialState();
                        break;

                    case "drag":
                        NativeMethods.ReleaseCapture();
                        NativeMethods.SendMessage(
                            Handle,
                            NativeMethods.WM_NCLBUTTONDOWN,
                            (IntPtr)NativeMethods.HTCAPTION,
                            IntPtr.Zero
                        );
                        break;

                    case "minimize":
                        WindowState = FormWindowState.Minimized;
                        break;

                    case "close":
                        Close();
                        break;

                    case "toggleTopMost":
                        TopMost = !TopMost;
                        _winSettings.topMost = TopMost;
                        SaveWindowSettings();
                        PostToWeb(new Dictionary<string, object>
                        {
                            { "type", "topMostChanged" },
                            { "value", TopMost }
                        });
                        break;

                    case "theme":
                        string theme = msg.ContainsKey("theme") ? Convert.ToString(msg["theme"]) : "light";
                        _currentTheme = theme == "dark" ? "dark" : "light";
                        _winSettings.theme = _currentTheme;
                        BackColor = GetThemeColor(_currentTheme);
                        if (_webView != null) _webView.DefaultBackgroundColor = BackColor;
                        ApplyDwmEffects();
                        SaveWindowSettings();
                        break;

                    case "saveState":
                        if (msg.ContainsKey("state") && msg["state"] != null)
                        {
                            SaveAppState(msg["state"]);
                        }
                        break;

                    case "notify":
                        string title = msg.ContainsKey("title") ? Convert.ToString(msg["title"]) : "Трекер времени";
                        string body = msg.ContainsKey("body") ? Convert.ToString(msg["body"]) : "Таймер завершён.";
                        ShowSystemNotification(title, body);
                        break;
                }
            }
            catch
            {
                // Не роняем окно при некорректном сообщении
            }
        }

        private void SendInitialState()
        {
            object savedState = null;
            if (File.Exists(_dataPath))
            {
                try
                {
                    string raw = File.ReadAllText(_dataPath, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(raw))
                    {
                        savedState = _json.DeserializeObject(raw);
                    }
                }
                catch { }
            }

            PostToWeb(new Dictionary<string, object>
            {
                { "type", "init" },
                { "state", savedState },
                { "topMost", TopMost }
            });
        }

        private void PostToWeb(object payload)
        {
            if (_webView != null && _webView.CoreWebView2 != null)
            {
                _webView.CoreWebView2.PostWebMessageAsJson(_json.Serialize(payload));
            }
        }

        private void SaveAppState(object stateObj)
        {
            try
            {
                string tmp = _dataPath + ".tmp";
                File.WriteAllText(tmp, _json.Serialize(stateObj), new UTF8Encoding(false));
                if (File.Exists(_dataPath)) File.Delete(_dataPath);
                File.Move(tmp, _dataPath);
            }
            catch { }
        }

        private WindowSettings LoadWindowSettings()
        {
            if (File.Exists(_windowPath))
            {
                try
                {
                    string raw = File.ReadAllText(_windowPath, Encoding.UTF8);
                    var parsed = _json.Deserialize<WindowSettings>(raw);
                    if (parsed != null) return parsed;
                }
                catch { }
            }
            return new WindowSettings { theme = "light", topMost = false };
        }

        private void SaveWindowSettings()
        {
            try
            {
                if (WindowState == FormWindowState.Normal)
                {
                    _winSettings.x = Left;
                    _winSettings.y = Top;
                }
                _winSettings.topMost = TopMost;
                _winSettings.theme = _currentTheme;
                File.WriteAllText(_windowPath, _json.Serialize(_winSettings), new UTF8Encoding(false));
            }
            catch { }
        }

        private void ShowSystemNotification(string title, string body)
        {
            if (_notifyIcon == null) return;
            try
            {
                _notifyIcon.Visible = true;
                _notifyIcon.ShowBalloonTip(5000, title, body, ToolTipIcon.None);
            }
            catch { }
        }

        public void BringWindowToFront()
        {
            if (InvokeRequired)
            {
                BeginInvoke((Action)BringWindowToFront);
                return;
            }
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }
            Show();
            bool prevTop = TopMost;
            TopMost = true;
            BringToFront();
            Activate();
            TopMost = prevTop;
        }
    }

    internal static class Program
    {
        private const string MutexName = "Local\\AgyTimerApp_SingleInstance_v1";
        private const string ShowEventName = "Local\\AgyTimerApp_ShowWindow_v1";

        [STAThread]
        private static void Main()
        {
            try
            {
                NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                try { NativeMethods.SetProcessDPIAware(); } catch { }
            }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
            {
                if (!createdNew)
                {
                    // Уже запущен — сигнализируем первому экземпляру вывести окно на передний план
                    showEvent.Set();
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                var form = new TimerForm(appDir);

                var listener = new Thread(() =>
                {
                    while (true)
                    {
                        try
                        {
                            showEvent.WaitOne();
                            if (form.IsDisposed) break;
                            form.BringWindowToFront();
                        }
                        catch
                        {
                            break;
                        }
                    }
                })
                { IsBackground = true };
                listener.Start();

                Application.Run(form);
            }
        }
    }
}
