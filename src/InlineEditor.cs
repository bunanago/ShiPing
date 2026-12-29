using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using D=System.Drawing;

namespace ShiPing
{
    internal enum InlineEditorOutcome
    {
        None,
        Completed,
        Pinned,
        Cancelled
    }

    internal sealed class InlineEditorWindow : Window
    {
        const double ShadowMargin = 12.0;
        const double ImageBorderThickness = 1.5;
        const double HeaderHeight = 26.0;
        const double ToolbarGap = 8.0;
        const double MinToolbarWidth = 576.0;
        const double MinViewportSide = 48.0;

        static readonly List<InlineEditorWindow> openEditors = new List<InlineEditorWindow>();

        static readonly string[] Palette = { "#FF4259", "#FF9928", "#FFDF40", "#35CD80", "#208AFF", "#A26AF6", "#FFFFFF", "#161F2E" };
        static readonly string[] ColorNames = { "红色", "橙色", "黄色", "绿色", "蓝色", "紫色", "白色", "黑色" };
        static readonly Dictionary<Tool, int[]> Sizes = new Dictionary<Tool, int[]>
        {
            { Tool.Pen, new[] { 2, 4, 8 } },
            { Tool.Highlighter, new[] { 12, 22, 38 } },
            { Tool.Erase, new[] { 12, 30, 64 } },
            { Tool.Pixelate, new[] { 8, 16, 32 } },
            { Tool.Text, new[] { 18, 28, 44 } },
            { Tool.Number, new[] { 26, 38, 56 } }
        };

        readonly HistoryStore store;
        readonly Shot shot;
        readonly ClipBatch clipBatch;
        readonly PinManager pinManager;
        readonly Action<Shot> onPersisted;
        readonly Dictionary<Tool, Button> toolButtons = new Dictionary<Tool, Button>();

        readonly CanvasView pad = new CanvasView();
        readonly Canvas entryLayer = new Canvas { ClipToBounds = true };
        readonly ScrollViewer viewport;
        readonly Grid rootGrid;
        readonly Border imageCard;
        readonly Border dragHeader;
        readonly TextBlock sizeText;
        readonly TextBlock dragHintText;
        readonly Button zoomResetBtn;
        readonly Border toolbarCard;
        readonly Border toolbarRule;
        readonly StackPanel propsPanel;
        readonly TextBlock statusHint;
        readonly Button undoBtn;
        readonly Button redoBtn;
        readonly Button pinBtn;
        readonly Button saveBtn;
        readonly Button cancelBtn;
        readonly Button completeBtn;
        readonly DropShadowEffect imageShadow;
        readonly DropShadowEffect toolbarShadow;

        D.Bitmap original;
        D.Bitmap output;
        Scene state;
        bool hasPendingChanges;
        bool busyModal;
        int inkIndex;
        int markerIndex = 2;
        int weight = 1;
        double dpiScale;
        double baseRatio = 1.0;
        double ratio = 1.0;
        double imageOffsetInWindowX;
        double imageOffsetInWindowY;
        double viewportWidthDip;
        double viewportHeightDip;

        TextBox entry;
        D.Point anchor;
        bool draggingWindow;
        PinNative.POINT dragStartCursorPx;
        double dragStartLeft;
        double dragStartTop;

        public static int OpenCount { get { return openEditors.Count; } }

        public InlineEditorOutcome Outcome { get; private set; }
        public bool IsClosed { get; private set; }
        public Shot Shot { get { return shot; } }
        public Scene State { get { return state; } }
        public Tool ActiveTool { get { return pad.Mode; } }
        internal CanvasView Pad { get { return pad; } }
        internal Border ImageCard { get { return imageCard; } }
        internal Border ToolbarCard { get { return toolbarCard; } }
        internal PinWindow CreatedPin { get; private set; }
        internal Button UndoButton { get { return undoBtn; } }
        internal Button RedoButton { get { return redoBtn; } }
        internal Button PinButton { get { return pinBtn; } }
        internal Button SaveButton { get { return saveBtn; } }
        internal Button CancelButton { get { return cancelBtn; } }
        internal Button CompleteButton { get { return completeBtn; } }

        public InlineEditorWindow(
            HistoryStore store,
            Shot shot,
            Rect screenRectDip,
            ClipBatch clipBatch = null,
            PinManager pinManager = null,
            Action<Shot> onPersisted = null)
        {
            if (store == null) throw new ArgumentNullException("store");
            if (shot == null) throw new ArgumentNullException("shot");

            this.store = store;
            this.shot = shot;
            this.clipBatch = clipBatch ?? ClipBatch.Shared;
            this.pinManager = pinManager ?? PinManager.Shared;
            this.onPersisted = onPersisted;

            state = store.Load(shot);
            original = Pixels.Load(shot.Original);
            output = Painter.Flatten(original, state);
            dpiScale = PinNative.SystemDpiScale();
            if (dpiScale < 0.5) dpiScale = 1.0;

            Title = "就地编辑 · 拾屏";
            Owner = null;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = UI.Font;

            imageShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16.0,
                ShadowDepth = 4.0,
                Direction = 270.0,
                Opacity = 0.36
            };
            toolbarShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16.0,
                ShadowDepth = 4.0,
                Direction = 270.0,
                Opacity = 0.36
            };

