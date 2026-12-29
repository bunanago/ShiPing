using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using D=System.Drawing;

namespace ShiPing
{
    internal sealed class ClipBatch
    {
        sealed class Entry
        {
            public string ShotId;
            public string Path;
            public bool OwnedTemp;
        }

        [DllImport("user32.dll")]
        static extern uint GetClipboardSequenceNumber();

        public static readonly ClipBatch Shared = new ClipBatch();
        public static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(60);

        readonly List<Entry> entries = new List<Entry>();
        DateTime lastAddedUtc = DateTime.MinValue;
        uint expectedSequence;
        bool hasActiveSequence;
        ClipToast toast;

        public TimeSpan Window { get; set; }
        public Action OpenMainWindow { get; set; }
        public event EventHandler Changed;

        internal Func<DateTime> Clock { get; set; }
        internal Func<uint> SequenceReader { get; set; }
        internal Action<D.Bitmap> CopySingle { get; set; }
        internal Action<string[]> CopyMulti { get; set; }
        internal bool SuppressToast { get; set; }
        internal string StagingDirectory { get; set; }

        internal ClipToast Toast
        {
            get
            {
                if (toast == null) toast = new ClipToast();
                return toast;
            }
        }

        public int Count { get { return entries.Count; } }

        public string[] Paths
        {
            get
            {
                var copy = new string[entries.Count];
                for (int i = 0; i < entries.Count; i++) copy[i] = entries[i].Path;
                return copy;
            }
        }

        public string[] ShotIds
        {
            get
            {
                var copy = new string[entries.Count];
                for (int i = 0; i < entries.Count; i++) copy[i] = entries[i].ShotId;
                return copy;
            }
        }

        public DateTime LastAddedUtc { get { return lastAddedUtc; } }
        public uint ExpectedSequence { get { return expectedSequence; } }

        public ClipBatch()
        {
            Window = DefaultWindow;
            StagingDirectory = Path.Combine(Path.GetTempPath(), "ShiPing", "ClipBatch");
        }

        DateTime ReadClock()
        {
            Func<DateTime> reader = Clock;
            return reader != null ? reader() : DateTime.UtcNow;
        }

        uint ReadSequence()
        {
            Func<uint> reader = SequenceReader;
            return reader != null ? reader() : GetClipboardSequenceNumber();
        }

        void WriteSingle(D.Bitmap image)
        {
            Action<D.Bitmap> writer = CopySingle;
            if (writer != null) writer(image);
            else Pasteboard.CopyImage(image);
        }

        void WriteMulti(string[] paths)
        {
            Action<string[]> writer = CopyMulti;
            if (writer != null) writer(paths);
            else Pasteboard.CopyFiles(paths);
        }

        bool IsBatchActive(DateTime now)
        {
            if (entries.Count == 0 || !hasActiveSequence || lastAddedUtc == DateTime.MinValue)
                return false;
            TimeSpan elapsed = now - lastAddedUtc;
            if (elapsed < TimeSpan.Zero || elapsed > Window)
                return false;
            return ReadSequence() == expectedSequence;
        }

        void PruneMissingEntries()
        {
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (String.IsNullOrEmpty(entries[i].Path) || !File.Exists(entries[i].Path))
                    entries.RemoveAt(i);
            }
        }

