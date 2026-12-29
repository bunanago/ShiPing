using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShiPing
{
    internal enum CaptureMode { Region, Text, Screen, Last, Delayed }
    internal enum CaptureAction { None, CopySilent, TextOcr, InlineEdit }

    internal sealed class PinnedCapture : IDisposable
    {
        public Bitmap Image { get; private set; }
        public Rectangle ScreenBoundsPx { get; private set; }
        public PinnedCapture(Bitmap image, Rectangle screenBoundsPx)
        {
            Image = image;
            ScreenBoundsPx = screenBoundsPx;
        }
        public void Dispose()
        {
            if (Image != null)
            {
                Image.Dispose();
                Image = null;
            }
        }
    }

    internal sealed class CaptureResult : IDisposable
    {
        public CaptureAction Action { get; set; }
        public Bitmap Image { get; set; }
        public Rectangle ScreenBoundsPx { get; set; }
        public bool Recognize { get; set; }
        public readonly List<PinnedCapture> PinnedCaptures = new List<PinnedCapture>();
        public bool HasAny { get { return Image != null || PinnedCaptures.Count > 0; } }
        public void Dispose()
        {
            if (Image != null)
            {
                Image.Dispose();
                Image = null;
            }
            for (int i = 0; i < PinnedCaptures.Count; i++)
                PinnedCaptures[i].Dispose();
            PinnedCaptures.Clear();
        }
    }

    internal static class DesktopCapture
    {
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        internal static Rectangle LastArea;

        internal static System.Windows.Rect ScreenRectPxToDip(Rectangle px)
        {
            var tl = PinManager.ScreenPixelsToDip(px.Left, px.Top);
            var br = PinManager.ScreenPixelsToDip(px.Right, px.Bottom);
            return new System.Windows.Rect(
                tl.X,
                tl.Y,
                Math.Max(1.0, br.X - tl.X),
                Math.Max(1.0, br.Y - tl.Y));
        }

        internal static System.Windows.Point ScreenCenterPxToDip(Rectangle px)
        {
            var r = ScreenRectPxToDip(px);
            return new System.Windows.Point(r.Left + r.Width * 0.5, r.Top + r.Height * 0.5);
        }

        public static Bitmap Read(Rectangle desktop)
        {
            Pixels.CheckSize(desktop.Width, desktop.Height);
            DwmFlush();
            var image = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (var g = Graphics.FromImage(image))
                    g.CopyFromScreen(desktop.Location, Point.Empty, desktop.Size, CopyPixelOperation.SourceCopy);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        internal static T WithPinsHiddenForCapture<T>(PinManager manager, Func<T> action)
        {
            bool managed = manager != null && manager.Count > 0 && !manager.HiddenForCapture;
            if (managed)
            {
                manager.SetHiddenForCapture(true);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }),
                    System.Windows.Threading.DispatcherPriority.Render);
                DwmFlush();
                System.Threading.Thread.Sleep(60);
                DwmFlush();
            }
            try
            {
                return action();
            }
            finally
            {
                if (managed)
                    manager.SetHiddenForCapture(false);
                else if (manager != null && !manager.HiddenForCapture)
                    manager.RestoreTopmostAll();
            }
        }

        internal static CaptureResult BuildResult(Bitmap frame, Rectangle desktop, RegionPicker chooser)
        {
            if (frame == null || chooser == null) return null;
            var result = new CaptureResult();
            try
            {
                var pins = chooser.PinnedRegions;
                for (int i = 0; i < pins.Count; i++)
                {
                    var pinRect = Rectangle.Intersect(pins[i], new Rectangle(Point.Empty, frame.Size));
                    if (pinRect.Width < 1 || pinRect.Height < 1) continue;
                    using (var part = frame.Clone(pinRect, PixelFormat.Format32bppRgb))
                    {
                        var screenRect = new Rectangle(pinRect.X + desktop.X, pinRect.Y + desktop.Y, pinRect.Width, pinRect.Height);
                        result.PinnedCaptures.Add(new PinnedCapture(Pixels.Copy(part), screenRect));
                        LastArea = screenRect;
                    }
                }
                if (chooser.Chosen.Width > 0 && chooser.Chosen.Height > 0)
                {
                    var rect = Rectangle.Intersect(chooser.Chosen, new Rectangle(Point.Empty, frame.Size));
                    if (rect.Width > 0 && rect.Height > 0)
                    {
                        var screenRect = new Rectangle(rect.X + desktop.X, rect.Y + desktop.Y, rect.Width, rect.Height);
                        LastArea = screenRect;
                        using (var part = frame.Clone(rect, PixelFormat.Format32bppRgb))
                            result.Image = Pixels.Copy(part);
                        result.ScreenBoundsPx = screenRect;
                        result.Recognize = chooser.Recognize;
                        result.Action = chooser.Action != CaptureAction.None
                            ? chooser.Action
                            : (chooser.Recognize ? CaptureAction.TextOcr : CaptureAction.CopySilent);
                    }
                }
                if (!result.HasAny)
                {
                    result.Dispose();
                    return null;
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        public static CaptureResult CaptureSession(CaptureMode mode, Rectangle monitor)
        {
            return WithPinsHiddenForCapture(PinManager.Shared, () =>
            {
                var desktop = SystemInformation.VirtualScreen;
                if (mode == CaptureMode.Screen)
                {
                    using (var raw = Read(monitor))
                    {
                        return new CaptureResult
                        {
                            Action = CaptureAction.CopySilent,
                            Image = Pixels.Copy(raw),
                            ScreenBoundsPx = monitor
                        };
                    }
                }
                if (mode == CaptureMode.Last && !LastArea.IsEmpty && desktop.Contains(LastArea))
                {
                    using (var raw = Read(LastArea))
                    {
                        return new CaptureResult
                        {
                            Action = CaptureAction.CopySilent,
                            Image = Pixels.Copy(raw),
                            ScreenBoundsPx = LastArea
                        };
                    }
                }
                using (var frame = Read(desktop))
                {
                    PinManager.Shared.PauseTopmost(true);
                    try
                    {
                        using (var chooser = new RegionPicker(frame, desktop, mode == CaptureMode.Text ? PickMode.Text : PickMode.Smart))
                        {
                            if (chooser.ShowDialog() != DialogResult.OK) return null;
                            return BuildResult(frame, desktop, chooser);
                        }
                    }
                    finally
                    {
                        PinManager.Shared.PauseTopmost(false);
                    }
                }
            });
        }

        public static Bitmap Capture(CaptureMode mode, Rectangle monitor, out bool recognize)
        {
            using (var result = CaptureSession(mode, monitor))
            {
                if (result == null || result.Image == null)
                {
                    recognize = false;
                    return null;
                }
                recognize = result.Recognize;
                var bmp = result.Image;
                result.Image = null;
                return bmp;
            }
        }
    }

    // The picker has one physical-pixel coordinate system, even for a virtual desktop with a negative origin.
    internal class RegionPicker : Form
    {
        const int DragThreshold = 4;
        readonly Bitmap frame;
        readonly Rectangle desktop;
        readonly float scale;
        readonly Font label;
        readonly Font digits;
        readonly List<Rectangle> pinnedRegions = new List<Rectangle>();
        static readonly Color accent = Color.FromArgb(51, 237, 196);
        static readonly Color editAccent = Color.FromArgb(99, 210, 250);
        static readonly Color dark = Color.FromArgb(17, 32, 46);
        Point pointer, start;
        bool dragging;
        bool dragMoved;
        MouseButtons dragButton = MouseButtons.None;
        bool ready;
        PickMode mode;
        CaptureSelection preview;
        Rectangle whole, doneBtn, cancel, panel, smart, imageOnly, tip, barMonitor;
        bool barHasPins;
        Point barOffset;
        bool moveBar, missedLine;
        protected Rectangle TextButton { get; private set; }
        protected Rectangle DoneButton { get { return doneBtn; } }
        protected Rectangle CancelActionButton { get { return cancel; } }
        protected Rectangle WholeButton { get { return whole; } }
        public Rectangle Chosen { get; private set; }
        public bool Recognize { get; private set; }
        public CaptureAction Action { get; private set; }
        public IList<Rectangle> PinnedRegions { get { return new List<Rectangle>(pinnedRegions); } }
        internal string CurrentHintText { get { return ResolveHintText(); } }
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        int D(float n) { return (int)Math.Round(n * scale); }

        public RegionPicker(Bitmap image, Rectangle desktop, PickMode mode = PickMode.Smart)
        {
            frame = image;
            this.mode = mode;
            this.desktop = desktop;
            int smallestWidth = Int32.MaxValue;
            foreach (var screen in Screen.AllScreens) smallestWidth = Math.Min(smallestWidth, screen.Bounds.Width);
            scale = Math.Min(Math.Max(1f, GetDpiForSystem() / 96f), Math.Max(0.8f, Math.Min(smallestWidth, desktop.Width) / 400f));
            Text = "拾屏 · 框选截图";
            label = new Font("Microsoft YaHei UI", D(13), FontStyle.Regular, GraphicsUnit.Pixel);
            digits = new Font("Segoe UI", D(13), FontStyle.Bold, GraphicsUnit.Pixel);
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false; TopMost = true; KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Bounds = desktop;
            Cursor = mode == PickMode.Text ? Cursors.IBeam : Cursors.Cross;
            pointer = new Point(MousePosition.X - desktop.X, MousePosition.Y - desktop.Y);
            UpdatePanel(true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams options = base.CreateParams;
                options.ExStyle |= 0x80 | 0x08; // WS_EX_TOOLWINDOW | WS_EX_TOPMOST
                return options;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SetWindowPos(Handle, new IntPtr(-1), desktop.X, desktop.Y, desktop.Width, desktop.Height, 0x40);
            BringToFront();
            Activate();
            SetForegroundWindow(Handle);
            ready = true;
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (ready && !Disposing && DialogResult == DialogResult.None) Finish(pinnedRegions.Count > 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { label.Dispose(); digits.Dispose(); }
            base.Dispose(disposing);
        }

        static Rectangle ShrinkToFrame(Rectangle r, Size size)
        {
            return Rectangle.Intersect(r, new Rectangle(Point.Empty, size));
        }

        public static Rectangle Selection(Point a, Point b, Size size)
        {
            int x = b.X < 1 ? 0 : b.X >= size.Width - 1 ? size.Width : b.X;
            int y = b.Y < 1 ? 0 : b.Y >= size.Height - 1 ? size.Height : b.Y;
            if (a.X == size.Width - 1) a.X = size.Width;
            if (a.Y == size.Height - 1) a.Y = size.Height;
            return ShrinkToFrame(Edit.Bounds(a.X, a.Y, x, y), size);
        }

        Rectangle CurrentMonitor()
        {
            var m = Screen.FromPoint(new Point(pointer.X + desktop.X, pointer.Y + desktop.Y)).Bounds;
            m.Offset(-desktop.Left, -desktop.Top);
            var clipped = ShrinkToFrame(m, desktop.Size);
            return clipped.Width > 0 && clipped.Height > 0 ? clipped : new Rectangle(Point.Empty, desktop.Size);
        }

        void UpdatePanel(bool force = false)
        {
            var rect = CurrentMonitor();
            bool hasPins = pinnedRegions.Count > 0;
            if (!force && rect == barMonitor && !moveBar && panel.Width > 0 && barHasPins == hasPins) return;
            bool sameMonitor = rect == barMonitor && panel.Width > 0;
            barMonitor = rect;
            barHasPins = hasPins;
            int w = Math.Min(rect.Width - D(12), D(756)), h = D(46);
            int left = sameMonitor ? Math.Max(rect.Left, Math.Min(rect.Right - w, panel.Left)) : rect.Left + (rect.Width - w) / 2;
            int top = sameMonitor ? Math.Max(rect.Top, Math.Min(rect.Bottom - h, panel.Top)) : rect.Top + D(21);
            if (moveBar)
            {
                left = Math.Max(rect.Left, Math.Min(rect.Right - w, pointer.X - barOffset.X));
                top = Math.Max(rect.Top, Math.Min(rect.Bottom - h, pointer.Y - barOffset.Y));
            }
            panel = new Rectangle(left, top, w, h);
            int x = panel.Left + D(7), y = top + D(7), height = h - 2 * D(7);
            smart = new Rectangle(x, y, D(54), height);
            TextButton = new Rectangle(smart.Right + D(2), y, D(78), height);
            imageOnly = new Rectangle(TextButton.Right + D(2), y, D(64), height);
            if (hasPins)
            {
                cancel = new Rectangle(panel.Right - D(66), y, D(59), height);
                doneBtn = new Rectangle(cancel.Left - D(86), y, D(80), height);
                whole = Rectangle.Empty;
                tip = Rectangle.FromLTRB(imageOnly.Right + D(5), top, doneBtn.Left - D(5), panel.Bottom);
            }
            else
            {
                cancel = new Rectangle(panel.Right - D(78), y, D(71), height);
                whole = new Rectangle(cancel.Left - D(79), y, D(76), height);
                doneBtn = Rectangle.Empty;
                tip = Rectangle.FromLTRB(imageOnly.Right + D(5), top, whole.Left - D(5), panel.Bottom);
            }
        }

        string ResolveHintText()
        {
            if (pinnedRegions.Count > 0)
            {
                return tip.Width >= D(270)
                    ? "已置顶 " + pinnedRegions.Count + " 张 · 继续右键框选下一张，按 Esc 完成"
                    : "已置顶 " + pinnedRegions.Count + " 张 · Esc 完成";
            }
            if (missedLine) return "试试点「提取文字」";
            if (mode == PickMode.Text)
            {
                return tip.Width >= D(310)
                    ? "左键 横划取字 · 右键 连续置顶 · 中键 就地编辑"
                    : "横划单行 · 框选多行";
            }
            return tip.Width >= D(330)
                ? "左键 截屏复制 · 右键 连续置顶 · 中键 就地编辑 · Esc 结束"
                : "左键复制 · 右键置顶 · 中键编辑";
        }

        void FullScreen()
        {
            Chosen = CurrentMonitor();
            Recognize = mode == PickMode.Text;
            Action = Recognize ? CaptureAction.TextOcr : CaptureAction.CopySilent;
            Finish(true);
        }

        void Finish(bool ok)
        {
            ready = false;
            dragging = false;
            dragMoved = false;
            dragButton = MouseButtons.None;
            moveBar = false;
            Capture = false;
            DialogResult = ok ? DialogResult.OK : DialogResult.Cancel;
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                Finish(pinnedRegions.Count > 0);
                return;
            }
            if (e.KeyCode == Keys.Return && !dragging && !moveBar)
            {
                e.Handled = true;
                if (pinnedRegions.Count > 0) Finish(true);
                else FullScreen();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (dragging || moveBar) return;
            pointer = e.Location;
            UpdatePanel();
            if (e.Button == MouseButtons.Right)
            {
                missedLine = false;
                start = e.Location;
                dragButton = MouseButtons.Right;
                dragMoved = false;
                preview = new CaptureSelection(Rectangle.Empty, false, false);
                Capture = true;
                dragging = true;
                Invalidate();
                return;
            }
            if (e.Button == MouseButtons.Middle)
            {
                if (panel.Contains(pointer)) return;
                missedLine = false;
                start = e.Location;
                dragButton = MouseButtons.Middle;
                dragMoved = false;
                preview = new CaptureSelection(Rectangle.Empty, false, false);
                Capture = true;
                dragging = true;
                Invalidate();
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            missedLine = false;
            if (!doneBtn.IsEmpty && doneBtn.Contains(pointer)) { Finish(true); return; }
            if (!whole.IsEmpty && whole.Contains(pointer)) { FullScreen(); return; }
            if (cancel.Contains(pointer))
            {
                pinnedRegions.Clear();
                Chosen = Rectangle.Empty;
                Action = CaptureAction.None;
                Finish(false);
                return;
            }
            if (panel.Contains(pointer))
            {
                if (smart.Contains(pointer)) mode = PickMode.Smart;
                else if (TextButton.Contains(pointer)) mode = PickMode.Text;
                else if (imageOnly.Contains(pointer)) mode = PickMode.Image;
                else
                {
                    barOffset = new Point(pointer.X - panel.Left, pointer.Y - panel.Top);
                    moveBar = true;
                    Capture = true;
                }
                Invalidate();
                return;
            }
            start = e.Location;
            dragButton = MouseButtons.Left;
            dragMoved = false;
            preview = new CaptureSelection(Rectangle.Empty, false, false);
            Capture = true;
            dragging = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            pointer = e.Location;
            if (!dragging) UpdatePanel();
            else
            {
                int dx = Math.Abs(pointer.X - start.X), dy = Math.Abs(pointer.Y - start.Y);
                if (dx >= DragThreshold || dy >= DragThreshold) dragMoved = true;
                if (dragButton == MouseButtons.Left)
                    preview = TextSwipe.Select(frame, start, pointer, scale, mode);
                else if (dragButton == MouseButtons.Right || dragButton == MouseButtons.Middle)
                    preview = dragMoved
                        ? new CaptureSelection(Selection(start, pointer, frame.Size), false, false)
                        : new CaptureSelection(Rectangle.Empty, false, false);
            }
            if (moveBar || (!dragging && tip.Contains(pointer))) Cursor = Cursors.SizeAll;
            else if (!dragging && panel.Contains(pointer)) Cursor = Cursors.Hand;
            else if (dragging && dragButton == MouseButtons.Left && preview.IsLine) Cursor = Cursors.IBeam;
            else if (!dragging && mode == PickMode.Text) Cursor = Cursors.IBeam;
            else Cursor = Cursors.Cross;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && moveBar)
            {
                moveBar = false;
                Capture = false;
                Invalidate();
                return;
            }
            if (!dragging || e.Button != dragButton) return;
            pointer = e.Location;
            MouseButtons activeBtn = dragButton;
            bool moved = dragMoved || Math.Abs(pointer.X - start.X) >= DragThreshold || Math.Abs(pointer.Y - start.Y) >= DragThreshold;
            dragging = false;
            dragButton = MouseButtons.None;
            dragMoved = false;
            Capture = false;

            if (activeBtn == MouseButtons.Right)
            {
                preview = new CaptureSelection(Rectangle.Empty, false, false);
                if (!moved)
                {
                    Finish(pinnedRegions.Count > 0);
                    return;
                }
                var rect = Selection(start, pointer, frame.Size);
                if (rect.Width >= DragThreshold && rect.Height >= DragThreshold)
                {
                    pinnedRegions.Add(rect);
                    UpdatePanel(true);
                }
                Invalidate();
                return;
            }

            if (activeBtn == MouseButtons.Middle)
            {
                var rect = Selection(start, pointer, frame.Size);
                preview = new CaptureSelection(Rectangle.Empty, false, false);
                if (moved && rect.Width >= DragThreshold && rect.Height >= DragThreshold)
                {
                    Chosen = rect;
                    Recognize = false;
                    Action = CaptureAction.InlineEdit;
                    Finish(true);
                    return;
                }
                UpdatePanel();
                Invalidate();
                return;
            }

            preview = TextSwipe.Select(frame, start, pointer, scale, mode);
            if (!preview.Valid)
            {
                missedLine = mode == PickMode.Smart && Math.Abs(pointer.X - start.X) >= D(10);
                UpdatePanel();
                Invalidate();
                return;
            }
            Chosen = preview.Bounds;
            Recognize = preview.Recognize;
            Action = preview.Recognize ? CaptureAction.TextOcr : CaptureAction.CopySilent;
            Finish(true);
        }

        static void Rounded(Graphics g, Rectangle r, int radius, Color color)
        {
            using (var p = new GraphicsPath())
            using (var brush = new SolidBrush(color))
            {
                int d = radius * 2;
                p.AddArc(r.Left, r.Top, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                g.FillPath(brush, p);
            }
        }

        static void RoundedOutline(Graphics g, Rectangle r, int radius, Color color, float width)
        {
            using (var p = new GraphicsPath())
            using (var pen = new Pen(color, width))
            {
                int d = radius * 2;
                p.AddArc(r.Left, r.Top, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                g.DrawPath(pen, p);
            }
        }

        static void Center(Graphics g, string text, Rectangle rect, Font font, Color color)
        {
            TextRenderer.DrawText(g, text, font, rect, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        void DrawMode(Graphics g, Rectangle hit, string caption, PickMode kind)
        {
            bool selected = mode == kind;
            if (selected || hit.Contains(pointer))
                Rounded(g, hit, D(7), selected ? accent : Color.FromArgb(43, 66, 80));
            Center(g, caption, hit, label, selected ? dark : Color.White);
        }

        void DrawBar(Graphics g)
        {
            var shadow = panel; shadow.Inflate(D(2), D(2)); shadow.Offset(0, D(2));
            Rounded(g, shadow, D(14), Color.FromArgb(45, 5, 12, 24));
            Rounded(g, panel, D(12), dark);
            DrawMode(g, smart, "智能", PickMode.Smart);
            DrawMode(g, TextButton, "提取文字", PickMode.Text);
            DrawMode(g, imageOnly, "只截图", PickMode.Image);
            if (tip.Width > D(148))
            {
                string instruction = ResolveHintText();
                using (var rule = new Pen(Color.FromArgb(63, 83, 96), D(1)))
                    g.DrawLine(rule, tip.Left, tip.Top + D(14), tip.Left, tip.Bottom - D(14));
                Color tipColor = (missedLine || pinnedRegions.Count > 0) ? accent : Color.FromArgb(183, 211, 224);
                Center(g, instruction, tip, label, tipColor);
            }
            if (!doneBtn.IsEmpty)
            {
                Color fill = doneBtn.Contains(pointer) ? Color.FromArgb(108, 248, 218) : accent;
                Rounded(g, doneBtn, D(7), fill);
                Center(g, "完成 (" + pinnedRegions.Count + ")", doneBtn, label, dark);
                if (cancel.Contains(pointer)) Rounded(g, cancel, D(7), Color.FromArgb(63, 61, 74));
                Center(g, "取消", cancel, label, Color.White);
            }
            else
            {
                Rounded(g, whole, D(7), whole.Contains(pointer) ? Color.FromArgb(55, 91, 101) : Color.FromArgb(35, 63, 75));
                Center(g, mode == PickMode.Text ? "全屏取字" : "截全屏", whole, label, accent);
                if (cancel.Contains(pointer)) Rounded(g, cancel, D(7), Color.FromArgb(63, 61, 74));
                Center(g, "取消 Esc", cancel, label, Color.White);
            }
        }

        void DrawPinnedMarkers(Graphics g)
        {
            if (pinnedRegions.Count == 0) return;
            var monitor = CurrentMonitor();
            using (var tint = new SolidBrush(Color.FromArgb(30, 51, 237, 196)))
            using (var stroke = new Pen(Color.FromArgb(225, 51, 237, 196), Math.Max(1.5f, D(1.8f))))
            {
                for (int i = 0; i < pinnedRegions.Count; i++)
                {
                    var r = pinnedRegions[i];
                    g.FillRectangle(tint, r);
                    g.DrawRectangle(stroke, r);
                    string badgeText = "已置顶 #" + (i + 1);
                    int pw = D(78), ph = D(24);
                    int px = r.Left + D(6);
                    int py = r.Height >= ph + D(10) && r.Width >= pw + D(10)
                        ? r.Top + D(6)
                        : r.Top - ph - D(4);
                    if (py < monitor.Top + D(2)) py = Math.Min(monitor.Bottom - ph - D(2), r.Bottom + D(4));
                    px = Math.Max(monitor.Left + D(2), Math.Min(monitor.Right - pw - D(2), px));
                    var pill = new Rectangle(px, py, pw, ph);
                    Rounded(g, pill, D(6), Color.FromArgb(228, 17, 32, 46));
                    RoundedOutline(g, pill, D(6), Color.FromArgb(190, 51, 237, 196), Math.Max(1f, D(1)));
                    Center(g, badgeText, pill, label, accent);
                }
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(frame, 0, 0);
            var selected = preview.Bounds;
            bool hasSelection = dragging && selected.Width > 0 && selected.Height > 0;
            using (var shade = new SolidBrush(Color.FromArgb(94, 7, 19, 25)))
            {
                var saved = g.Save();
                if (hasSelection) g.ExcludeClip(selected);
                g.FillRectangle(shade, ClientRectangle);
                g.Restore(saved);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawPinnedMarkers(g);
            bool hideBar = dragging && (dragButton == MouseButtons.Left || dragMoved);
            if (!hideBar) DrawBar(g);
            if (hasSelection)
            {
                Color activeColor = dragButton == MouseButtons.Middle ? editAccent : accent;
                if (preview.Recognize)
                {
                    using (var tint = new SolidBrush(Color.FromArgb(38, 34, 224, 187))) g.FillRectangle(tint, selected);
                }
                else if (dragButton == MouseButtons.Right)
                {
                    using (var tint = new SolidBrush(Color.FromArgb(24, 51, 237, 196))) g.FillRectangle(tint, selected);
                }
                else if (dragButton == MouseButtons.Middle)
                {
                    using (var tint = new SolidBrush(Color.FromArgb(24, 99, 210, 250))) g.FillRectangle(tint, selected);
                }
                using (var stroke = new Pen(activeColor, Math.Max(1, D(1.6f)))) g.DrawRectangle(stroke, selected);
                if (preview.IsLine)
                {
                    using (var fill = new SolidBrush(activeColor))
                    {
                        g.FillEllipse(fill, selected.Left - D(4), selected.Top - D(7), D(8), D(8));
                        g.FillEllipse(fill, selected.Right - D(4), selected.Bottom - D(1), D(8), D(8));
                    }
                }
                else
                {
                    foreach (var pt in new[] { new Point(selected.Left, selected.Top), new Point(selected.Right, selected.Top),
                        new Point(selected.Left, selected.Bottom), new Point(selected.Right, selected.Bottom) })
                        g.FillEllipse(Brushes.White, pt.X - D(3), pt.Y - D(3), D(6), D(6));
                }
                var monitor = CurrentMonitor();
                int top = selected.Top - D(39);
                if (top < monitor.Top) top = Math.Min(monitor.Bottom - D(31), selected.Bottom + D(10));
                int pillW = (dragButton == MouseButtons.Right || dragButton == MouseButtons.Middle) ? D(192) : D(150);
                var dims = new Rectangle(Math.Min(monitor.Right - pillW - D(2), Math.Max(monitor.Left, selected.Left)), top, pillW, D(29));
                Rounded(g, dims, D(6), dark);
                if (dragButton == MouseButtons.Right)
                    Center(g, "置顶 #" + (pinnedRegions.Count + 1) + " · " + selected.Width + " × " + selected.Height, dims, label, accent);
                else if (dragButton == MouseButtons.Middle)
                    Center(g, "就地编辑 · " + selected.Width + " × " + selected.Height, dims, label, editAccent);
                else if (preview.Recognize)
                    Center(g, preview.IsLine ? "划词截图  ·  松开识别" : "框选文字  ·  松开识别", dims, label, accent);
                else
                    Center(g, selected.Width + "  ×  " + selected.Height, dims, digits, Color.White);
            }
            if ((!hideBar && panel.Contains(pointer)) || moveBar || (dragging && preview.IsLine)) return;
            Lens(g);
        }

        void Lens(Graphics g)
        {
            int zoom = D(5), count = 19, side = zoom * count;
            var m = CurrentMonitor();
            int x = pointer.X + D(26), y = pointer.Y + D(26);
            if (x + side + D(10) > m.Right) x = pointer.X - side - D(28);
            if (y + side + D(38) > m.Bottom) y = pointer.Y - side - D(60);
            var rect = new Rectangle(x, y, side, side);
            var back = new Rectangle(x - 3, y - 3, side + 6, side + D(28) + 3);
            if (!(dragging && (dragButton == MouseButtons.Left || dragMoved)) && panel.IntersectsWith(back)) return;
            Rounded(g, back, D(4), dark);
            var old = g.Save();
            g.SmoothingMode = SmoothingMode.None;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(frame, rect, pointer.X - count / 2, pointer.Y - count / 2, count, count, GraphicsUnit.Pixel);
            int cx = x + side / 2, cy = y + side / 2;
            using (var p = new Pen(Color.FromArgb(185, 0, 167, 140), Math.Max(1, D(1))))
            {
                g.DrawLine(p, x, cy, cx - zoom, cy); g.DrawLine(p, cx + zoom, cy, x + side, cy);
                g.DrawLine(p, cx, y, cx, cy - zoom); g.DrawLine(p, cx, cy + zoom, cx, y + side);
                g.DrawRectangle(p, cx - zoom / 2, cy - zoom / 2, zoom, zoom);
            }
            g.Restore(old);
            Center(g, (pointer.X + desktop.Left) + ", " + (pointer.Y + desktop.Top),
                new Rectangle(x, y + side, side, D(26)), digits, Color.White);
        }
    }
}
