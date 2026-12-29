using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D=System.Drawing;

namespace ShiPing
{
    internal static class PinTests
    {
        static void Pump()
        {
            Dispatcher.CurrentDispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
            Dispatcher.CurrentDispatcher.Invoke(new Action(delegate { }), DispatcherPriority.ApplicationIdle);
        }

        static BitmapSource MakeSampleBitmap(int w, int h, D.Color fill, D.Color accent)
        {
            using (var bmp = new Bitmap(w, h, Pixels.Format))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var b1 = new SolidBrush(fill))
                using (var b2 = new SolidBrush(accent))
                {
                    g.FillRectangle(b1, 0, 0, w, h);
                    g.FillRectangle(b2, 16, 16, Math.Max(8, w - 32), Math.Max(8, h / 3));
                }
                return Pixels.Source(bmp);
            }
        }

        static bool SameOrigin(PinWindow a, PinWindow b, double tol)
        {
            return Math.Abs(a.Left - b.Left) < tol && Math.Abs(a.Top - b.Top) < tol;
        }

        internal static void Run(Action<bool, string> check)
        {
            if (check == null) throw new ArgumentNullException("check");
            var manager = new PinManager();
            var ghost = new PinDragGhost();
            Window unrelated = null;
            string tempDir = Path.Combine(Path.GetTempPath(), "ShiPingPinTest-" + Guid.NewGuid().ToString("N"));
            bool initialNight = UI.Night;

            try
            {
                int changedCount = 0;
                manager.Changed += delegate { changedCount++; };

                // 1. Single pin creation & Win32/WPF always-on-top invariants
                var img1 = MakeSampleBitmap(320, 200, D.Color.FromArgb(24, 34, 48), D.Color.FromArgb(84, 227, 200));
                var pin1 = manager.Pin(img1, "置顶测试 1", "shot-pin-1", null);
                Pump();

                IntPtr hwnd1 = new WindowInteropHelper(pin1).Handle;
                check(manager.Count == 1 && changedCount == 1, "single pin registered and raises Changed");
                check(!String.IsNullOrEmpty(pin1.PinId) && pin1.ShotId == "shot-pin-1", "pin preserves PinId and ShotId");
                check(pin1.Owner == null && !pin1.ShowInTaskbar && pin1.Topmost, "pin is unowned, hidden from taskbar, and Topmost");
                check(pin1.WindowStyle == WindowStyle.None && pin1.AllowsTransparency && pin1.ResizeMode == ResizeMode.NoResize,
                    "pin uses borderless transparent custom-resize chrome");
                check(pin1.IsVisible && !pin1.IsClosed && hwnd1 != IntPtr.Zero && PinNative.IsWindowVisible(hwnd1),
                    "pin window is live and visible");
                check(pin1.IsTopmostExStyle() && pin1.IsToolWindowExStyle(),
                    "pin has live Win32 WS_EX_TOPMOST and WS_EX_TOOLWINDOW extended styles");
                check(pin1.SourceImage != null && pin1.SourceImage.IsFrozen, "pin holds frozen in-memory BitmapSource");
                check(manager.HasPinForShot("shot-pin-1") && !manager.HasPinForShot("shot-other"),
                    "PinManager queries active pins by ShotId");

                // 2. Multi-pin creation (cascaded single pins + multi-item batch drop)
                var img2 = MakeSampleBitmap(260, 180, D.Color.FromArgb(242, 246, 248), D.Color.FromArgb(0, 120, 110));
                var img3 = MakeSampleBitmap(300, 150, D.Color.FromArgb(30, 42, 58), D.Color.FromArgb(255, 110, 120));
                var pin2 = manager.Pin(img2, "置顶测试 2", "shot-pin-2", null);
                var pin3 = manager.Pin(img3, "置顶测试 3", "shot-pin-3", null);
                Pump();

                check(manager.Count == 3 && pin1.PinId != pin2.PinId && pin2.PinId != pin3.PinId,
                    "multiple independent pins created simultaneously with unique IDs");
                check(!SameOrigin(pin1, pin2, 8.0) && !SameOrigin(pin2, pin3, 8.0) && !SameOrigin(pin1, pin3, 8.0),
                    "cascaded pins do not stack identically on top of each other");
                check(pin2.IsTopmostExStyle() && pin3.IsTopmostExStyle() && pin2.Owner == null && pin3.Owner == null,
                    "all cascaded pins are independent unowned topmost windows");

                Rect work = SystemParameters.WorkArea;
                var dropCenter = new System.Windows.Point(work.Left + work.Width * 0.55, work.Top + work.Height * 0.52);
                int beforeBatchChanged = changedCount;
                var batch = manager.PinBatch(new List<PinRequest>
                {
                    new PinRequest(img1, "批量 1", "batch-1"),
                    new PinRequest(img2, "批量 2", "batch-2"),
                    new PinRequest(img3, "批量 3", "batch-3")
                }, dropCenter);
                Pump();

                check(batch.Count == 3 && manager.Count == 6 && changedCount == beforeBatchChanged + 1,
                    "PinBatch creates all 3 independent pins and notifies Changed");
                check(!SameOrigin(batch[0], batch[1], 8.0) && !SameOrigin(batch[1], batch[2], 8.0) && !SameOrigin(batch[0], batch[2], 8.0),
                    "PinBatch fans/cascades dropped images into distinct visible positions");

                // 3. Independent repositioning + virtual screen clamping
                double p1Left = pin1.Left, p1Top = pin1.Top;
                double p2Left = pin2.Left, p2Top = pin2.Top;
                pin1.MoveBy(55.0, 40.0);
                check(Math.Abs(pin1.Left - (p1Left + 55.0)) < 1.0 && Math.Abs(pin1.Top - (p1Top + 40.0)) < 1.0,
                    "MoveBy repositions target pin accurately");
                check(Math.Abs(pin2.Left - p2Left) < 0.01 && Math.Abs(pin2.Top - p2Top) < 0.01,
                    "moving one pin leaves other pins untouched");

                pin1.MoveBy(-200000.0, -200000.0);
                Rect vs = PinNative.VirtualScreenDip();
                check(pin1.Left + pin1.Width > vs.Left + 20.0 && pin1.Top + pin1.Height > vs.Top + 20.0,
                    "extreme move clamps pin so a reachable portion stays inside virtual screen");
                pin1.MoveBy((work.Left + work.Width * 0.42) - pin1.Left, (work.Top + work.Height * 0.42) - pin1.Top);

                // 4. Aspect-ratio-preserving resize (wheel zoom, corners, edges, bounds, 1:1 reset)
                double aspect1 = 320.0 / 200.0;
                double scaleBeforeWheel = pin1.CurrentScale;
                pin1.ZoomByWheelDelta(240, new System.Windows.Point(pin1.Width * 0.5, pin1.Height * 0.5));
                check(pin1.CurrentScale > scaleBeforeWheel * 1.15 &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "mouse wheel zoom scales up while preserving exact aspect ratio");

                double zoomedScale = pin1.CurrentScale;
                pin1.ZoomByWheelDelta(-240, new System.Windows.Point(pin1.Width * 0.5, pin1.Height * 0.5));
                check(pin1.CurrentScale < zoomedScale &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "mouse wheel zoom scales down while preserving exact aspect ratio");

                pin1.ResetSize();
                check(Math.Abs(pin1.CurrentScale - 1.0) < 0.002 &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "ResetSize restores 1:1 logical pixel scale and aspect ratio");

                // BottomRight resize keeps TopLeft anchored
                double brLeft = pin1.Left, brTop = pin1.Top, brW = pin1.ImageDisplayWidth;
                pin1.ResizeFromCorner(PinResizeHandle.BottomRight, 80.0, 40.0);
                check(pin1.ImageDisplayWidth > brW + 20.0 &&
                    Math.Abs(pin1.Left - brLeft) < 0.5 && Math.Abs(pin1.Top - brTop) < 0.5 &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "BottomRight corner resize grows with TopLeft anchored and locked aspect ratio");

                // TopLeft resize keeps BottomRight anchored
                double tlRight = pin1.Left + pin1.Width, tlBottom = pin1.Top + pin1.Height, tlW = pin1.ImageDisplayWidth;
                pin1.ResizeFromCorner(PinResizeHandle.TopLeft, -48.0, -30.0);
                check(pin1.ImageDisplayWidth > tlW + 10.0 &&
                    Math.Abs((pin1.Left + pin1.Width) - tlRight) < 0.6 &&
                    Math.Abs((pin1.Top + pin1.Height) - tlBottom) < 0.6 &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "TopLeft corner resize preserves BottomRight anchor and aspect ratio");

                // Edge resize (Right & Bottom) + TopRight & BottomLeft corner anchor preservation
                double trLeft = pin1.Left, trBottom = pin1.Top + pin1.Height;
                pin1.ResizeFromCorner(PinResizeHandle.TopRight, 40.0, -25.0);
                check(Math.Abs(pin1.Left - trLeft) < 0.6 && Math.Abs((pin1.Top + pin1.Height) - trBottom) < 0.6 &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "TopRight corner resize preserves BottomLeft anchor and aspect ratio");

                double blRight = pin1.Left + pin1.Width, blTop = pin1.Top;
                pin1.ResizeFromCorner(PinResizeHandle.BottomLeft, -36.0, 22.0);
                check(Math.Abs((pin1.Left + pin1.Width) - blRight) < 0.6 && Math.Abs(pin1.Top - blTop) < 0.6 &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "BottomLeft corner resize preserves TopRight anchor and aspect ratio");

                pin1.ResizeFromCorner(PinResizeHandle.Right, -40.0, 0.0);
                check(Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "Right edge resize preserves exact aspect ratio");
                pin1.ResizeFromCorner(PinResizeHandle.Bottom, 0.0, 35.0);
                check(Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "Bottom edge resize preserves exact aspect ratio");

                // Hit-test all 8 resize handles + image center
                check(pin1.HitTestHandle(new System.Windows.Point(10, 10)) == PinResizeHandle.TopLeft &&
                    pin1.HitTestHandle(new System.Windows.Point(pin1.Width - 10, 10)) == PinResizeHandle.TopRight &&
                    pin1.HitTestHandle(new System.Windows.Point(10, pin1.Height - 10)) == PinResizeHandle.BottomLeft &&
                    pin1.HitTestHandle(new System.Windows.Point(pin1.Width - 10, pin1.Height - 10)) == PinResizeHandle.BottomRight &&
                    pin1.HitTestHandle(new System.Windows.Point(10, pin1.Height * 0.5)) == PinResizeHandle.Left &&
                    pin1.HitTestHandle(new System.Windows.Point(pin1.Width - 10, pin1.Height * 0.5)) == PinResizeHandle.Right &&
                    pin1.HitTestHandle(new System.Windows.Point(pin1.Width * 0.5, 10)) == PinResizeHandle.Top &&
                    pin1.HitTestHandle(new System.Windows.Point(pin1.Width * 0.5, pin1.Height - 10)) == PinResizeHandle.Bottom &&
                    pin1.HitTestHandle(new System.Windows.Point(pin1.Width * 0.5, pin1.Height * 0.5)) == PinResizeHandle.None,
                    "all 4 corners, 4 edges, and interior body hit-test accurately");

                // Min/Max clamping
                pin1.SetScale(0.01);
                check(Math.Abs(pin1.CurrentScale - pin1.MinScale) < 0.001 &&
                    Math.Min(pin1.ImageDisplayWidth, pin1.ImageDisplayHeight) >= 63.9 &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "minimum scale clamps at ~64 DIP shortest side with locked aspect ratio");

                pin1.SetScale(50.0);
                check(Math.Abs(pin1.CurrentScale - pin1.MaxScale) < 0.001 &&
                    pin1.CurrentScale <= 4.001 &&
                    pin1.Width <= vs.Width + 1.0 && pin1.Height <= vs.Height + 1.0 &&
                    Math.Abs(pin1.ImageDisplayWidth / pin1.ImageDisplayHeight - aspect1) < 0.002,
                    "maximum scale clamps to 400% and virtual screen bounds with locked aspect ratio");

                pin1.ResetSize();
                check(Math.Abs(pin1.CurrentScale - 1.0) < 0.002, "ResetSize returns from clamped scale to 100%");

                // 5. Capture auto-hide & restore (exact geometry, scale, topmost, count preserved!)
                pin1.SetScale(1.25);
                pin2.SetScale(0.8);
                pin1.MoveBy(25.0, 15.0);
                pin2.MoveBy(-20.0, 30.0);
                Pump();

                double s1L = pin1.Left, s1T = pin1.Top, s1W = pin1.Width, s1H = pin1.Height, s1Scale = pin1.CurrentScale;
                double s2L = pin2.Left, s2T = pin2.Top, s2W = pin2.Width, s2H = pin2.Height, s2Scale = pin2.CurrentScale;
                int countBeforeCapture = manager.Count;

                manager.SetHiddenForCapture(true);
                Pump();
                IntPtr hwnd2 = new WindowInteropHelper(pin2).Handle;
                check(manager.HiddenForCapture && manager.Count == countBeforeCapture,
                    "SetHiddenForCapture(true) keeps PinManager count intact without closing pins");
                check(!pin1.IsVisible && !pin2.IsVisible && pin1.IsHiddenForCapture && pin2.IsHiddenForCapture &&
                    !pin1.IsClosed && !pin2.IsClosed &&
                    !PinNative.IsWindowVisible(hwnd1) && !PinNative.IsWindowVisible(hwnd2),
                    "SetHiddenForCapture(true) hides all pinned windows at Win32 and WPF level");

                // Idempotent repeat hide call
                manager.SetHiddenForCapture(true);
                check(manager.HiddenForCapture && !pin1.IsVisible, "repeat SetHiddenForCapture(true) is safely idempotent");

                manager.SetHiddenForCapture(false);
                Pump();
                check(!manager.HiddenForCapture && manager.Count == countBeforeCapture,
                    "SetHiddenForCapture(false) clears hidden state with count preserved");
                check(pin1.IsVisible && pin2.IsVisible && !pin1.IsHiddenForCapture && !pin2.IsHiddenForCapture &&
                    PinNative.IsWindowVisible(hwnd1) && PinNative.IsWindowVisible(hwnd2) &&
                    pin1.IsTopmostExStyle() && pin2.IsTopmostExStyle(),
                    "SetHiddenForCapture(false) restores visibility and WS_EX_TOPMOST on all pins");
                check(Math.Abs(pin1.Left - s1L) < 0.6 && Math.Abs(pin1.Top - s1T) < 0.6 &&
                    Math.Abs(pin1.Width - s1W) < 0.6 && Math.Abs(pin1.Height - s1H) < 0.6 &&
                    Math.Abs(pin1.CurrentScale - s1Scale) < 0.001,
                    "pin 1 restores exact Left/Top/Width/Height/Scale after capture");
                check(Math.Abs(pin2.Left - s2L) < 0.6 && Math.Abs(pin2.Top - s2T) < 0.6 &&
                    Math.Abs(pin2.Width - s2W) < 0.6 && Math.Abs(pin2.Height - s2H) < 0.6 &&
                    Math.Abs(pin2.CurrentScale - s2Scale) < 0.001,
                    "pin 2 restores exact Left/Top/Width/Height/Scale after capture");

                // Verify restore did not steal activation and cleared temporary WS_EX_NOACTIVATE
                check(!pin1.IsActive && !pin2.IsActive &&
                    (PinNative.GetExStyle(hwnd1) & PinNative.WS_EX_NOACTIVATE) == 0 &&
                    (PinNative.GetExStyle(hwnd2) & PinNative.WS_EX_NOACTIVATE) == 0,
                    "capture restore does not steal focus and clears temporary WS_EX_NOACTIVATE");

                // PauseTopmost hook verification
                manager.PauseTopmost(true);
                Pump();
                check(manager.TopmostPaused && !pin1.IsTopmostExStyle(), "PauseTopmost(true) yields topmost band cleanly");
                manager.PauseTopmost(false);
                Pump();
                check(!manager.TopmostPaused && pin1.IsTopmostExStyle() && pin2.IsTopmostExStyle(),
                    "PauseTopmost(false) restores WS_EX_TOPMOST on all pins");

                // 6. Unrelated normal window open/activate/hide/close + theme change keeps pins alive & topmost
                unrelated = new Window
                {
                    Title = "Unrelated Test Window",
                    Width = 360,
                    Height = 240,
                    Left = work.Left + 80,
                    Top = work.Top + 80,
                    ShowInTaskbar = false,
                    Topmost = false
                };
                unrelated.Show();
                unrelated.Activate();
                Pump();
                check(!pin1.IsClosed && pin1.IsVisible && pin1.IsTopmostExStyle(),
                    "pin stays visible and WS_EX_TOPMOST when unrelated window opens and activates");

                unrelated.Hide();
                Pump();
                check(!pin1.IsClosed && pin1.IsVisible && pin1.IsTopmostExStyle(),
                    "pin stays visible and WS_EX_TOPMOST when unrelated window hides");

                unrelated.Close();
                unrelated = null;
                Pump();

                UI.ChangeTheme(!initialNight);
                manager.ApplyTheme();
                UI.ChangeTheme(initialNight);
                manager.ApplyTheme();
                Pump();
                check(!pin1.IsClosed && pin1.IsTopmostExStyle(), "theme switch updates pins cleanly while staying topmost");

                // 7. Individual close, Esc key close, CloseForShot, and CloseAll
                int countBeforeClose = manager.Count;
                pin3.ClosePin();
                Pump();
                check(pin3.IsClosed && manager.Count == countBeforeClose - 1 && !pin1.IsClosed && !pin2.IsClosed,
                    "closing one pin leaves other pins alive and decrements Count");

                using (var keySrc = new HwndSource(new HwndSourceParameters("PinEscTest") { Width = 1, Height = 1 }))
                {
                    var esc = new KeyEventArgs(Keyboard.PrimaryDevice, keySrc, 0, Key.Escape)
                    {
                        RoutedEvent = UIElement.PreviewKeyDownEvent,
                        Source = pin2
                    };
                    pin2.RaiseEvent(esc);
                    Pump();
                    check(esc.Handled && pin2.IsClosed && !pin1.IsClosed, "Esc key closes focused pin window without affecting others");
                }

                int closedByShot = manager.CloseForShot("batch-2");
                Pump();
                check(closedByShot == 1 && !manager.HasPinForShot("batch-2") && manager.HasPinForShot("batch-1"),
                    "CloseForShot closes only pins matching the given ShotId");

                int changedBeforeAll = changedCount;
                manager.CloseAll();
                Pump();
                check(manager.Count == 0 && manager.Pins.Count == 0 && pin1.IsClosed && changedCount > changedBeforeAll,
                    "CloseAll closes every active pin cleanly and fires Changed");

                // 8. PinDragGhost non-hit-testable preview window
                ghost.Begin(img1, 1, new System.Windows.Point(work.Left + 200, work.Top + 200), true);
                Pump();
                check(ghost.IsActive && ghost.BadgeText == "松开即可桌面置顶" && ghost.HasGhostExStyles(),
                    "PinDragGhost shows single-item badge with transparent non-activating toolwindow topmost styles");
                ghost.UpdatePosition(new System.Windows.Point(work.Left + 240, work.Top + 230), false);
                check(ghost.BadgeText == "拖出窗口外桌面置顶", "PinDragGhost updates badge when inside main window");
                ghost.Begin(img2, 4, new System.Windows.Point(work.Left + 280, work.Top + 260), true);
                Pump();
                check(ghost.IsActive && ghost.BadgeText == "松开即可置顶 4 张",
                    "PinDragGhost displays multi-item count badge for batch drags");
                ghost.End();
                Pump();
                check(!ghost.IsActive, "PinDragGhost closes cleanly on End");

                // 9. Zero file lock guarantee (source PNG deleted on disk while pin remains open)
                Directory.CreateDirectory(tempDir);
                string diskPng = Path.Combine(tempDir, "unlocked-source.png");
                using (var diskBmp = new Bitmap(220, 140, Pixels.Format))
                {
                    using (var g = Graphics.FromImage(diskBmp)) g.Clear(D.Color.SteelBlue);
                    Files.Png(diskPng, diskBmp);
                }

                BitmapImage loadedFromDisk;
                using (var stream = File.OpenRead(diskPng))
                {
                    loadedFromDisk = new BitmapImage();
                    loadedFromDisk.BeginInit();
                    loadedFromDisk.CacheOption = BitmapCacheOption.OnLoad;
                    loadedFromDisk.StreamSource = stream;
                    loadedFromDisk.EndInit();
                    loadedFromDisk.Freeze();
                }

                var diskPin = manager.Pin(loadedFromDisk, "磁盘无锁验证", "disk-test", null);
                Pump();
                File.Delete(diskPng);
                Directory.Delete(tempDir, true);
                check(!File.Exists(diskPng) && !Directory.Exists(tempDir) &&
                    !diskPin.IsClosed && diskPin.IsVisible && diskPin.SourceImage.IsFrozen,
                    "pinned window holds frozen in-memory copy with zero disk file lock");

                manager.CloseAll();
                Pump();
                check(manager.Count == 0, "PinTests finished with zero lingering pin windows");
            }
            finally
            {
                UI.ChangeTheme(initialNight);
                ghost.End();
                if (unrelated != null)
                {
                    try { unrelated.Close(); } catch (Exception) { }
                }
                manager.CloseAll();
                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, true); } catch (Exception) { }
                }
            }
        }
    }
}
