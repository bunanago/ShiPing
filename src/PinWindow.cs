using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using D=System.Drawing;
using Forms=System.Windows.Forms;

namespace ShiPing
{
    internal enum PinResizeHandle
    {
        None,
        Left,
        Right,
        Top,
        Bottom,
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight
    }

    internal static class PinNative
    {
        internal const int GWL_EXSTYLE = -20;
        internal const long WS_EX_TOPMOST = 0x00000008L;
        internal const long WS_EX_TRANSPARENT = 0x00000020L;
        internal const long WS_EX_TOOLWINDOW = 0x00000080L;
        internal const long WS_EX_APPWINDOW = 0x00040000L;
        internal const long WS_EX_NOACTIVATE = 0x08000000L;

        internal static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        internal static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        internal const uint SWP_NOSIZE = 0x0001u;
        internal const uint SWP_NOMOVE = 0x0002u;
        internal const uint SWP_NOZORDER = 0x0004u;
        internal const uint SWP_NOACTIVATE = 0x0010u;
        internal const uint SWP_FRAMECHANGED = 0x0020u;
        internal const uint SWP_NOOWNERZORDER = 0x0200u;

        internal const uint EVENT_SYSTEM_FOREGROUND = 0x0003u;
        internal const uint WINEVENT_OUTOFCONTEXT = 0x0000u;

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        internal delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
        static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
        static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
        static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
        static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        internal static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        internal static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        static extern int DwmFlush();

        internal static void TryDwmFlush()
        {
            try { DwmFlush(); }
            catch (Exception) { }
        }

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        static extern uint GetDpiForSystem();

        [DllImport("user32.dll")]
        internal static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        internal static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        internal static long GetExStyle(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return 0L;
            return IntPtr.Size == 8
                ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64()
                : (long)GetWindowLong32(hwnd, GWL_EXSTYLE);
        }

        internal static void SetExStyle(IntPtr hwnd, long exStyle)
        {
            if (hwnd == IntPtr.Zero) return;
            if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
            else SetWindowLong32(hwnd, GWL_EXSTYLE, unchecked((int)exStyle));
        }

        internal static double SystemDpiScale()
        {
            try
            {
                uint dpi = GetDpiForSystem();
                if (dpi >= 48u && dpi <= 960u) return dpi / 96.0;
            }
            catch (Exception) { }
            return 1.0;
        }

        internal static Point CursorPositionDip()
        {
            POINT pt;
            if (!GetCursorPos(out pt))
            {
                var p = Forms.Cursor.Position;
                pt.X = p.X;
                pt.Y = p.Y;
            }
            return ScreenPixelsToDip(pt.X, pt.Y);
        }

        internal static Point ScreenPixelsToDip(int pixelX, int pixelY)
        {
            double scale = SystemDpiScale();
            return new Point(pixelX / scale, pixelY / scale);
        }

        internal static D.Point DipToScreenPixels(Point dip)
        {
            double scale = SystemDpiScale();
            return new D.Point((int)Math.Round(dip.X * scale), (int)Math.Round(dip.Y * scale));
        }

        internal static Rect VirtualScreenDip()
        {
            double left = SystemParameters.VirtualScreenLeft;
            double top = SystemParameters.VirtualScreenTop;
            double width = SystemParameters.VirtualScreenWidth;
            double height = SystemParameters.VirtualScreenHeight;
            if (width <= 0 || height <= 0)
            {
                double scale = SystemDpiScale();
                var vs = Forms.SystemInformation.VirtualScreen;
                return new Rect(vs.Left / scale, vs.Top / scale, Math.Max(320, vs.Width / scale), Math.Max(240, vs.Height / scale));
            }
            return new Rect(left, top, width, height);
        }

        internal static Rect WorkAreaDipForScreenPoint(Point screenDip)
        {
            double scale = SystemDpiScale();
            var px = DipToScreenPixels(screenDip);
            D.Rectangle wa;
            try
            {
                wa = Forms.Screen.FromPoint(px).WorkingArea;
            }
            catch (Exception)
            {
                return SystemParameters.WorkArea;
            }
            if (wa.Width <= 0 || wa.Height <= 0) return SystemParameters.WorkArea;
            return new Rect(wa.Left / scale, wa.Top / scale, wa.Width / scale, wa.Height / scale);
        }