            // Slim top drag handle right above the image frame so the user can move the floating editor anywhere.
            var gripGlyph = CreateGripDots();
            sizeText = new TextBlock
            {
                Text = output.Width + " × " + output.Height,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            dragHintText = new TextBlock
            {
                Text = "拖动移动",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            var headerLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            headerLeft.Children.Add(gripGlyph);
            headerLeft.Children.Add(sizeText);
            headerLeft.Children.Add(dragHintText);

            zoomResetBtn = new Button
            {
                Content = "100%",
                MinHeight = 0,
                Height = 20,
                Padding = new Thickness(6, 0, 6, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                ToolTip = "恢复原始大小",
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(zoomResetBtn, "缩放比例");
            zoomResetBtn.Click += delegate { ResetZoom(); };

            var headerDock = new DockPanel
            {
                LastChildFill = true,
                Margin = new Thickness(8, 0, 6, 0)
            };
            DockPanel.SetDock(zoomResetBtn, Dock.Right);
            headerDock.Children.Add(zoomResetBtn);
            headerDock.Children.Add(headerLeft);

            dragHeader = new Border
            {
                Height = HeaderHeight,
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(5, 5, 0, 0),
                Cursor = Cursors.SizeAll,
                Child = headerDock
            };
            dragHeader.MouseLeftButtonDown += OnHeaderMouseDown;
            dragHeader.MouseMove += OnHeaderMouseMove;
            dragHeader.MouseLeftButtonUp += OnHeaderMouseUp;
            dragHeader.LostMouseCapture += OnHeaderLostMouseCapture;

            // Image editing canvas reusing ShiPing's CanvasView + Scene + Painter.
            var surface = new Grid
            {
                ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            surface.Children.Add(pad);
            surface.Children.Add(entryLayer);

            viewport = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent,
                Focusable = false,
                Content = surface
            };

            var imageFrameDock = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(dragHeader, Dock.Top);
            imageFrameDock.Children.Add(dragHeader);
            imageFrameDock.Children.Add(viewport);

            imageCard = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                BorderThickness = new Thickness(ImageBorderThickness),
                CornerRadius = new CornerRadius(6),
                Effect = imageShadow,
                Child = imageFrameDock
            };

            // Bottom editing toolbar strictly BELOW the image.
            var toolsStrip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            AddToolButton(toolsStrip, Tool.Arrow, "箭头", "箭头 · 拖动绘制箭头");
            AddToolButton(toolsStrip, Tool.Pen, "画笔", "画笔 · 自由绘制线条");
            AddToolButton(toolsStrip, Tool.Highlighter, "荧光笔", "荧光笔 · 半透明高亮标记");
            AddToolButton(toolsStrip, Tool.Box, "矩形", "矩形 · 拖动画框，按住 Shift 画正方形");
            AddToolButton(toolsStrip, Tool.Oval, "圆形", "圆形 · 拖动绘制椭圆，按住 Shift 画正圆");
            AddToolButton(toolsStrip, Tool.Text, "文字", "文字 · 单击图片输入文字");
            AddToolButton(toolsStrip, Tool.Number, "序号", "序号 · 单击添加连续编号");
            AddToolButton(toolsStrip, Tool.Pixelate, "马赛克", "马赛克 · 框选打码");
            AddToolButton(toolsStrip, Tool.Cover, "遮盖", "遮盖 · 纯黑色块完全遮挡");
            AddToolButton(toolsStrip, Tool.Erase, "橡皮擦", "橡皮擦 · 擦除标注，露出原图");

            toolsStrip.Children.Add(CreateVerticalDivider(6));

            undoBtn = CreateIconSquareButton("Undo", "撤销  Ctrl + Z", "撤销", delegate { Undo(); });
            redoBtn = CreateIconSquareButton("Redo", "重做  Ctrl + Y", "重做", delegate { Redo(); });
            toolsStrip.Children.Add(undoBtn);
            toolsStrip.Children.Add(redoBtn);

            statusHint = new TextBlock
            {
                Text = "Enter 完成 · Esc 取消",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(10, 0, 2, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var row1 = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(toolsStrip, Dock.Left);
            row1.Children.Add(toolsStrip);
            row1.Children.Add(statusHint);

            toolbarRule = new Border
            {
                Height = 1,
                Margin = new Thickness(0, 6, 0, 6)
            };

            propsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            pinBtn = CreateActionButton("置顶", "Pin", "PinAction", "保存编辑并置顶到桌面", delegate { PinAndComplete(); });
            saveBtn = CreateActionButton("另存为", "Save", "Outline", "将当前效果另存为 PNG  Ctrl + S", delegate { SaveAs(); });
            cancelBtn = CreateIconSquareButton("Close", "取消 (Esc)", "取消", delegate { CancelEdit(); });
            cancelBtn.Width = 30;
            cancelBtn.Height = 30;
            cancelBtn.Margin = new Thickness(0, 0, 6, 0);
            completeBtn = CreateActionButton("完成", "Check", "Primary", "保存并复制到剪贴板 (Enter / Ctrl + C)", delegate { CommitAndComplete(); });
            completeBtn.Margin = new Thickness(0);

            var actionsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            actionsPanel.Children.Add(pinBtn);
            actionsPanel.Children.Add(saveBtn);
            actionsPanel.Children.Add(cancelBtn);
            actionsPanel.Children.Add(completeBtn);

            var row2 = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(actionsPanel, Dock.Right);
            row2.Children.Add(actionsPanel);
            row2.Children.Add(propsPanel);

            var toolbarStack = new StackPanel { Orientation = Orientation.Vertical };
            toolbarStack.Children.Add(row1);
            toolbarStack.Children.Add(toolbarRule);
            toolbarStack.Children.Add(row2);

            toolbarCard = new Border
            {
                Margin = new Thickness(0, ToolbarGap, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                Effect = toolbarShadow,
                Child = toolbarStack
            };

            var mainStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(ShadowMargin)
            };
            mainStack.Children.Add(imageCard);
            mainStack.Children.Add(toolbarCard);

            rootGrid = new Grid
            {
                Background = null,
                ClipToBounds = false
            };
            rootGrid.Children.Add(mainStack);
            Content = rootGrid;

            // Wire CanvasView callbacks.
            pad.Finish = CommitGesture;
            pad.TypeAt = StartTyping;
            pad.Hint = ShowTransientHint;
            pad.Pan = delegate(double dx, double dy)
            {
                viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset + dx);
                viewport.ScrollToVerticalOffset(viewport.VerticalOffset + dy);
            };
            pad.ZoomByWheel = delegate(int delta, Point pt)
            {
                Zoom(delta > 0 ? 1.2 : 1.0 / 1.2, pt);
            };

            SourceInitialized += OnWindowSourceInitialized;
            PreviewKeyDown += OnWindowPreviewKeyDown;
            PreviewMouseDown += OnWindowPreviewMouseDown;

            SelectTool(Tool.Arrow);
            PresentImage();
            ApplyTheme();
            ConfigureLayoutAndPlacement(screenRectDip);

            openEditors.Add(this);
        }

        public static void ApplyThemeAll()
        {
            var snapshot = new List<InlineEditorWindow>(openEditors);
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (!snapshot[i].IsClosed) snapshot[i].ApplyTheme();
            }
        }

        public static void CloseAll()
        {
            var snapshot = new List<InlineEditorWindow>(openEditors);
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (!snapshot[i].IsClosed) snapshot[i].CancelEdit();
            }
        }

        static FrameworkElement CreateGripDots()
        {
            var grid = new Grid { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
            for (int row = 0; row < 2; row++)
            {
                for (int col = 0; col < 3; col++)
                {
                    var dot = new Ellipse
                    {
                        Width = 2.2,
                        Height = 2.2,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(col * 3.6, row * 4.4 + 1.4, 0, 0)
                    };
                    dot.SetResourceReference(Shape.FillProperty, "Quiet");
                    grid.Children.Add(dot);
                }
            }
            return grid;
        }

        static Border CreateVerticalDivider(double horizontalMargin)
        {
            var rule = new Border
            {
                Width = 1,
                Height = 18,
                Margin = new Thickness(horizontalMargin, 0, horizontalMargin, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            rule.SetResourceReference(Border.BackgroundProperty, "Rule");
            return rule;
        }

        void AddToolButton(Panel host, Tool kind, string name, string tooltip)
        {
            var btn = new Button
            {
                Width = 32,
                Height = 30,
                MinHeight = 0,
                Padding = new Thickness(0),
                Margin = new Thickness(1, 0, 1, 0),
                ToolTip = tooltip,
                Content = UI.Symbol(kind.ToString(), 17)
            };
            AutomationProperties.SetName(btn, name);
            btn.Click += delegate { SelectTool(kind); };
            host.Children.Add(btn);
            toolButtons[kind] = btn;
        }

        static Button CreateIconSquareButton(string symbol, string tooltip, string automationName, Action clicked)
        {
            var btn = new Button
            {
                Width = 32,
                Height = 30,
                MinHeight = 0,
                Padding = new Thickness(0),
                Margin = new Thickness(1, 0, 1, 0),
                ToolTip = tooltip,
                Content = UI.Symbol(symbol, 16)
            };
            AutomationProperties.SetName(btn, automationName);
            btn.Click += delegate { clicked(); };
            return btn;
        }

        static Button CreateActionButton(string label, string icon, string styleKey, string tooltip, Action clicked)
        {
            var btn = new Button
            {
                Style = UI.Style(styleKey),
                MinHeight = 0,
                Height = 30,
                Padding = styleKey == "Primary" ? new Thickness(12, 0, 12, 0) : new Thickness(9, 0, 9, 0),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 12.5
            };
            UI.SetIcon(btn, icon, label, tooltip, 14);
            btn.Click += delegate { clicked(); };
            return btn;
        }

        void OnWindowSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            long ex = PinNative.GetExStyle(hwnd);
            ex |= PinNative.WS_EX_TOOLWINDOW | PinNative.WS_EX_TOPMOST;
            ex &= ~PinNative.WS_EX_APPWINDOW;
            PinNative.SetExStyle(hwnd, ex);
            PinNative.SetWindowPos(hwnd, PinNative.HWND_TOPMOST, 0, 0, 0, 0,
                PinNative.SWP_NOMOVE | PinNative.SWP_NOSIZE | PinNative.SWP_NOACTIVATE |
                PinNative.SWP_NOOWNERZORDER | PinNative.SWP_FRAMECHANGED);
        }

        public void ApplyTheme()
        {
            bool night = UI.Night;
            imageShadow.Opacity = night ? 0.45 : 0.24;
            toolbarShadow.Opacity = night ? 0.45 : 0.24;

            imageCard.Background = UI.Paint(night ? "#131C28" : "#FFFFFF");
            imageCard.BorderBrush = UI.Paint(night ? "#CC54E3C8" : "#CC00786E");

            dragHeader.Background = UI.Paint(night ? "#182332" : "#F3F8F9");
            dragHeader.BorderBrush = UI.Paint(night ? "#29384B" : "#DCE7EA");
            sizeText.Foreground = UI.Paint(night ? "#DCE8F2" : "#1F3B43");
            dragHintText.Foreground = UI.Paint(night ? "#7F95AA" : "#6B838B");
            zoomResetBtn.Foreground = UI.Paint(night ? "#9BB2C6" : "#4E6A73");

            toolbarCard.Background = UI.Paint(night ? "#F4151F2D" : "#FAFFFFFF");
            toolbarCard.BorderBrush = UI.Paint(night ? "#42586F" : "#C4D6DC");
            toolbarRule.Background = UI.Paint(night ? "#28374A" : "#E1EAEC");
            statusHint.Foreground = UI.Paint(night ? "#8FA5B8" : "#607982");

            UpdateToolHighlight();
            RefreshOptions();
        }

        void ConfigureLayoutAndPlacement(Rect screenRectDip)
        {
            Point refPt = (screenRectDip.Width > 0 && screenRectDip.Height > 0)
                ? new Point(screenRectDip.Left + screenRectDip.Width * 0.5, screenRectDip.Top + screenRectDip.Height * 0.5)
                : PinNative.CursorPositionDip();
            Rect work = PinNative.WorkAreaDipForScreenPoint(refPt);

            double shadowPad = ShadowMargin * 2.0;
            double borderTotal = ImageBorderThickness * 2.0;
            double maxToolbarAllowed = Math.Max(320.0, work.Width - shadowPad - 8.0);
            toolbarCard.MinWidth = Math.Min(MinToolbarWidth, maxToolbarAllowed);
            toolbarCard.MaxWidth = maxToolbarAllowed;
            toolbarCard.Measure(new Size(maxToolbarAllowed, double.PositiveInfinity));
            double toolbarW = Math.Ceiling(Math.Max(toolbarCard.MinWidth, toolbarCard.DesiredSize.Width));
            double toolbarH = Math.Ceiling(Math.Max(84.0, toolbarCard.DesiredSize.Height));

            double naturalW = (screenRectDip.Width >= 8.0 && screenRectDip.Height >= 8.0)
                ? screenRectDip.Width
                : output.Width / dpiScale;
            double naturalH = (screenRectDip.Width >= 8.0 && screenRectDip.Height >= 8.0)
                ? screenRectDip.Height
                : output.Height / dpiScale;

            baseRatio = Math.Min(naturalW / Math.Max(1.0, output.Width), naturalH / Math.Max(1.0, output.Height));
            if (baseRatio <= 0.01) baseRatio = 1.0 / dpiScale;

            double maxImgW = Math.Max(MinViewportSide, work.Width - shadowPad - borderTotal - 8.0);
            double maxImgH = Math.Max(MinViewportSide, work.Height - shadowPad - borderTotal - HeaderHeight - ToolbarGap - toolbarH - 8.0);
            double fitScale = Math.Min(1.0, Math.Min(maxImgW / (output.Width * baseRatio), maxImgH / (output.Height * baseRatio)));
            baseRatio = baseRatio * fitScale;
            ratio = baseRatio;

            viewportWidthDip = Math.Max(MinViewportSide, Math.Round(output.Width * baseRatio));
            viewportHeightDip = Math.Max(MinViewportSide, Math.Round(output.Height * baseRatio));
            viewport.Width = viewportWidthDip;
            viewport.Height = viewportHeightDip;
            ResizeCanvasToRatio();

            dragHintText.Visibility = viewportWidthDip >= 210.0 ? Visibility.Visible : Visibility.Collapsed;
            zoomResetBtn.Visibility = viewportWidthDip >= 130.0 ? Visibility.Visible : Visibility.Collapsed;

            double imageCardW = viewportWidthDip + borderTotal;
            double imageCardH = HeaderHeight + viewportHeightDip + borderTotal;
            double contentW = Math.Max(imageCardW, toolbarW);
            double contentH = imageCardH + ToolbarGap + toolbarH;
            toolbarCard.MaxWidth = contentW;

            Width = Math.Ceiling(contentW + shadowPad);
            Height = Math.Ceiling(contentH + shadowPad);

            imageOffsetInWindowX = ShadowMargin + (contentW - imageCardW) * 0.5 + ImageBorderThickness;
            imageOffsetInWindowY = ShadowMargin + ImageBorderThickness + HeaderHeight;

            double targetLeft;
            double targetTop;
            if (screenRectDip.Width > 0 && screenRectDip.Height > 0)
            {
                targetLeft = screenRectDip.Left - imageOffsetInWindowX;
                targetTop = screenRectDip.Top - imageOffsetInWindowY;
            }
            else
            {
                targetLeft = work.Left + (work.Width - Width) * 0.5;
                targetTop = work.Top + (work.Height - Height) * 0.5;
            }

            double maxLeft = Math.Max(work.Left, work.Right - Width);
            double maxTop = Math.Max(work.Top, work.Bottom - Height);
            Left = Math.Max(work.Left, Math.Min(maxLeft, targetLeft));
            Top = Math.Max(work.Top, Math.Min(maxTop, targetTop));
        }

        void PresentImage()
        {
            if (output == null || state == null) return;
            pad.Area = state.Visible;
            pad.Image = Pixels.UpdateView(output, pad.Image);
            pad.InvalidateVisual();
            ShowEraserBase();
            sizeText.Text = output.Width + " × " + output.Height;
            undoBtn.IsEnabled = state.CanUndo;
            redoBtn.IsEnabled = state.CanRedo;
            if (pad.Mode == Tool.Number) RefreshOptions();
        }

        void ResizeCanvasToRatio()
        {
            if (output == null) return;
            pad.Width = Math.Max(1.0, Math.Round(output.Width * ratio * dpiScale) / dpiScale);
            pad.Height = Math.Max(1.0, Math.Round(output.Height * ratio * dpiScale) / dpiScale);
            entryLayer.Width = pad.Width;
            entryLayer.Height = pad.Height;
            zoomResetBtn.Content = Math.Max(1, (int)Math.Round(ratio * 100.0 * dpiScale)) + "%";
            if (entry != null) PositionEntry();
        }

        void ResetZoom()
        {
            if (output == null) return;
            EndTyping(true);
            ratio = baseRatio;
            ResizeCanvasToRatio();
            viewport.ScrollToHome();
        }

        void Zoom(double factor, Point? at)
        {
            if (output == null) return;
            EndTyping(true);
            double cx = viewport.ViewportWidth * 0.5;
            double cy = viewport.ViewportHeight * 0.5;
            Point p = at ?? viewport.TranslatePoint(new Point(cx, cy), pad);
            Point aim = pad.TranslatePoint(p, viewport);
            double rx = p.X / Math.Max(1.0, pad.Width);
            double ry = p.Y / Math.Max(1.0, pad.Height);
            double minR = Math.Min(baseRatio, 0.25 / dpiScale);
            double maxR = 6.0 / dpiScale;
            ratio = Math.Max(minR, Math.Min(maxR, ratio * factor));
            ResizeCanvasToRatio();
            viewport.UpdateLayout();
            viewport.ScrollToHorizontalOffset(Math.Max(0.0, rx * pad.Width - aim.X));
            viewport.ScrollToVerticalOffset(Math.Max(0.0, ry * pad.Height - aim.Y));
        }

        public void SelectTool(Tool tool)
        {
            if (IsClosed) return;
            EndTyping(true);
            pad.UpdateTool(tool);
            UpdateToolHighlight();
            RefreshOptions();
            ShowEraserBase();
        }

        void UpdateToolHighlight()
        {
            Tool current = pad.Mode;
            foreach (var pair in toolButtons)
            {
                bool active = pair.Key == current;
                Button b = pair.Value;
                if (active) b.SetResourceReference(Control.BackgroundProperty, "Pale");
                else b.Background = Brushes.Transparent;
                b.SetResourceReference(Control.ForegroundProperty, active ? "Green" : "Ink");
            }
        }

        void ShowEraserBase()
        {
            pad.Unmarked = null;
            if (pad.Mode == Tool.Erase && original != null && state != null)
            {
                using (var raw = Pixels.Crop(original, state.Visible))
                    pad.Unmarked = Pixels.Source(raw);
            }
        }

        void RefreshOptions()
        {
            propsPanel.Children.Clear();
            Tool mode = pad.Mode;
            int index = mode == Tool.Highlighter ? markerIndex : inkIndex;
            pad.Ink = UI.ColorOf(Palette[index]);
            int[] scale;
            if (!Sizes.TryGetValue(mode, out scale)) scale = new[] { 2, 4, 7 };
            pad.WidthPx = scale[weight];

            if (mode == Tool.Cover)
            {
                var tip = UI.Label("拖动框选，纯黑色块完全遮盖敏感内容", 12, false, "Quiet");
                tip.Margin = new Thickness(4, 0, 0, 0);
                propsPanel.Children.Add(tip);
                return;
            }

            if (mode != Tool.Pixelate && mode != Tool.Erase)
            {
                for (int i = 0; i < Palette.Length; i++)
                {
                    int colorIdx = i;
                    var btn = new Button
                    {
                        Width = 24,
                        Height = 26,
                        MinHeight = 0,
                        Padding = new Thickness(0),
                        ToolTip = ColorNames[i]
                    };
                    AutomationProperties.SetName(btn, ColorNames[i]);
                    var dot = new Ellipse
                    {
                        Width = 14,
                        Height = 14,
                        Fill = UI.Paint(Palette[i]),
                        Stroke = UI.Paint("#505D7E89"),
                        StrokeThickness = 0.8
                    };
                    var ring = new Border
                    {
                        Width = 20,
                        Height = 20,
                        CornerRadius = new CornerRadius(10),
                        Child = dot,
                        BorderThickness = new Thickness(1.6),
                        BorderBrush = Brushes.Transparent
                    };
                    if (i == index) ring.SetResourceReference(Border.BorderBrushProperty, "Ink");
                    btn.Content = ring;
                    btn.Click += delegate
                    {
                        if (mode == Tool.Highlighter) markerIndex = colorIdx;
                        else inkIndex = colorIdx;
                        RefreshOptions();
                    };
                    propsPanel.Children.Add(btn);
                }
                propsPanel.Children.Add(CreateVerticalDivider(5));
            }
            else
            {
                var lbl = UI.Label(mode == Tool.Erase ? "橡皮大小" : "色块大小", 12, false, "Quiet");
                lbl.Margin = new Thickness(4, 0, 8, 0);
                propsPanel.Children.Add(lbl);
            }

            string[] sizeLabels = { "小", "中", "大" };
            for (int i = 0; i < 3; i++)
            {
                int wIdx = i;
                var btn = new Button
                {
                    Width = 26,
                    Height = 26,
                    MinHeight = 0,
                    Padding = new Thickness(0),
                    Margin = new Thickness(1, 0, 1, 0),
                    FontSize = 11.5,
                    ToolTip = scale[i] + " px"
                };
                if (weight == wIdx) btn.SetResourceReference(Control.BackgroundProperty, "Pale");
                AutomationProperties.SetName(btn, sizeLabels[i]);
                if (mode == Tool.Text || mode == Tool.Number || mode == Tool.Pixelate)
                {
                    btn.Content = sizeLabels[i];
                }
                else
                {
                    var circle = new Ellipse { Width = 4.5 + 2.8 * i, Height = 4.5 + 2.8 * i };
                    circle.SetResourceReference(Shape.FillProperty, weight == wIdx ? "Green" : "Quiet");
                    btn.Content = circle;
                }
                btn.Click += delegate { weight = wIdx; RefreshOptions(); };
                propsPanel.Children.Add(btn);
            }
        }

        void ShowTransientHint(string text)
        {
            if (statusHint != null && !String.IsNullOrEmpty(text))
                statusHint.Text = text;
        }

        public void AddEditForTest(Edit edit)
        {
            if (edit == null) throw new ArgumentNullException("edit");
            CommitGesture(edit);
        }

        void CommitGesture(Edit op)
        {
            if (IsClosed || state == null || original == null || output == null || op == null) return;
            try
            {
                if (op.Kind == Tool.Number && String.IsNullOrEmpty(op.Text))
                    op.Text = state.NextNumber().ToString(CultureInfo.InvariantCulture);
                if (op.Kind == Tool.Erase && !state.Modified)
                {
                    ShowTransientHint("橡皮擦只擦除标注，遮挡原图请用遮盖");
                    return;
                }
                Scene next = state.Next(op);
                D.Bitmap rendered = Painter.Flatten(original, next);
                output.Dispose();
                output = rendered;
                state = next;
                hasPendingChanges = true;
                PresentImage();
            }
            catch (Exception ex)
            {
                UI.Error(this, ex);
            }
        }

        public void Undo()
        {
            MoveHistory(-1);
        }

        public void Redo()
        {
            MoveHistory(1);
        }

        void MoveHistory(int step)
        {
            if (IsClosed || state == null || original == null || output == null) return;
            if ((step < 0 && !state.CanUndo) || (step > 0 && !state.CanRedo)) return;
            EndTyping(true);
            pad.Cancel();
            try
            {
                Scene next = state.Jump(step);
                D.Bitmap rendered = Painter.Flatten(original, next);
                output.Dispose();
                output = rendered;
                state = next;
                hasPendingChanges = true;
                PresentImage();
            }
            catch (Exception ex)
            {
                UI.Error(this, ex);
            }
        }

        internal void StartTyping(D.Point pixel)
        {
            if (IsClosed || output == null) return;
            EndTyping(true);
            anchor = pixel;
            var foreground = new SolidColorBrush(pad.Ink);
            entry = new TextBox
            {
                FontWeight = FontWeights.Bold,
                FontSize = Math.Max(14, Math.Min(88, pad.WidthPx * ratio)),
                Foreground = foreground,
                CaretBrush = foreground,
                Background = pad.Ink.G > 180 ? UI.Paint("#E5162131") : UI.Paint("#ECFFFFFF"),
                BorderBrush = UI.Brush("Green"),
                AcceptsReturn = true,
                Padding = new Thickness(3, 1, 3, 1),
                MaxLength = 4096,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                ToolTip = "回车确认，Shift + 回车换行，Esc 取消"
            };
            entryLayer.Children.Add(entry);
            PositionEntry();
            entry.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    EndTyping(false);
                }
                else if (e.Key == Key.Return && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                {
                    e.Handled = true;
                    EndTyping(true);
                }
            };
            entry.LostKeyboardFocus += delegate(object sender, KeyboardFocusChangedEventArgs e)
            {
                if (sender == entry) EndTyping(true);
            };
            entry.Focus();
            Keyboard.Focus(entry);
        }

        void PositionEntry()
        {
            if (entry == null) return;
            double x = (anchor.X - pad.Area.X) * ratio;
            double y = (anchor.Y - pad.Area.Y) * ratio;
            double w = Math.Max(1.0, pad.Width);
            double h = Math.Max(1.0, pad.Height);
            x = Math.Max(0.0, Math.Min(Math.Max(0.0, w - 95.0), x - 4.0));
            y = Math.Max(0.0, Math.Min(Math.Max(0.0, h - entry.FontSize * 1.7 - 10.0), y - 3.0));
            Canvas.SetLeft(entry, x);
            Canvas.SetTop(entry, y);
            entry.MinWidth = Math.Min(100.0, Math.Max(20.0, w - x));
            entry.MaxWidth = Math.Max(20.0, w - x);
            entry.MaxHeight = Math.Max(24.0, h - y);
        }

        internal void EndTyping(bool save)
        {
            if (entry == null) return;
            TextBox box = entry;
            entry = null;
            entryLayer.Children.Remove(box);
            if (!save || state == null || output == null || String.IsNullOrWhiteSpace(box.Text)) return;

            string text = box.Text.TrimEnd();
            Color color = pad.Ink;
            D.Rectangle area = state.Visible;
            int x = anchor.X;
            int y = anchor.Y;
            using (var font = new D.Font("Microsoft YaHei UI", pad.WidthPx, D.FontStyle.Bold, D.GraphicsUnit.Pixel))
            using (var g = D.Graphics.FromImage(output))
            {
                D.SizeF measured = g.MeasureString(text, font, new D.SizeF(1000000, 1000000), D.StringFormat.GenericTypographic);
                x = Math.Max(area.Left, Math.Min(x, area.Right - (int)Math.Ceiling(measured.Width) - 1));
                y = Math.Max(area.Top, Math.Min(y, area.Bottom - (int)Math.Ceiling(measured.Height) - 1));
            }
            CommitGesture(new Edit
            {
                Kind = Tool.Text,
                X = x,
                Y = y,
                X2 = x,
                Y2 = y,
                Width = pad.WidthPx,
                Text = text,
                Color = D.Color.FromArgb(255, color.R, color.G, color.B).ToArgb()
            });
        }

        void PersistEdits()
        {
            EndTyping(true);
            if (hasPendingChanges && state != null && output != null)
            {
                store.Save(shot, state, output);
                hasPendingChanges = false;
            }
            // Flush background PictureOutput writer synchronously before ClipBatch references shot.Picture.
            store.OutputFiles.Flush();
            if (onPersisted != null) onPersisted(shot);
        }

        public void CommitAndComplete()
        {
            if (IsClosed || busyModal) return;
            try
            {
                PersistEdits();
                if (output != null && clipBatch != null)
                    clipBatch.RecordEdited(shot, output);
                Outcome = InlineEditorOutcome.Completed;
                CloseSafely();
            }
            catch (Exception ex)
            {
                UI.Error(this, ex);
            }
        }

        public PinWindow PinAndComplete()
        {
            if (IsClosed || busyModal) return CreatedPin;
            try
            {
                PersistEdits();
                if (output != null && clipBatch != null)
                    clipBatch.RecordEdited(shot, output, "已置顶并复制到剪贴板");

                Point pinCenter = new Point(
                    (double.IsNaN(Left) ? 0.0 : Left) + imageOffsetInWindowX + viewportWidthDip * 0.5,
                    (double.IsNaN(Top) ? 0.0 : Top) + imageOffsetInWindowY + viewportHeightDip * 0.5);

                PinWindow pinned = null;
                if (output != null && pinManager != null)
                    pinned = pinManager.Pin(Pixels.Source(output), shot.FileLabel, shot.Id, pinCenter);

                CreatedPin = pinned;
                Outcome = InlineEditorOutcome.Pinned;
                CloseSafely();
                return pinned;
            }
            catch (Exception ex)
            {
                UI.Error(this, ex);
                return null;
            }
        }

        public void CancelEdit()
        {
            if (IsClosed) return;
            EndTyping(false);
            pad.Cancel();
            Outcome = InlineEditorOutcome.Cancelled;
            CloseSafely();
        }

        void SaveAs()
        {
            if (IsClosed || busyModal || output == null) return;
            EndTyping(true);
            busyModal = true;
            try
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "保存当前图片",
                    Filter = "PNG 图片|*.png",
                    AddExtension = true,
                    DefaultExt = ".png",
                    FileName = shot.FileLabel + ".png",
                    InitialDirectory = store.Pictures,
                    OverwritePrompt = true
                };
                if (dialog.ShowDialog(this) != true) return;
                string fullTarget = System.IO.Path.GetFullPath(dialog.FileName);
                if (String.Equals(fullTarget, shot.Picture, StringComparison.OrdinalIgnoreCase))
                {
                    PersistEdits();
                    if (PictureOutput.Owned(shot, shot.Picture))
                    {
                        ShowTransientHint("已保存到原图路径");
                        return;
                    }
                    throw new IOException("同名文件已在外部更改，请选用另一个文件名。");
                }
                if (fullTarget.StartsWith(store.Root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请在历史记录目录之外另存图片。");
                Files.Png(fullTarget, output);
                ShowTransientHint("已另存 PNG");
            }
            catch (Exception ex)
            {
                UI.Error(this, ex);
            }
            finally
            {
                busyModal = false;
            }
        }

        void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (entry != null && !entry.IsMouseOver) EndTyping(true);
        }

        void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (IsClosed || busyModal) return;
            if (entry != null || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;

            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (pad.Drawing) { pad.Cancel(); return; }
                CancelEdit();
                return;
            }
            if (e.Key == Key.Return && Keyboard.Modifiers == ModifierKeys.None && !pad.Drawing)
            {
                if (Keyboard.FocusedElement == cancelBtn || Keyboard.FocusedElement == pinBtn || Keyboard.FocusedElement == saveBtn)
                    return;
                e.Handled = true;
                CommitAndComplete();
                return;
            }
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                switch (e.Key)
                {
                    case Key.Z:
                        Undo();
                        e.Handled = true;
                        break;
                    case Key.Y:
                        Redo();
                        e.Handled = true;
                        break;
                    case Key.C:
                        CommitAndComplete();
                        e.Handled = true;
                        break;
                    case Key.S:
                        SaveAs();
                        e.Handled = true;
                        break;
                }
            }
        }

        void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (IsClosed || e.ChangedButton != MouseButton.Left) return;
            if (zoomResetBtn.IsMouseOver) return;
            EndTyping(true);
            PinNative.GetCursorPos(out dragStartCursorPx);
            dragStartLeft = double.IsNaN(Left) ? 0.0 : Left;
            dragStartTop = double.IsNaN(Top) ? 0.0 : Top;
            draggingWindow = true;
            dragHeader.CaptureMouse();
            e.Handled = true;
        }

        void OnHeaderMouseMove(object sender, MouseEventArgs e)
        {
            if (!draggingWindow) return;
            PinNative.POINT nowPx;
            if (!PinNative.GetCursorPos(out nowPx)) return;
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double sx = dpi.DpiScaleX > 0.1 ? dpi.DpiScaleX : dpiScale;
            double sy = dpi.DpiScaleY > 0.1 ? dpi.DpiScaleY : dpiScale;
            double nextLeft = dragStartLeft + (nowPx.X - dragStartCursorPx.X) / sx;
            double nextTop = dragStartTop + (nowPx.Y - dragStartCursorPx.Y) / sy;

            Rect vs = PinNative.VirtualScreenDip();
            double minLeft = vs.Left - Width + 64.0;
            double maxLeft = vs.Right - 64.0;
            double minTop = vs.Top;
            double maxTop = vs.Bottom - 48.0;
            Left = Math.Max(minLeft, Math.Min(maxLeft, nextLeft));
            Top = Math.Max(minTop, Math.Min(maxTop, nextTop));
            e.Handled = true;
        }

        void OnHeaderMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!draggingWindow || e.ChangedButton != MouseButton.Left) return;
            EndHeaderDrag();
            e.Handled = true;
        }

        void OnHeaderLostMouseCapture(object sender, MouseEventArgs e)
        {
            if (draggingWindow) EndHeaderDrag();
        }

        void EndHeaderDrag()
        {
            draggingWindow = false;
            if (dragHeader.IsMouseCaptured) dragHeader.ReleaseMouseCapture();
        }

        void CloseSafely()
        {
            if (IsClosed) return;
            IsClosed = true;
            EndTyping(false);
            pad.Cancel();
            EndHeaderDrag();
            openEditors.Remove(this);
            try { Close(); } catch (InvalidOperationException) { }
            DisposeBitmaps();
        }

        void DisposeBitmaps()
        {
            pad.Image = null;
            pad.Unmarked = null;
            if (original != null) { original.Dispose(); original = null; }
            if (output != null) { output.Dispose(); output = null; }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (Outcome == InlineEditorOutcome.None) Outcome = InlineEditorOutcome.Cancelled;
            IsClosed = true;
            EndTyping(false);
            pad.Cancel();
            EndHeaderDrag();
            openEditors.Remove(this);
            DisposeBitmaps();
            base.OnClosed(e);
        }
    }
}