        string ResolvePath(Shot shot, D.Bitmap rendered, bool preferRenderedForEdit, out bool ownedTemp)
        {
            ownedTemp = false;
            if (shot != null && !String.IsNullOrEmpty(shot.Picture))
            {
                if (!preferRenderedForEdit && File.Exists(shot.Picture))
                    return shot.Picture;
                if (preferRenderedForEdit && File.Exists(shot.Picture) && PictureOutput.Owned(shot, shot.Picture))
                    return shot.Picture;
            }
            if (rendered == null)
            {
                if (shot != null && !String.IsNullOrEmpty(shot.Picture) && File.Exists(shot.Picture))
                    return shot.Picture;
                throw new ArgumentNullException("rendered");
            }

            string dir = String.IsNullOrEmpty(StagingDirectory)
                ? Path.Combine(Path.GetTempPath(), "ShiPing", "ClipBatch")
                : StagingDirectory;
            Directory.CreateDirectory(dir);
            string baseName = shot != null && !String.IsNullOrEmpty(shot.FileLabel)
                ? shot.FileLabel
                : "拾屏_" + ReadClock().ToLocalTime().ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            foreach (char invalid in Path.GetInvalidFileNameChars())
                baseName = baseName.Replace(invalid, '_');
            if (baseName.Length > 48) baseName = baseName.Substring(0, 48);
            string filePath = Path.Combine(dir, baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
            Files.Png(filePath, rendered);
            ownedTemp = true;
            return filePath;
        }

        static string DefaultToastText(int count)
        {
            if (count <= 0) return "已重置剪贴板批次";
            if (count == 1) return "已复制到剪贴板";
            return "已连截 " + count.ToString(CultureInfo.InvariantCulture) + " 张 · 可直接粘贴多图";
        }

        public int RecordCapture(Shot shot, D.Bitmap rendered, string customToast = null, bool showToast = true)
        {
            return RecordInternal(shot, rendered, false, customToast, null, showToast);
        }

        public int RecordEdited(Shot shot, D.Bitmap rendered, string customToast = null, bool showToast = true)
        {
            if (rendered == null) throw new ArgumentNullException("rendered");
            return RecordInternal(shot, rendered, true, customToast, "已保存编辑并复制到剪贴板", showToast);
        }

        int RecordInternal(Shot shot, D.Bitmap rendered, bool preferRenderedForEdit, string customToast, string defaultSingleToast, bool showToast)
        {
            if (rendered == null && (shot == null || String.IsNullOrEmpty(shot.Picture) || !File.Exists(shot.Picture)))
                throw new ArgumentNullException("rendered");

            DateTime now = ReadClock();
            bool append = IsBatchActive(now);
            if (append)
            {
                PruneMissingEntries();
                if (entries.Count == 0) append = false;
            }

            bool ownedTemp;
            string path = ResolvePath(shot, rendered, preferRenderedForEdit, out ownedTemp);
            string shotId = shot == null ? null : shot.Id;
            bool updatedExisting = false;
            var nextEntries = append ? new List<Entry>(entries) : new List<Entry>();

            if (!append)
            {
                nextEntries.Add(new Entry { ShotId = shotId, Path = path, OwnedTemp = ownedTemp });
                CopySingleOrLoad(rendered, path);
            }
            else
            {
                int idx = -1;
                if (!String.IsNullOrEmpty(shotId))
                {
                    for (int i = 0; i < nextEntries.Count; i++)
                    {
                        if (String.Equals(nextEntries[i].ShotId, shotId, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                if (idx >= 0)
                {
                    nextEntries[idx] = new Entry { ShotId = shotId, Path = path, OwnedTemp = ownedTemp };
                    updatedExisting = true;
                }
                else
                {
                    nextEntries.Add(new Entry { ShotId = shotId, Path = path, OwnedTemp = ownedTemp });
                }

                if (nextEntries.Count >= 2)
                {
                    var nextPaths = new string[nextEntries.Count];
                    for (int i = 0; i < nextEntries.Count; i++) nextPaths[i] = nextEntries[i].Path;
                    WriteMulti(nextPaths);
                }
                else
                {
                    CopySingleOrLoad(rendered, path);
                }
            }

            entries.Clear();
            entries.AddRange(nextEntries);
            lastAddedUtc = now;
            expectedSequence = ReadSequence();
            hasActiveSequence = true;
            RaiseChanged();

            if (showToast && !SuppressToast)
            {
                string message;
                if (!String.IsNullOrEmpty(customToast))
                    message = customToast;
                else if (updatedExisting && entries.Count >= 2)
                    message = "已更新编辑 · 共 " + entries.Count.ToString(CultureInfo.InvariantCulture) + " 张可直接粘贴";
                else if (entries.Count == 1 && !String.IsNullOrEmpty(defaultSingleToast))
                    message = defaultSingleToast;
                else
                    message = DefaultToastText(entries.Count);
                ShowToastInternal(message, entries.Count);
            }

            return entries.Count;
        }

        void CopySingleOrLoad(D.Bitmap rendered, string path)
        {
            if (rendered != null)
            {
                WriteSingle(rendered);
                return;
            }
            using (var loaded = Pixels.Load(path))
                WriteSingle(loaded);
        }

        public bool KeepLatestOnly(bool showToast = true)
        {
            PruneMissingEntries();
            if (entries.Count == 0)
            {
                Reset(false);
                return false;
            }

            Entry latest = entries[entries.Count - 1];
            entries.Clear();
            entries.Add(latest);

            using (var bmp = Pixels.Load(latest.Path))
                WriteSingle(bmp);

            lastAddedUtc = ReadClock();
            expectedSequence = ReadSequence();
            hasActiveSequence = true;
            RaiseChanged();

            if (showToast && !SuppressToast)
                ShowToastInternal("已仅保留最新 1 张", 1);

            return true;
        }

        public void Reset(bool showToast = false)
        {
            bool changed = entries.Count > 0 || hasActiveSequence;
            entries.Clear();
            lastAddedUtc = DateTime.MinValue;
            expectedSequence = 0;
            hasActiveSequence = false;

            if (changed) RaiseChanged();

            if (showToast && !SuppressToast)
            {
                ShowToastInternal("已开启新批次，下次截图重新计算", 0);
            }
            else if (toast != null && toast.IsToastVisible)
            {
                toast.HideToast();
            }
        }

        public void ShowToast(string message = null)
        {
            if (SuppressToast) return;
            string text = !String.IsNullOrEmpty(message) ? message : DefaultToastText(entries.Count);
            ShowToastInternal(text, entries.Count);
        }

        void ShowToastInternal(string message, int batchCount)
        {
            Toast.ShowMessage(
                message,
                batchCount,
                delegate { SafeToastAction(delegate { KeepLatestOnly(true); }); },
                delegate { SafeToastAction(delegate { Reset(true); }); },
                OpenMainWindow);
        }

        static void SafeToastAction(Action action)
        {
            try { action(); }
            catch (Exception) { }
        }

        public void ApplyTheme()
        {
            if (toast != null) toast.ApplyTheme();
        }

        public void CloseToast()
        {
            if (toast == null) return;
            toast.CloseToast();
            toast = null;
        }

        internal void PurgeStaging(TimeSpan maxAge)
        {
            string dir = StagingDirectory;
            if (String.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            DateTime cutoff = ReadClock() - maxAge;
            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return;
                foreach (string file in Directory.GetFiles(dir, "*.png"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) <= cutoff) File.Delete(file);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void RaiseChanged()
        {
            EventHandler handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }

    internal sealed class ClipToast
    {
        const int WM_MOUSEACTIVATE = 0x0021;
        static readonly IntPtr MA_NOACTIVATE = new IntPtr(3);
        const double ShadowMargin = 10.0;
        const double ScreenEdgeMargin = 16.0;

        Window win;
        HwndSource hwndSource;
        Border card;
        DropShadowEffect shadowEffect;
        Border iconBadge;
        ContentControl iconHost;
        TextBlock messageBlock;
        Button keepLatestBtn;
        Button resetBtn;
        Button openMainBtn;
        Button dismissBtn;
        StackPanel actionRow;
        DispatcherTimer hideTimer;

        Action onKeepLatest;
        Action onReset;
        Action onOpenMain;
        int displayedBatchCount;
        bool mouseInside;

        public TimeSpan Duration { get; set; }
        public bool IsToastVisible { get { return win != null && win.IsVisible; } }
        public string MessageText { get { return messageBlock == null ? "" : messageBlock.Text; } }
        public int DisplayedBatchCount { get { return displayedBatchCount; } }

        internal Window Window { get { return win; } }

        public ClipToast()
        {
            Duration = TimeSpan.FromMilliseconds(3500);
        }

        internal bool HasNoActivateToolTopmostExStyles()
        {
            if (win == null) return false;
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return false;
            long ex = PinNative.GetExStyle(hwnd);
            const long required = PinNative.WS_EX_NOACTIVATE | PinNative.WS_EX_TOOLWINDOW | PinNative.WS_EX_TOPMOST;
            return (ex & required) == required;
        }

        public void ShowMessage(string message, int batchCount, Action keepLatest = null, Action reset = null, Action openMain = null)
        {
            onKeepLatest = keepLatest;
            onReset = reset;
            onOpenMain = openMain;
            displayedBatchCount = Math.Max(0, batchCount);

            EnsureWindow();
            messageBlock.Text = String.IsNullOrEmpty(message) ? "已复制到剪贴板" : message;

            bool multi = displayedBatchCount >= 2;
            keepLatestBtn.Visibility = multi && onKeepLatest != null ? Visibility.Visible : Visibility.Collapsed;
            resetBtn.Visibility = multi && onReset != null ? Visibility.Visible : Visibility.Collapsed;
            openMainBtn.Visibility = onOpenMain != null ? Visibility.Visible : Visibility.Collapsed;
            actionRow.Visibility = (keepLatestBtn.Visibility == Visibility.Visible ||
                                    resetBtn.Visibility == Visibility.Visible ||
                                    openMainBtn.Visibility == Visibility.Visible)
                ? Visibility.Visible
                : Visibility.Collapsed;

            ApplyTheme();
            PositionBottomRight();

            if (!win.IsVisible)
            {
                win.ShowActivated = false;
                win.Show();
            }
            PositionBottomRight();
            ReinforceTopmostNoActivate();

            hideTimer.Interval = Duration > TimeSpan.FromMilliseconds(200) ? Duration : TimeSpan.FromMilliseconds(3500);
            hideTimer.Stop();
            if (!mouseInside) hideTimer.Start();
        }

        public void HideToast()
        {
            if (hideTimer != null) hideTimer.Stop();
            if (win != null && win.IsVisible) win.Hide();
        }

        public void CloseToast()
        {
            if (hideTimer != null)
            {
                hideTimer.Stop();
                hideTimer = null;
            }
            if (hwndSource != null)
            {
                try { hwndSource.RemoveHook(WndProc); } catch (Exception) { }
                hwndSource = null;
            }
            if (win == null) return;
            Window toClose = win;
            win = null;
            card = null;
            shadowEffect = null;
            iconBadge = null;
            iconHost = null;
            messageBlock = null;
            keepLatestBtn = null;
            resetBtn = null;
            openMainBtn = null;
            dismissBtn = null;
            actionRow = null;
            try { toClose.Close(); } catch (Exception) { }
        }

        public void ApplyTheme()
        {
            if (win == null || card == null) return;
            bool night = UI.Night;
            card.Background = UI.Paint(night ? "#F2172231" : "#FAFFFFFF");
            card.BorderBrush = UI.Paint(night ? "#CC345266" : "#CCD0DFE3");
            shadowEffect.Opacity = night ? 0.44 : 0.22;

            iconBadge.Background = UI.Paint(night ? "#2454E3C8" : "#E0F5F0");
            iconHost.Foreground = UI.Paint(night ? "#54E3C8" : "#00786E");
            messageBlock.Foreground = UI.Paint(night ? "#ECF4FA" : "#19343B");

            ApplyPillStyle(keepLatestBtn, true);
            ApplyPillStyle(resetBtn, false);
            ApplyLinkStyle(openMainBtn);
            dismissBtn.Foreground = UI.Paint(night ? "#8CA3B5" : "#688088");
        }

        void EnsureWindow()
        {
            if (win != null) return;

            hideTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = Duration
            };
            hideTimer.Tick += delegate
            {
                hideTimer.Stop();
                if (!mouseInside) HideToast();
            };

            win = new Window
            {
                Title = "拾屏 · 剪贴板提示",
                Owner = null,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                Focusable = false,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.Manual,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true,
                FontFamily = UI.Font
            };
            win.SourceInitialized += OnSourceInitialized;
            win.SizeChanged += delegate
            {
                if (win != null && win.IsVisible) PositionBottomRight();
            };
            win.MouseEnter += delegate
            {
                mouseInside = true;
                if (hideTimer != null) hideTimer.Stop();
            };
            win.MouseLeave += delegate
            {
                mouseInside = false;
                if (hideTimer != null && win != null && win.IsVisible)
                {
                    hideTimer.Stop();
                    hideTimer.Start();
                }
            };
            win.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                HideToast();
            };

            iconHost = new ContentControl
            {
                Content = UI.Symbol("Check", 12),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Focusable = false,
                IsHitTestVisible = false
            };
            iconBadge = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Child = iconHost,
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            messageBlock = new TextBlock
            {
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 280,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            dismissBtn = CreateNoFocusButton(null, "Close", "关闭提示", 22, 22);
            dismissBtn.Margin = new Thickness(8, 0, 0, 0);
            dismissBtn.Click += delegate { HideToast(); };

            var topRow = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(iconBadge, Dock.Left);
            DockPanel.SetDock(dismissBtn, Dock.Right);
            topRow.Children.Add(iconBadge);
            topRow.Children.Add(dismissBtn);
            topRow.Children.Add(messageBlock);

            keepLatestBtn = CreateNoFocusButton("仅保留最新", null, "仅保留最新一张到剪贴板", double.NaN, 24);
            keepLatestBtn.Padding = new Thickness(8, 0, 8, 0);
            keepLatestBtn.Margin = new Thickness(0, 0, 6, 0);
            keepLatestBtn.FontSize = 11.5;
            keepLatestBtn.FontWeight = FontWeights.SemiBold;
            keepLatestBtn.MouseEnter += delegate
            {
                keepLatestBtn.Background = UI.Paint(UI.Night ? "#3854E3C8" : "#C7ECE2");
            };
            keepLatestBtn.MouseLeave += delegate { ApplyPillStyle(keepLatestBtn, true); };
            keepLatestBtn.Click += delegate
            {
                Action cb = onKeepLatest;
                if (cb != null) cb();
            };

            resetBtn = CreateNoFocusButton("新批次", null, "重置连截队列，下次截图重新开始", double.NaN, 24);
            resetBtn.Padding = new Thickness(8, 0, 8, 0);
            resetBtn.Margin = new Thickness(0, 0, 6, 0);
            resetBtn.FontSize = 11.5;
            resetBtn.MouseEnter += delegate
            {
                resetBtn.Background = UI.Paint(UI.Night ? "#314459" : "#DFEAEE");
            };
            resetBtn.MouseLeave += delegate { ApplyPillStyle(resetBtn, false); };
            resetBtn.Click += delegate
            {
                Action cb = onReset;
                if (cb != null) cb();
            };

            openMainBtn = CreateNoFocusButton("主窗口", null, "打开拾屏主窗口", double.NaN, 24);
            openMainBtn.Padding = new Thickness(6, 0, 6, 0);
            openMainBtn.FontSize = 11.5;
            openMainBtn.MouseEnter += delegate
            {
                openMainBtn.Background = UI.Paint(UI.Night ? "#1FB8DCF7" : "#14006E63");
                openMainBtn.Foreground = UI.Paint(UI.Night ? "#68EDD2" : "#00786E");
            };
            openMainBtn.MouseLeave += delegate { ApplyLinkStyle(openMainBtn); };
            openMainBtn.Click += delegate
            {
                HideToast();
                Action cb = onOpenMain;
                if (cb != null) cb();
            };

            actionRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(31, 7, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            actionRow.Children.Add(keepLatestBtn);
            actionRow.Children.Add(resetBtn);
            actionRow.Children.Add(openMainBtn);

            var stack = new StackPanel { Orientation = Orientation.Vertical };
            stack.Children.Add(topRow);
            stack.Children.Add(actionRow);

            shadowEffect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 15.0,
                ShadowDepth = 3.0,
                Direction = 270.0,
                Opacity = 0.36
            };

            card = new Border
            {
                Child = stack,
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9, 10, 9),
                Margin = new Thickness(ShadowMargin),
                MinWidth = 180,
                Effect = shadowEffect
            };

            win.Content = card;
        }

        static Button CreateNoFocusButton(string label, string symbol, string tooltip, double width, double height)
        {
            var btn = new Button
            {
                Height = height,
                MinHeight = 0,
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Focusable = false,
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Transparent,
                Background = Brushes.Transparent,
                Template = CreateToastButtonTemplate()
            };
            if (!double.IsNaN(width)) btn.Width = width;
            if (!String.IsNullOrEmpty(symbol))
                btn.Content = UI.Symbol(symbol, 11);
            else
                btn.Content = new TextBlock
                {
                    Text = label,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
            AutomationProperties.SetName(btn, String.IsNullOrEmpty(label) ? tooltip : label);
            return btn;
        }

        static ControlTemplate CreateToastButtonTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetBinding(FrameworkElement.MarginProperty, new System.Windows.Data.Binding("Padding")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);
            template.VisualTree = border;
            return template;
        }

        static void ApplyPillStyle(Button btn, bool accent)
        {
            if (btn == null) return;
            bool night = UI.Night;
            if (accent)
            {
                btn.Background = UI.Paint(night ? "#2454E3C8" : "#DEF4EE");
                btn.BorderBrush = UI.Paint(night ? "#4D54E3C8" : "#8000786E");
                btn.Foreground = UI.Paint(night ? "#68EDD2" : "#00786E");
            }
            else
            {
                btn.Background = UI.Paint(night ? "#223244" : "#EEF4F6");
                btn.BorderBrush = UI.Paint(night ? "#3A4E64" : "#CDDCE0");
                btn.Foreground = UI.Paint(night ? "#D0DFEC" : "#2D4A53");
            }
        }

        static void ApplyLinkStyle(Button btn)
        {
            if (btn == null) return;
            bool night = UI.Night;
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = Brushes.Transparent;
            btn.Foreground = UI.Paint(night ? "#8FA7BB" : "#5D7680");
        }

        void OnSourceInitialized(object sender, EventArgs e)
        {
            if (win == null) return;
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return;
            hwndSource = HwndSource.FromHwnd(hwnd);
            if (hwndSource != null) hwndSource.AddHook(WndProc);

            long ex = PinNative.GetExStyle(hwnd);
            ex |= PinNative.WS_EX_NOACTIVATE | PinNative.WS_EX_TOOLWINDOW | PinNative.WS_EX_TOPMOST;
            ex &= ~PinNative.WS_EX_APPWINDOW;
            PinNative.SetExStyle(hwnd, ex);
            PinNative.SetWindowPos(hwnd, PinNative.HWND_TOPMOST, 0, 0, 0, 0,
                PinNative.SWP_NOMOVE | PinNative.SWP_NOSIZE | PinNative.SWP_NOACTIVATE |
                PinNative.SWP_NOOWNERZORDER | PinNative.SWP_FRAMECHANGED);
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_MOUSEACTIVATE)
            {
                handled = true;
                return MA_NOACTIVATE;
            }
            return IntPtr.Zero;
        }

        void PositionBottomRight()
        {
            if (win == null || card == null) return;
            card.InvalidateMeasure();
            card.Measure(new Size(420, 260));
            double desiredW = Math.Ceiling(card.DesiredSize.Width);
            double desiredH = Math.Ceiling(card.DesiredSize.Height);
            double w = desiredW > 10 ? desiredW : (win.ActualWidth > 10 ? win.ActualWidth : 240);
            double h = desiredH > 10 ? desiredH : (win.ActualHeight > 10 ? win.ActualHeight : 64);
            Rect work = SystemParameters.WorkArea;
            double left = work.Right - w - ScreenEdgeMargin + ShadowMargin;
            double top = work.Bottom - h - ScreenEdgeMargin + ShadowMargin;
            left = Math.Max(work.Left, Math.Min(Math.Max(work.Left, work.Right - w), left));
            top = Math.Max(work.Top, Math.Min(Math.Max(work.Top, work.Bottom - h), top));
            win.Left = left;
            win.Top = top;
        }

        void ReinforceTopmostNoActivate()
        {
            if (win == null) return;
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return;
            PinNative.SetWindowPos(hwnd, PinNative.HWND_TOPMOST, 0, 0, 0, 0,
                PinNative.SWP_NOMOVE | PinNative.SWP_NOSIZE | PinNative.SWP_NOACTIVATE | PinNative.SWP_NOOWNERZORDER);
        }
    }
}