        internal static bool IsSameProcessTopmost(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid != (uint)Process.GetCurrentProcess().Id) return false;
            return (GetExStyle(hwnd) & WS_EX_TOPMOST) != 0;
        }
    }

    internal sealed class PinWindow : Window
    {
        const double ShadowMargin = 10.0;
        const double OuterBorderThickness = 1.0;
        const double InnerBorderThickness = 1.0;
        const double FrameInset = ShadowMargin + OuterBorderThickness + InnerBorderThickness;
        const double TotalChrome = FrameInset * 2.0;
        const double OuterGrabPadding = 4.0;
        const double EdgeGrabInner = 6.0;
        const double CornerGrabSize = 14.0;
        const double MinShortSideDip = 64.0;
        const double MinScaleFloor = 0.15;
        const double MaxScaleCeiling = 4.0;
        const double MinReachableDip = 48.0;

        readonly PinManager manager;
        readonly double baseWidthDip;
        readonly double baseHeightDip;
        readonly double aspectRatio;

        readonly Grid rootGrid;
        readonly Border hitSurface;
        readonly Border outerFrame;
        readonly Border innerFrame;
        readonly Grid imageHost;
        readonly Image imageView;
        readonly DropShadowEffect shadowEffect;
        readonly Border hoverBar;
        readonly Button resetButton;
        readonly Border hoverDivider;
        readonly Button closeButton;
        readonly Canvas cornerGrip;
        readonly Path cornerGripShadow;
        readonly Path cornerGripStroke;
        readonly Border zoomBadge;
        readonly TextBlock zoomBadgeText;
        readonly DispatcherTimer zoomBadgeTimer;

        bool topmostPaused;
        bool hiddenForCapture;
        bool wasVisibleBeforeCapture;
        double savedCaptureLeft;
        double savedCaptureTop;
        double savedCaptureWidth;
        double savedCaptureHeight;
        double savedCaptureScale;
        bool hoverVisualVisible;
        bool previewOverlayPinned;
        bool isContextMenuOpen;
        ContextMenu activeContextMenu;
        bool isMoving;
        bool isResizing;
        PinResizeHandle activeHandle = PinResizeHandle.None;
        Point dragStartScreenDip;
        PinNative.POINT dragStartCursorPx;
        double dragStartLeft;
        double dragStartTop;
        double dragStartWinW;
        double dragStartWinH;
        double dragStartImageW;
        double dragStartImageH;

        public string PinId { get; private set; }
        public string ShotId { get; private set; }
        public string ImageTitle { get; private set; }
        public BitmapSource SourceImage { get; private set; }
        public double CurrentScale { get; private set; }
        public double ImageDisplayWidth { get; private set; }
        public double ImageDisplayHeight { get; private set; }
        public bool IsClosed { get; private set; }
        public bool IsHiddenForCapture { get { return hiddenForCapture; } }
        internal bool IsContextMenuOpen { get { return isContextMenuOpen; } }

        public double MinScale
        {
            get
            {
                double shortSide = Math.Max(1.0, Math.Min(baseWidthDip, baseHeightDip));
                double bySize = Math.Min(1.0, MinShortSideDip / shortSide);
                return Math.Max(MinScaleFloor, bySize);
            }
        }

        public double MaxScale
        {
            get
            {
                Rect vs = PinNative.VirtualScreenDip();
                double maxW = Math.Max(MinShortSideDip, vs.Width - TotalChrome);
                double maxH = Math.Max(MinShortSideDip, vs.Height - TotalChrome);
                double byScreen = Math.Min(maxW / Math.Max(1.0, baseWidthDip), maxH / Math.Max(1.0, baseHeightDip));
                return Math.Max(MinScale, Math.Min(MaxScaleCeiling, byScreen));
            }
        }

        internal PinWindow(PinManager ownerManager, BitmapSource frozenImage, string title, string shotId)
        {
            if (frozenImage == null) throw new ArgumentNullException("frozenImage");
            manager = ownerManager;
            PinId = Guid.NewGuid().ToString("N");
            ShotId = shotId;
            ImageTitle = String.IsNullOrEmpty(title) ? "置顶截图" : title;
            SourceImage = PinManager.FreezeCopy(frozenImage);

            double dpiScale = PinNative.SystemDpiScale();
            baseWidthDip = Math.Max(1.0, SourceImage.PixelWidth / dpiScale);
            baseHeightDip = Math.Max(1.0, SourceImage.PixelHeight / dpiScale);
            aspectRatio = baseWidthDip / baseHeightDip;

            Title = ImageTitle + " · 置顶 · 拾屏";
            Owner = null;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = UI.Font;

            shadowEffect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 14.0,
                ShadowDepth = 3.0,
                Direction = 270.0,
                Opacity = 0.36
            };

            rootGrid = new Grid
            {
                Background = null,
                ClipToBounds = false
            };

            // Nearly-invisible 1-alpha halo extending slightly outside the image border so edge/corner resize is effortless on layered windows.
            hitSurface = new Border
            {
                Margin = new Thickness(Math.Max(0.0, ShadowMargin - OuterGrabPadding)),
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                CornerRadius = new CornerRadius(5)
            };

            imageView = new Image
            {
                Source = SourceImage,
                Stretch = Stretch.Fill,
                SnapsToDevicePixels = true,
                UseLayoutRounding = true
            };
            RenderOptions.SetBitmapScalingMode(imageView, BitmapScalingMode.HighQuality);

            // Corner grip visual indicator (bottom-right, visible on hover).
            cornerGrip = new Canvas
            {
                Width = 14,
                Height = 14,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 3, 3),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            var gripGeo = Geometry.Parse("M 4,12 L 12,4 M 8.5,12 L 12,8.5");
            gripGeo.Freeze();
            cornerGripShadow = new Path
            {
                Data = gripGeo,
                StrokeThickness = 2.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            cornerGripStroke = new Path
            {
                Data = gripGeo,
                StrokeThickness = 1.35,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            cornerGrip.Children.Add(cornerGripShadow);
            cornerGrip.Children.Add(cornerGripStroke);

            // Transient zoom percentage badge.
            zoomBadgeText = new TextBlock
            {
                Text = "100%",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            zoomBadge = new Border
            {
                Child = zoomBadgeText,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(8, 0, 0, 8),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            Panel.SetZIndex(zoomBadge, 15);

            // Compact top-right hover overlay bar: [1:1] | [×]
            resetButton = CreateOverlayButton("1:1", null, "恢复原始大小 (100%)", 30);
            resetButton.FontSize = 11.5;
            resetButton.FontWeight = FontWeights.SemiBold;
            resetButton.Click += delegate { ResetSize(true); };

            hoverDivider = new Border
            {
                Width = 1,
                Height = 14,
                Margin = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            closeButton = CreateOverlayButton(null, "Close", "取消置顶 (Esc)", 24);
            AutomationProperties.SetName(closeButton, "取消置顶");
            closeButton.Click += delegate { ClosePin(); };

            var barStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            barStack.Children.Add(resetButton);
            barStack.Children.Add(hoverDivider);
            barStack.Children.Add(closeButton);

            hoverBar = new Border
            {
                Child = barStack,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3, 2, 3, 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 7, 7, 0),
                Visibility = Visibility.Collapsed
            };
            Panel.SetZIndex(hoverBar, 20);

            imageHost = new Grid
            {
                ClipToBounds = true
            };
            imageHost.Children.Add(imageView);
            imageHost.Children.Add(cornerGrip);
            imageHost.Children.Add(zoomBadge);
            imageHost.Children.Add(hoverBar);

            innerFrame = new Border
            {
                BorderThickness = new Thickness(InnerBorderThickness),
                CornerRadius = new CornerRadius(2),
                Child = imageHost
            };

            outerFrame = new Border
            {
                Margin = new Thickness(ShadowMargin),
                BorderThickness = new Thickness(OuterBorderThickness),
                CornerRadius = new CornerRadius(3),
                Effect = shadowEffect,
                Child = innerFrame
            };

            rootGrid.Children.Add(hitSurface);
            rootGrid.Children.Add(outerFrame);
            Content = rootGrid;

            zoomBadgeTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(1100)
            };
            zoomBadgeTimer.Tick += delegate
            {
                zoomBadgeTimer.Stop();
                if (!previewOverlayPinned) zoomBadge.Visibility = Visibility.Collapsed;
            };

            SourceInitialized += OnWindowSourceInitialized;
            Loaded += delegate { ReinforceTopmost(); };
            ContentRendered += delegate { ReinforceTopmost(); };
            Deactivated += delegate
            {
                if (!IsClosed && !topmostPaused && !isContextMenuOpen)
                {
                    IntPtr fg = PinNative.GetForegroundWindow();
                    if (!PinNative.IsSameProcessTopmost(fg))
                        ReinforceTopmost();
                }
            };
            PreviewKeyDown += OnWindowPreviewKeyDown;
            MouseEnter += delegate { UpdateHoverVisual(true); };
            MouseLeave += delegate
            {
                if (!isMoving && !isResizing)
                {
                    UpdateHoverVisual(false);
                    Cursor = Cursors.Arrow;
                }
            };
            MouseMove += OnWindowMouseMove;
            MouseLeftButtonDown += OnWindowMouseLeftButtonDown;
            MouseLeftButtonUp += OnWindowMouseLeftButtonUp;
            LostMouseCapture += OnWindowLostMouseCapture;
            MouseRightButtonUp += OnWindowMouseRightButtonUp;
            MouseWheel += OnWindowMouseWheel;

            CurrentScale = 1.0;
            ApplyDimensions(1.0);
            ApplyTheme();
        }

        Button CreateOverlayButton(string text, string symbolName, string tooltip, double width)
        {
            var btn = new Button
            {
                Width = width,
                Height = 24,
                MinHeight = 0,
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Focusable = false,
                Template = CreateFlatButtonTemplate()
            };
            if (!String.IsNullOrEmpty(symbolName))
                btn.Content = UI.Symbol(symbolName, 11.5);
            else
                btn.Content = new TextBlock
                {
                    Text = text,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
            if (!String.IsNullOrEmpty(text)) AutomationProperties.SetName(btn, text);
            else if (!String.IsNullOrEmpty(tooltip)) AutomationProperties.SetName(btn, tooltip);

            // Prevent hover bar clicks from falling through to window drag/resize handlers.
            btn.PreviewMouseLeftButtonDown += delegate { /* allow Button to capture & raise Click */ };
            btn.MouseEnter += delegate
            {
                if (btn == closeButton)
                {
                    btn.Background = UI.Paint(UI.Night ? "#48FF5C6C" : "#2CD93848");
                    btn.Foreground = UI.Paint(UI.Night ? "#FF8A95" : "#C62839");
                }
                else
                {
                    btn.Background = UI.Paint(UI.Night ? "#22B8DCF7" : "#18005F56");
                    btn.Foreground = UI.Paint(UI.Night ? "#6CEBD0" : "#00786E");
                }
            };
            btn.MouseLeave += delegate { ApplyOverlayButtonRestStyle(btn); };
            return btn;
        }

        static ControlTemplate CreateFlatButtonTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);
            template.VisualTree = border;
            return template;
        }

        void ApplyOverlayButtonRestStyle(Button btn)
        {
            btn.Background = Brushes.Transparent;
            if (btn == closeButton)
                btn.Foreground = UI.Paint(UI.Night ? "#E6EEF6" : "#223B43");
            else
                btn.Foreground = UI.Paint(UI.Night ? "#C8DAE8" : "#2F4E57");
        }

        void OnWindowSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            long ex = PinNative.GetExStyle(hwnd);
            ex |= PinNative.WS_EX_TOOLWINDOW;
            if (!topmostPaused) ex |= PinNative.WS_EX_TOPMOST;
            ex &= ~PinNative.WS_EX_APPWINDOW;
            PinNative.SetExStyle(hwnd, ex);
            PinNative.SetWindowPos(hwnd, topmostPaused ? PinNative.HWND_NOTOPMOST : PinNative.HWND_TOPMOST,
                0, 0, 0, 0,
                PinNative.SWP_NOMOVE | PinNative.SWP_NOSIZE | PinNative.SWP_NOACTIVATE |
                PinNative.SWP_NOOWNERZORDER | PinNative.SWP_FRAMECHANGED);
        }

        public bool IsTopmostExStyle()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return false;
            return (PinNative.GetExStyle(hwnd) & PinNative.WS_EX_TOPMOST) != 0;
        }

        public bool IsToolWindowExStyle()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return false;
            return (PinNative.GetExStyle(hwnd) & PinNative.WS_EX_TOOLWINDOW) != 0;
        }

        public void ReinforceTopmost()
        {
            if (IsClosed || topmostPaused || hiddenForCapture) return;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            if (!Topmost) Topmost = true;
            PinNative.SetWindowPos(hwnd, PinNative.HWND_TOPMOST, 0, 0, 0, 0,
                PinNative.SWP_NOMOVE | PinNative.SWP_NOSIZE | PinNative.SWP_NOACTIVATE | PinNative.SWP_NOOWNERZORDER);
        }

        internal void SetHiddenForCapture(bool hidden)
        {
            if (IsClosed || hiddenForCapture == hidden) return;
            if (hidden)
            {
                if (isMoving || isResizing) EndPointerOperation();
                if (activeContextMenu != null) activeContextMenu.IsOpen = false;
                hiddenForCapture = true;
                wasVisibleBeforeCapture = IsVisible;
                savedCaptureLeft = double.IsNaN(Left) ? 0.0 : Left;
                savedCaptureTop = double.IsNaN(Top) ? 0.0 : Top;
                savedCaptureWidth = Width;
                savedCaptureHeight = Height;
                savedCaptureScale = CurrentScale;
                if (wasVisibleBeforeCapture) Hide();
            }
            else
            {
                hiddenForCapture = false;
                if (!wasVisibleBeforeCapture) return;
                wasVisibleBeforeCapture = false;

                ApplyDimensions(savedCaptureScale);
                Left = savedCaptureLeft;
                Top = savedCaptureTop;
                if (Math.Abs(Width - savedCaptureWidth) > 0.01) Width = savedCaptureWidth;
                if (Math.Abs(Height - savedCaptureHeight) > 0.01) Height = savedCaptureHeight;

                ShowActivated = false;
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                long prevEx = 0L;
                bool addedNoActivate = false;
                if (hwnd != IntPtr.Zero)
                {
                    prevEx = PinNative.GetExStyle(hwnd);
                    if ((prevEx & PinNative.WS_EX_NOACTIVATE) == 0)
                    {
                        PinNative.SetExStyle(hwnd, prevEx | PinNative.WS_EX_NOACTIVATE);
                        addedNoActivate = true;
                    }
                }
                try
                {
                    Show();
                }
                finally
                {
                    if (addedNoActivate && hwnd != IntPtr.Zero)
                    {
                        long curEx = PinNative.GetExStyle(hwnd);
                        curEx &= ~PinNative.WS_EX_NOACTIVATE;
                        curEx |= PinNative.WS_EX_TOOLWINDOW;
                        if (!topmostPaused) curEx |= PinNative.WS_EX_TOPMOST;
                        PinNative.SetExStyle(hwnd, curEx);
                    }
                }

                // Re-apply exact coordinates in case Win32/WPF adjusted on Show, then restore topmost without stealing focus.
                Left = savedCaptureLeft;
                Top = savedCaptureTop;
                if (!topmostPaused) ReinforceTopmost();
            }
        }

        public void SetTopmostPaused(bool paused)
        {
            if (IsClosed || topmostPaused == paused) return;
            topmostPaused = paused;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (paused)
            {
                if (hwnd != IntPtr.Zero)
                {
                    PinNative.SetWindowPos(hwnd, PinNative.HWND_NOTOPMOST, 0, 0, 0, 0,
                        PinNative.SWP_NOMOVE | PinNative.SWP_NOSIZE | PinNative.SWP_NOACTIVATE | PinNative.SWP_NOOWNERZORDER);
                }
                Topmost = false;
            }
            else
            {
                Topmost = true;
                ReinforceTopmost();
            }
        }

        public void ApplyTheme()
        {
            bool night = UI.Night;
            shadowEffect.Opacity = night ? 0.44 : 0.25;
            shadowEffect.BlurRadius = night ? 15.0 : 13.0;
            UpdateFrameBorderBrush();

            innerFrame.BorderBrush = UI.Paint(night ? "#38FFFFFF" : "#B8FFFFFF");

            hoverBar.Background = UI.Paint(night ? "#DC141E2B" : "#EAF8FBFB");
            hoverBar.BorderBrush = UI.Paint(night ? "#554B637A" : "#B8B8CCD2");
            hoverDivider.Background = UI.Paint(night ? "#3C5166" : "#CEDCE0");
            ApplyOverlayButtonRestStyle(resetButton);
            ApplyOverlayButtonRestStyle(closeButton);

            zoomBadge.Background = UI.Paint(night ? "#DC131E2B" : "#EB16323A");
            zoomBadge.BorderBrush = UI.Paint(night ? "#554B637A" : "#40FFFFFF");
            zoomBadgeText.Foreground = UI.Paint("#F0F8FA");

            cornerGripShadow.Stroke = UI.Paint(night ? "#B0070D14" : "#90000000");
            cornerGripStroke.Stroke = UI.Paint(night ? "#D8EBF4FA" : "#F2FFFFFF");

            ReinforceTopmost();
        }

        void UpdateFrameBorderBrush()
        {
            bool active = hoverVisualVisible || isMoving || isResizing || previewOverlayPinned;
            if (UI.Night)
                outerFrame.BorderBrush = UI.Paint(active ? "#CC54E3C8" : "#A64B6076");
            else
                outerFrame.BorderBrush = UI.Paint(active ? "#CC00786E" : "#9E6E858E");
        }

        void UpdateHoverVisual(bool visible)
        {
            hoverVisualVisible = visible || previewOverlayPinned;
            bool showBar = (hoverVisualVisible && !isMoving && !isResizing) || previewOverlayPinned;
            bool showGrip = hoverVisualVisible || isResizing || previewOverlayPinned;
            hoverBar.Visibility = showBar ? Visibility.Visible : Visibility.Collapsed;
            cornerGrip.Visibility = showGrip ? Visibility.Visible : Visibility.Collapsed;
            UpdateFrameBorderBrush();
        }

        internal void SetOverlayVisibleForPreview(bool hoverVisible, bool zoomBadgeVisible = false)
        {
            previewOverlayPinned = hoverVisible;
            UpdateHoverVisual(hoverVisible);
            if (zoomBadgeVisible)
            {
                zoomBadgeTimer.Stop();
                zoomBadgeText.Text = FormatPercent(CurrentScale);
                zoomBadge.Visibility = Visibility.Visible;
            }
            else if (!hoverVisible)
            {
                zoomBadgeTimer.Stop();
                zoomBadge.Visibility = Visibility.Collapsed;
            }
        }

        internal void ConfigureInitialPlacement(double initialScale, double leftDip, double topDip)
        {
            double clampedScale = ClampScale(initialScale);
            ApplyDimensions(clampedScale);
            Point pos = ClampPositionToVirtualScreen(leftDip, topDip, Width, Height);
            Left = pos.X;
            Top = pos.Y;
        }

        internal double ComputeFitScale(double maxImageWidthDip, double maxImageHeightDip)
        {
            double sx = maxImageWidthDip / Math.Max(1.0, baseWidthDip);
            double sy = maxImageHeightDip / Math.Max(1.0, baseHeightDip);
            double fit = Math.Min(1.0, Math.Min(sx, sy));
            return ClampScale(fit);
        }

        double ClampScale(double scale)
        {
            if (double.IsNaN(scale) || double.IsInfinity(scale)) return 1.0;
            return Math.Max(MinScale, Math.Min(MaxScale, scale));
        }

        void ApplyDimensions(double scale)
        {
            CurrentScale = scale;
            ImageDisplayWidth = Math.Max(1.0, baseWidthDip * scale);
            ImageDisplayHeight = Math.Max(1.0, baseHeightDip * scale);

            imageView.Width = ImageDisplayWidth;
            imageView.Height = ImageDisplayHeight;
            imageHost.Width = ImageDisplayWidth;
            imageHost.Height = ImageDisplayHeight;

            Width = ImageDisplayWidth + TotalChrome;
            Height = ImageDisplayHeight + TotalChrome;

            bool compact = ImageDisplayWidth < 94.0;
            resetButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            hoverDivider.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            hoverBar.Margin = compact ? new Thickness(0, 4, 4, 0) : new Thickness(0, 7, 7, 0);
        }

        static string FormatPercent(double scale)
        {
            return Math.Max(1, (int)Math.Round(scale * 100.0)).ToString(CultureInfo.InvariantCulture) + "%";
        }

        void ShowZoomBadge()
        {
            zoomBadgeText.Text = FormatPercent(CurrentScale);
            zoomBadge.Visibility = Visibility.Visible;
            zoomBadgeTimer.Stop();
            if (!previewOverlayPinned) zoomBadgeTimer.Start();
        }

        Point ClampPositionToVirtualScreen(double left, double top, double winWidth, double winHeight)
        {
            Rect vs = PinNative.VirtualScreenDip();
            double imgW = Math.Max(1.0, winWidth - TotalChrome);
            double imgH = Math.Max(1.0, winHeight - TotalChrome);
            double keepX = Math.Min(MinReachableDip, imgW);
            double keepY = Math.Min(MinReachableDip, imgH);

            double minLeft = vs.Left - (FrameInset + imgW - keepX);
            double maxLeft = vs.Right - (FrameInset + keepX);
            double minTop = vs.Top - (FrameInset + imgH - keepY);
            double maxTop = vs.Bottom - (FrameInset + keepY);

            double clampedX = Math.Max(minLeft, Math.Min(maxLeft, left));
            double clampedY = Math.Max(minTop, Math.Min(maxTop, top));
            return new Point(clampedX, clampedY);
        }

        public void SetScale(double scale, Point? anchorInWindowDip = null, bool showBadge = false)
        {
            if (IsClosed) return;
            double clamped = ClampScale(scale);
            double oldWinW = Width;
            double oldWinH = Height;
            double oldImgW = ImageDisplayWidth;
            double oldImgH = ImageDisplayHeight;

            double ax = anchorInWindowDip.HasValue
                ? Math.Max(0.0, Math.Min(oldWinW, anchorInWindowDip.Value.X))
                : oldWinW * 0.5;
            double ay = anchorInWindowDip.HasValue
                ? Math.Max(0.0, Math.Min(oldWinH, anchorInWindowDip.Value.Y))
                : oldWinH * 0.5;

            double rx = oldImgW > 0 ? (ax - FrameInset) / oldImgW : 0.5;
            double ry = oldImgH > 0 ? (ay - FrameInset) / oldImgH : 0.5;

            ApplyDimensions(clamped);

            double curLeft = double.IsNaN(Left) ? 0.0 : Left;
            double curTop = double.IsNaN(Top) ? 0.0 : Top;
            double newLeft = curLeft + ax - (FrameInset + rx * ImageDisplayWidth);
            double newTop = curTop + ay - (FrameInset + ry * ImageDisplayHeight);
            Point clampedPos = ClampPositionToVirtualScreen(newLeft, newTop, Width, Height);
            Left = clampedPos.X;
            Top = clampedPos.Y;

            if (showBadge) ShowZoomBadge();
        }

        public void ZoomByWheelDelta(int wheelDelta, Point? anchorInWindowDip = null)
        {
            if (IsClosed || wheelDelta == 0) return;
            double steps = wheelDelta / 120.0;
            double factor = Math.Pow(1.12, steps);
            SetScale(CurrentScale * factor, anchorInWindowDip, true);
        }

        public void ResetSize(bool showBadge = false)
        {
            SetScale(1.0, null, showBadge);
        }

        public void MoveBy(double deltaX, double deltaY)
        {
            if (IsClosed) return;
            double curLeft = double.IsNaN(Left) ? 0.0 : Left;
            double curTop = double.IsNaN(Top) ? 0.0 : Top;
            Point next = ClampPositionToVirtualScreen(curLeft + deltaX, curTop + deltaY, Width, Height);
            Left = next.X;
            Top = next.Y;
        }

        public void ResizeFromCorner(PinResizeHandle handle, double deltaX, double deltaY)
        {
            if (IsClosed || handle == PinResizeHandle.None) return;
            double curLeft = double.IsNaN(Left) ? 0.0 : Left;
            double curTop = double.IsNaN(Top) ? 0.0 : Top;
            ApplyResizeDelta(handle, curLeft, curTop, Width, Height, ImageDisplayWidth, ImageDisplayHeight, deltaX, deltaY, true);
        }

        void ApplyResizeDelta(PinResizeHandle handle, double startLeft, double startTop,
            double startWinW, double startWinH, double startW, double startH, double dx, double dy, bool showBadge)
        {
            double desiredW;
            double desiredH;
            switch (handle)
            {
                case PinResizeHandle.Right:
                    desiredW = startW + dx;
                    desiredH = desiredW / aspectRatio;
                    break;
                case PinResizeHandle.Left:
                    desiredW = startW - dx;
                    desiredH = desiredW / aspectRatio;
                    break;
                case PinResizeHandle.Bottom:
                    desiredH = startH + dy;
                    desiredW = desiredH * aspectRatio;
                    break;
                case PinResizeHandle.Top:
                    desiredH = startH - dy;
                    desiredW = desiredH * aspectRatio;
                    break;
                case PinResizeHandle.BottomRight:
                    ProjectCorner(startW + dx, startH + dy, out desiredW, out desiredH);
                    break;
                case PinResizeHandle.TopLeft:
                    ProjectCorner(startW - dx, startH - dy, out desiredW, out desiredH);
                    break;
                case PinResizeHandle.TopRight:
                    ProjectCorner(startW + dx, startH - dy, out desiredW, out desiredH);
                    break;
                case PinResizeHandle.BottomLeft:
                    ProjectCorner(startW - dx, startH + dy, out desiredW, out desiredH);
                    break;
                default:
                    return;
            }

            double scale = ClampScale(desiredW / Math.Max(1.0, baseWidthDip));
            ApplyDimensions(scale);

            double newWinW = Width;
            double newWinH = Height;
            double newLeft = startLeft;
            double newTop = startTop;
            switch (handle)
            {
                case PinResizeHandle.Right:
                    newTop = startTop + (startWinH - newWinH) * 0.5;
                    break;
                case PinResizeHandle.Left:
                    newLeft = startLeft + (startWinW - newWinW);
                    newTop = startTop + (startWinH - newWinH) * 0.5;
                    break;
                case PinResizeHandle.Bottom:
                    newLeft = startLeft + (startWinW - newWinW) * 0.5;
                    break;
                case PinResizeHandle.Top:
                    newLeft = startLeft + (startWinW - newWinW) * 0.5;
                    newTop = startTop + (startWinH - newWinH);
                    break;
                case PinResizeHandle.TopLeft:
                    newLeft = startLeft + (startWinW - newWinW);
                    newTop = startTop + (startWinH - newWinH);
                    break;
                case PinResizeHandle.TopRight:
                    newTop = startTop + (startWinH - newWinH);
                    break;
                case PinResizeHandle.BottomLeft:
                    newLeft = startLeft + (startWinW - newWinW);
                    break;
                case PinResizeHandle.BottomRight:
                    break;
            }

            Point clamped = ClampPositionToVirtualScreen(newLeft, newTop, newWinW, newWinH);
            Left = clamped.X;
            Top = clamped.Y;
            if (showBadge) ShowZoomBadge();
        }

        void ProjectCorner(double candW, double candH, out double projW, out double projH)
        {
            double denom = aspectRatio * aspectRatio + 1.0;
            double t = (candW * aspectRatio + candH) / denom;
            projH = t;
            projW = t * aspectRatio;
        }

        internal PinResizeHandle HitTestHandle(Point pt)
        {
            if (hoverBar.Visibility == Visibility.Visible && IsPointInsideElement(hoverBar, pt))
                return PinResizeHandle.None;

            double frameLeft = ShadowMargin;
            double frameTop = ShadowMargin;
            double frameRight = Width - ShadowMargin;
            double frameBottom = Height - ShadowMargin;

            double outerLeft = frameLeft - OuterGrabPadding;
            double outerTop = frameTop - OuterGrabPadding;
            double outerRight = frameRight + OuterGrabPadding;
            double outerBottom = frameBottom + OuterGrabPadding;

            if (pt.X < outerLeft || pt.X > outerRight || pt.Y < outerTop || pt.Y > outerBottom)
                return PinResizeHandle.None;

            double corner = Math.Min(CornerGrabSize, Math.Min(ImageDisplayWidth, ImageDisplayHeight) * 0.30);
            double edge = Math.Min(EdgeGrabInner, Math.Min(ImageDisplayWidth, ImageDisplayHeight) * 0.22);

            bool nearLeft = pt.X <= frameLeft + corner;
            bool nearRight = pt.X >= frameRight - corner;
            bool nearTop = pt.Y <= frameTop + corner;
            bool nearBottom = pt.Y >= frameBottom - corner;

            if (nearLeft && nearTop) return PinResizeHandle.TopLeft;
            if (nearRight && nearTop) return PinResizeHandle.TopRight;
            if (nearLeft && nearBottom) return PinResizeHandle.BottomLeft;
            if (nearRight && nearBottom) return PinResizeHandle.BottomRight;

            if (pt.X <= frameLeft + edge) return PinResizeHandle.Left;
            if (pt.X >= frameRight - edge) return PinResizeHandle.Right;
            if (pt.Y <= frameTop + edge) return PinResizeHandle.Top;
            if (pt.Y >= frameBottom - edge) return PinResizeHandle.Bottom;

            return PinResizeHandle.None;
        }

        bool IsPointInsideElement(FrameworkElement element, Point windowPt)
        {
            if (element == null || element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;
            try
            {
                Point local = TranslatePoint(windowPt, element);
                return local.X >= -2 && local.Y >= -2 && local.X <= element.ActualWidth + 2 && local.Y <= element.ActualHeight + 2;
            }
            catch (Exception)
            {
                return false;
            }
        }

        static Cursor CursorForHandle(PinResizeHandle handle)
        {
            switch (handle)
            {
                case PinResizeHandle.TopLeft:
                case PinResizeHandle.BottomRight:
                    return Cursors.SizeNWSE;
                case PinResizeHandle.TopRight:
                case PinResizeHandle.BottomLeft:
                    return Cursors.SizeNESW;
                case PinResizeHandle.Left:
                case PinResizeHandle.Right:
                    return Cursors.SizeWE;
                case PinResizeHandle.Top:
                case PinResizeHandle.Bottom:
                    return Cursors.SizeNS;
                default:
                    return Cursors.Arrow;
            }
        }

        void OnWindowMouseMove(object sender, MouseEventArgs e)
        {
            if (IsClosed) return;
            if (isMoving)
            {
                double dx, dy;
                ComputePointerDeltaDip(out dx, out dy);
                Point pos = ClampPositionToVirtualScreen(dragStartLeft + dx, dragStartTop + dy, Width, Height);
                Left = pos.X;
                Top = pos.Y;
                e.Handled = true;
                return;
            }
            if (isResizing)
            {
                double dx, dy;
                ComputePointerDeltaDip(out dx, out dy);
                ApplyResizeDelta(activeHandle, dragStartLeft, dragStartTop, dragStartWinW, dragStartWinH,
                    dragStartImageW, dragStartImageH, dx, dy, true);
                e.Handled = true;
                return;
            }

            PinResizeHandle hit = HitTestHandle(e.GetPosition(this));
            Cursor = CursorForHandle(hit);
        }

        void OnWindowMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (IsClosed || e.ChangedButton != MouseButton.Left) return;
            Point pt = e.GetPosition(this);
            if (hoverBar.Visibility == Visibility.Visible && IsPointInsideElement(hoverBar, pt))
                return;

            Activate();
            Focus();

            PinResizeHandle hit = HitTestHandle(pt);
            dragStartScreenDip = PinNative.CursorPositionDip();
            PinNative.GetCursorPos(out dragStartCursorPx);
            dragStartLeft = double.IsNaN(Left) ? 0.0 : Left;
            dragStartTop = double.IsNaN(Top) ? 0.0 : Top;
            dragStartWinW = Width;
            dragStartWinH = Height;
            dragStartImageW = ImageDisplayWidth;
            dragStartImageH = ImageDisplayHeight;

            if (hit != PinResizeHandle.None)
            {
                activeHandle = hit;
                isResizing = true;
                isMoving = false;
                Cursor = CursorForHandle(hit);
            }
            else
            {
                activeHandle = PinResizeHandle.None;
                isMoving = true;
                isResizing = false;
                Cursor = Cursors.SizeAll;
            }
            UpdateHoverVisual(true);
            CaptureMouse();
            e.Handled = true;
        }

        void ComputePointerDeltaDip(out double dx, out double dy)
        {
            PinNative.POINT nowPx;
            if (PinNative.GetCursorPos(out nowPx))
            {
                DpiScale dpi = VisualTreeHelper.GetDpi(this);
                double sx = dpi.DpiScaleX > 0.1 ? dpi.DpiScaleX : PinNative.SystemDpiScale();
                double sy = dpi.DpiScaleY > 0.1 ? dpi.DpiScaleY : PinNative.SystemDpiScale();
                dx = (nowPx.X - dragStartCursorPx.X) / sx;
                dy = (nowPx.Y - dragStartCursorPx.Y) / sy;
                return;
            }
            Point now = PinNative.CursorPositionDip();
            dx = now.X - dragStartScreenDip.X;
            dy = now.Y - dragStartScreenDip.Y;
        }

        void OnWindowMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (!isMoving && !isResizing) return;
            EndPointerOperation();
            e.Handled = true;
        }

        void OnWindowLostMouseCapture(object sender, MouseEventArgs e)
        {
            if (isMoving || isResizing) EndPointerOperation();
        }

        void EndPointerOperation()
        {
            isMoving = false;
            isResizing = false;
            activeHandle = PinResizeHandle.None;
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (IsMouseOver)
            {
                UpdateHoverVisual(true);
                Cursor = CursorForHandle(HitTestHandle(Mouse.GetPosition(this)));
            }
            else
            {
                UpdateHoverVisual(false);
                Cursor = Cursors.Arrow;
            }
            ReinforceTopmost();
        }

        void OnWindowMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (IsClosed || e.Delta == 0) return;
            ZoomByWheelDelta(e.Delta, e.GetPosition(this));
            e.Handled = true;
        }

        void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (IsClosed) return;
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                ClosePin();
                return;
            }
            if (e.Key == Key.D0 || e.Key == Key.NumPad0)
            {
                e.Handled = true;
                ResetSize(true);
                return;
            }
            if (e.Key == Key.OemPlus || e.Key == Key.Add)
            {
                e.Handled = true;
                ZoomByWheelDelta(120, null);
                return;
            }
            if (e.Key == Key.OemMinus || e.Key == Key.Subtract)
            {
                e.Handled = true;
                ZoomByWheelDelta(-120, null);
            }
        }

        void OnWindowMouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (IsClosed) return;
            e.Handled = true;
            ShowContextMenu();
        }

        void ShowContextMenu()
        {
            var popup = new ContextMenu
            {
                MinWidth = 176,
                Placement = PlacementMode.MousePoint
            };

            popup.Items.Add(BuildMenuItem("恢复原始大小 (100%)", "Reset", delegate { ResetSize(true); }));
            popup.Items.Add(new Separator());
            popup.Items.Add(BuildMenuItem("关闭置顶", "Close", ClosePin));

            int total = manager != null ? manager.Count : 1;
            if (total > 1 && manager != null)
            {
                popup.Items.Add(BuildMenuItem("关闭所有置顶 (" + total + ")", "Close", delegate { manager.CloseAll(); }));
            }

            if (manager != null && manager.OpenMainWindow != null)
            {
                popup.Items.Add(new Separator());
                popup.Items.Add(BuildMenuItem("打开主窗口", "Restore", delegate
                {
                    Action open = manager.OpenMainWindow;
                    if (open != null) open();
                }));
            }

            popup.Opened += delegate { isContextMenuOpen = true; };
            popup.Closed += delegate
            {
                isContextMenuOpen = false;
                if (activeContextMenu == popup) activeContextMenu = null;
                ReinforceTopmost();
            };
            activeContextMenu = popup;
            popup.PlacementTarget = this;
            popup.IsOpen = true;
        }

        static MenuItem BuildMenuItem(string header, string symbol, Action action)
        {
            var item = new MenuItem { Header = header };
            if (!String.IsNullOrEmpty(symbol)) item.Icon = UI.Symbol(symbol, 15);
            item.Click += delegate { action(); };
            return item;
        }

        public void ClosePin()
        {
            if (IsClosed) return;
            IsClosed = true;
            zoomBadgeTimer.Stop();
            if (activeContextMenu != null) activeContextMenu.IsOpen = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            try
            {
                Close();
            }
            catch (InvalidOperationException)
            {
                // Window might not have been shown yet or already closing.
            }
            if (manager != null) manager.NotifyClosed(this);
        }

        protected override void OnClosed(EventArgs e)
        {
            IsClosed = true;
            zoomBadgeTimer.Stop();
            if (IsMouseCaptured) ReleaseMouseCapture();
            base.OnClosed(e);
            if (manager != null) manager.NotifyClosed(this);
        }
    }

    internal sealed class PinDragGhost
    {
        Window win;
        Border card;
        Border stackBack;
        Image thumbView;
        Border countPill;
        TextBlock countText;
        Border badgeBorder;
        TextBlock badgeText;
        int currentCount;
        bool currentReady;

        public bool IsActive { get { return win != null && win.IsVisible; } }
        public string BadgeText { get { return badgeText == null ? "" : badgeText.Text; } }

        internal bool HasGhostExStyles()
        {
            if (win == null) return false;
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return false;
            long ex = PinNative.GetExStyle(hwnd);
            const long required = PinNative.WS_EX_TRANSPARENT | PinNative.WS_EX_TOOLWINDOW |
                PinNative.WS_EX_NOACTIVATE | PinNative.WS_EX_TOPMOST;
            return (ex & required) == required;
        }

        public void Begin(BitmapSource thumbnail, int itemCount, Point screenDip, bool readyToPin = true)
        {
            currentCount = Math.Max(1, itemCount);
            currentReady = readyToPin;
            EnsureWindow();

            BitmapSource frozen = thumbnail != null ? PinManager.FreezeCopy(thumbnail) : null;
            thumbView.Source = frozen;
            thumbView.Visibility = frozen != null ? Visibility.Visible : Visibility.Collapsed;

            bool multi = currentCount > 1;
            stackBack.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
            countPill.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
            countText.Text = currentCount.ToString(CultureInfo.InvariantCulture);

            ApplyBadgeStyle(currentReady);
            PositionAt(screenDip);
            if (!win.IsVisible) win.Show();
            ReinforceGhostTopmost();
        }

        public void UpdatePosition(Point screenDip, bool readyToPin = true)
        {
            if (win == null) return;
            if (currentReady != readyToPin)
            {
                currentReady = readyToPin;
                ApplyBadgeStyle(currentReady);
            }
            PositionAt(screenDip);
        }

        public void End()
        {
            if (win == null) return;
            var toClose = win;
            win = null;
            card = null;
            stackBack = null;
            thumbView = null;
            countPill = null;
            countText = null;
            badgeBorder = null;
            badgeText = null;
            try
            {
                toClose.Close();
            }
            catch (Exception) { }
        }

        void EnsureWindow()
        {
            if (win != null) return;
            win = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                Owner = null,
                Focusable = false,
                IsHitTestVisible = false,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.Manual,
                UseLayoutRounding = true,
                FontFamily = UI.Font
            };
            win.SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;
                long ex = PinNative.GetExStyle(hwnd);
                ex |= PinNative.WS_EX_TRANSPARENT | PinNative.WS_EX_TOOLWINDOW | PinNative.WS_EX_NOACTIVATE | PinNative.WS_EX_TOPMOST;
                ex &= ~PinNative.WS_EX_APPWINDOW;
                PinNative.SetExStyle(hwnd, ex);
                PinNative.SetWindowPos(hwnd, PinNative.HWND_TOPMOST, 0, 0, 0, 0,
                    PinNative.SWP_NOMOVE | PinNative.SWP_NOSIZE | PinNative.SWP_NOACTIVATE |
                    PinNative.SWP_NOOWNERZORDER | PinNative.SWP_FRAMECHANGED);
            };

            thumbView = new Image
            {
                MaxWidth = 132,
                MaxHeight = 86,
                Stretch = Stretch.Uniform,
                SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(thumbView, BitmapScalingMode.HighQuality);

            var thumbBox = new Border
            {
                Child = thumbView,
                CornerRadius = new CornerRadius(5),
                ClipToBounds = true,
                BorderThickness = new Thickness(1),
                BorderBrush = UI.Paint(UI.Night ? "#486077" : "#C4D4D9"),
                Background = UI.Paint(UI.Night ? "#0E1622" : "#ECF2F4")
            };

            stackBack = new Border
            {
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                BorderBrush = UI.Paint(UI.Night ? "#4A657A" : "#AEC3CA"),
                Background = UI.Paint(UI.Night ? "#1A2A3B" : "#DFE9EC"),
                Margin = new Thickness(6, 5, -5, -4),
                Visibility = Visibility.Collapsed
            };

            countText = new TextBlock
            {
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = UI.Paint(UI.Night ? "#082532" : "#FFFFFF"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            countPill = new Border
            {
                Child = countText,
                MinWidth = 20,
                Height = 20,
                Padding = new Thickness(5, 0, 5, 0),
                CornerRadius = new CornerRadius(10),
                Background = UI.Paint(UI.Night ? "#54E3C8" : "#00786E"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -6, -6, 0),
                Visibility = Visibility.Collapsed
            };

            var previewGrid = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 7)
            };
            previewGrid.Children.Add(stackBack);
            previewGrid.Children.Add(thumbBox);
            previewGrid.Children.Add(countPill);

            badgeText = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            badgeBorder = new Border
            {
                Child = badgeText,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 4, 9, 4),
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            stack.Children.Add(previewGrid);
            stack.Children.Add(badgeBorder);

            card = new Border
            {
                Child = stack,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(9, 9, 9, 8),
                Margin = new Thickness(10),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 14,
                    ShadowDepth = 3,
                    Direction = 270,
                    Opacity = UI.Night ? 0.45 : 0.25
                }
            };
            win.Content = card;
        }

        void ApplyBadgeStyle(bool ready)
        {
            if (badgeText == null || card == null || badgeBorder == null) return;
            bool night = UI.Night;
            if (ready)
            {
                badgeText.Text = currentCount > 1
                    ? "松开即可置顶 " + currentCount.ToString(CultureInfo.InvariantCulture) + " 张"
                    : "松开即可桌面置顶";
                badgeBorder.Background = UI.Paint(night ? "#54E3C8" : "#00786E");
                badgeText.Foreground = UI.Paint(night ? "#082532" : "#FFFFFF");
                card.Background = UI.Paint(night ? "#EC15202E" : "#F5FFFFFF");
                card.BorderBrush = UI.Paint(night ? "#9954E3C8" : "#9900786E");
            }
            else
            {
                badgeText.Text = currentCount > 1
                    ? "拖出窗口外置顶 " + currentCount.ToString(CultureInfo.InvariantCulture) + " 张"
                    : "拖出窗口外桌面置顶";
                badgeBorder.Background = UI.Paint(night ? "#233447" : "#E4EEF0");
                badgeText.Foreground = UI.Paint(night ? "#BBD0E0" : "#37555F");
                card.Background = UI.Paint(night ? "#DD151E2B" : "#EBFFFFFF");
                card.BorderBrush = UI.Paint(night ? "#66405368" : "#A0B8C7CC");
            }
        }

        void PositionAt(Point screenDip)
        {
            if (win == null) return;
            double estW = win.ActualWidth > 10 ? win.ActualWidth : 170;
            double estH = win.ActualHeight > 10 ? win.ActualHeight : 140;
            Rect vs = PinNative.VirtualScreenDip();
            double left = screenDip.X + 16;
            double top = screenDip.Y + 16;
            if (left + estW > vs.Right - 4) left = screenDip.X - estW - 10;
            if (top + estH > vs.Bottom - 4) top = screenDip.Y - estH - 10;
            win.Left = Math.Max(vs.Left, Math.Min(vs.Right - estW, left));
            win.Top = Math.Max(vs.Top, Math.Min(vs.Bottom - estH, top));
        }

        void ReinforceGhostTopmost()
        {
            if (win == null) return;
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd != IntPtr.Zero)
            {
                PinNative.SetWindowPos(hwnd, PinNative.HWND_TOPMOST, 0, 0, 0, 0,
                    PinNative.SWP_NOMOVE | PinNative.SWP_NOSIZE | PinNative.SWP_NOACTIVATE | PinNative.SWP_NOOWNERZORDER);
            }
        }
    }
}
