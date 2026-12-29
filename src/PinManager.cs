using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ShiPing
{
    internal sealed class PinRequest
    {
        public BitmapSource Image { get; private set; }
        public string Title { get; private set; }
        public string ShotId { get; private set; }

        public PinRequest(BitmapSource image, string title, string shotId = null)
        {
            if (image == null) throw new ArgumentNullException("image");
            Image = PinManager.FreezeCopy(image);
            Title = title;
            ShotId = shotId;
        }
    }

    internal sealed class PinManager
    {
        public static readonly PinManager Shared = new PinManager();

        readonly List<PinWindow> active = new List<PinWindow>();
        readonly PinNative.WinEventDelegate foregroundDelegate;
        IntPtr foregroundHook = IntPtr.Zero;
        int cascadeStep;
        bool topmostPaused;
        bool hiddenForCapture;
        bool suppressChanged;

        public Action OpenMainWindow { get; set; }
        public event EventHandler Changed;

        public int Count { get { return active.Count; } }
        public bool TopmostPaused { get { return topmostPaused; } }
        public bool HiddenForCapture { get { return hiddenForCapture; } }
        public IList<PinWindow> Pins { get { return new List<PinWindow>(active); } }

        public PinManager()
        {
            foregroundDelegate = OnForegroundWindowChanged;
        }

        public static BitmapSource FreezeCopy(BitmapSource source)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (source.PixelWidth < 1 || source.PixelHeight < 1)
                throw new ArgumentException("图片尺寸无效。", "source");

            // Already a frozen in-memory bitmap (not file/URI-backed BitmapImage/BitmapFrame) at standard 96 DPI.
            if (source.IsFrozen && !(source is BitmapImage) && !(source is BitmapFrame) &&
                Math.Abs(source.DpiX - 96.0) < 0.1 && Math.Abs(source.DpiY - 96.0) < 0.1)
            {
                return source;
            }

            BitmapSource normalized = source;
            if (source.Format != System.Windows.Media.PixelFormats.Pbgra32 &&
                source.Format != System.Windows.Media.PixelFormats.Bgra32 &&
                source.Format != System.Windows.Media.PixelFormats.Bgr32)
            {
                normalized = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Pbgra32, null, 0.0);
            }

            int w = normalized.PixelWidth;
            int h = normalized.PixelHeight;
            int bpp = (normalized.Format.BitsPerPixel + 7) / 8;
            int stride = checked(w * bpp);
            byte[] pixels = new byte[checked(stride * h)];
            normalized.CopyPixels(pixels, stride, 0);

            var copy = BitmapSource.Create(w, h, 96.0, 96.0, normalized.Format, normalized.Palette, pixels, stride);
            copy.Freeze();
            return copy;
        }

        public static Point CursorPositionDip()
        {
            return PinNative.CursorPositionDip();
        }

        public static Point ScreenPixelsToDip(int pixelX, int pixelY)
        {
            return PinNative.ScreenPixelsToDip(pixelX, pixelY);
        }

        public static bool IsPointOutsideWindow(Window window, Point screenDip)
        {
            if (window == null) return true;
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (window.IsVisible && hwnd != IntPtr.Zero)
            {
                PinNative.RECT rect;
                if (PinNative.GetWindowRect(hwnd, out rect) && rect.Right > rect.Left && rect.Bottom > rect.Top)
                {
                    double scale = PinNative.SystemDpiScale();
                    Rect dipRect = new Rect(rect.Left / scale, rect.Top / scale,
                        (rect.Right - rect.Left) / scale, (rect.Bottom - rect.Top) / scale);
                    return !dipRect.Contains(screenDip);
                }
            }

            double left = double.IsNaN(window.Left) ? 0.0 : window.Left;
            double top = double.IsNaN(window.Top) ? 0.0 : window.Top;
            double w = window.ActualWidth > 0 ? window.ActualWidth : (double.IsNaN(window.Width) ? 0.0 : window.Width);
            double h = window.ActualHeight > 0 ? window.ActualHeight : (double.IsNaN(window.Height) ? 0.0 : window.Height);
            if (w <= 0 || h <= 0) return true;
            return !new Rect(left, top, w, h).Contains(screenDip);
        }

        public static bool IsCursorOutsideWindow(Window window)
        {
            if (window == null) return true;
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (window.IsVisible && hwnd != IntPtr.Zero)
            {
                PinNative.RECT rect;
                PinNative.POINT pt;
                if (PinNative.GetWindowRect(hwnd, out rect) && rect.Right > rect.Left && rect.Bottom > rect.Top &&
                    PinNative.GetCursorPos(out pt))
                {
                    return pt.X < rect.Left || pt.X >= rect.Right || pt.Y < rect.Top || pt.Y >= rect.Bottom;
                }
            }
            return IsPointOutsideWindow(window, CursorPositionDip());
        }

        public PinWindow Pin(BitmapSource image, string title, string shotId = null, Point? screenCenterDip = null)
        {
            if (image == null) throw new ArgumentNullException("image");
            return CreateAndShowPin(image, title, shotId, screenCenterDip, 0.68, true);
        }

        public IList<PinWindow> PinBatch(IList<PinRequest> items, Point? screenCenterDip = null)
        {
            var created = new List<PinWindow>();
            if (items == null || items.Count == 0) return created;

            var valid = new List<PinRequest>();
            foreach (var req in items)
            {
                if (req != null && req.Image != null) valid.Add(req);
            }
            if (valid.Count == 0) return created;
            if (valid.Count == 1)
            {
                created.Add(Pin(valid[0].Image, valid[0].Title, valid[0].ShotId, screenCenterDip));
                return created;
            }

            double maxFraction = valid.Count >= 3 ? 0.46 : 0.56;
            double stepX = 44.0;
            double stepY = 36.0;

            bool prevSuppress = suppressChanged;
            suppressChanged = true;
            try
            {
                for (int i = 0; i < valid.Count; i++)
                {
                    Point? target = null;
                    if (screenCenterDip.HasValue)
                    {
                        double offsetIndex = i - (valid.Count - 1) * 0.5;
                        target = new Point(
                            screenCenterDip.Value.X + offsetIndex * stepX,
                            screenCenterDip.Value.Y + offsetIndex * stepY);
                    }
                    var pin = CreateAndShowPin(valid[i].Image, valid[i].Title, valid[i].ShotId, target, maxFraction, false);
                    created.Add(pin);
                }
            }
            finally
            {
                suppressChanged = prevSuppress;
            }

            if (created.Count > 0) RaiseChanged();
            return created;
        }

        PinWindow CreateAndShowPin(BitmapSource image, string title, string shotId,
            Point? screenCenterDip, double maxWorkAreaFraction, bool notify)
        {
            var pin = new PinWindow(this, image, title, shotId);

            Point referencePoint = screenCenterDip.HasValue ? screenCenterDip.Value : CursorPositionDip();
            Rect work = PinNative.WorkAreaDipForScreenPoint(referencePoint);

            double maxImageW = Math.Max(120.0, work.Width * maxWorkAreaFraction);
            double maxImageH = Math.Max(120.0, work.Height * maxWorkAreaFraction);
            double initialScale = pin.ComputeFitScale(maxImageW, maxImageH);

            double estWinW = pin.ImageDisplayWidth * (initialScale / pin.CurrentScale) + (pin.Width - pin.ImageDisplayWidth);
            double estWinH = pin.ImageDisplayHeight * (initialScale / pin.CurrentScale) + (pin.Height - pin.ImageDisplayHeight);

            double left;
            double top;
            if (screenCenterDip.HasValue)
            {
                left = screenCenterDip.Value.X - estWinW * 0.5;
                top = screenCenterDip.Value.Y - estWinH * 0.5;
                ClampIntoWorkArea(work, estWinW, estWinH, ref left, ref top);
                EnsureDistinctPosition(work, estWinW, estWinH, ref left, ref top);
            }
            else
            {
                ComputeCascadedPosition(work, estWinW, estWinH, out left, out top);
            }

            pin.ConfigureInitialPlacement(initialScale, left, top);
            active.Add(pin);
            EnsureForegroundHook();

            if (topmostPaused) pin.SetTopmostPaused(true);
            pin.Show();
            if (hiddenForCapture) pin.SetHiddenForCapture(true);
            else if (!topmostPaused) pin.ReinforceTopmost();

            if (notify) RaiseChanged();
            return pin;
        }

        void ClampIntoWorkArea(Rect work, double winW, double winH, ref double left, ref double top)
        {
            double margin = 6.0;
            double maxLeft = Math.Max(work.Left + margin, work.Right - winW - margin);
            double maxTop = Math.Max(work.Top + margin, work.Bottom - winH - margin);
            left = Math.Max(work.Left + margin, Math.Min(maxLeft, left));
            top = Math.Max(work.Top + margin, Math.Min(maxTop, top));
        }

        void ComputeCascadedPosition(Rect work, double winW, double winH, out double left, out double top)
        {
            double baseLeft = work.Left + Math.Max(24.0, (work.Width - winW) * 0.5 - 64.0);
            double baseTop = work.Top + Math.Max(24.0, (work.Height - winH) * 0.5 - 48.0);
            left = baseLeft;
            top = baseTop;

            for (int attempt = 0; attempt < 20; attempt++)
            {
                int slot = cascadeStep++;
                int row = slot % 7;
                int col = (slot / 7) % 4;
                double candLeft = baseLeft + row * 34.0 + col * 48.0;
                double candTop = baseTop + row * 30.0 + col * 14.0;
                ClampIntoWorkArea(work, winW, winH, ref candLeft, ref candTop);

                left = candLeft;
                top = candTop;
                if (!OverlapsExistingOrigin(left, top, 16.0)) return;
            }
        }

        void EnsureDistinctPosition(Rect work, double winW, double winH, ref double left, ref double top)
        {
            if (!OverlapsExistingOrigin(left, top, 14.0)) return;
            for (int step = 1; step <= 12; step++)
            {
                double candLeft = left + step * 30.0;
                double candTop = top + step * 26.0;
                if (candLeft + winW > work.Right - 6.0) candLeft = work.Left + 16.0 + ((step * 34.0) % Math.Max(40.0, work.Width - winW - 24.0));
                if (candTop + winH > work.Bottom - 6.0) candTop = work.Top + 16.0 + ((step * 28.0) % Math.Max(40.0, work.Height - winH - 24.0));
                ClampIntoWorkArea(work, winW, winH, ref candLeft, ref candTop);
                if (!OverlapsExistingOrigin(candLeft, candTop, 14.0))
                {
                    left = candLeft;
                    top = candTop;
                    return;
                }
            }
        }

        bool OverlapsExistingOrigin(double left, double top, double threshold)
        {
            for (int i = 0; i < active.Count; i++)
            {
                var p = active[i];
                if (p.IsClosed) continue;
                if (Math.Abs(p.Left - left) < threshold && Math.Abs(p.Top - top) < threshold)
                    return true;
            }
            return false;
        }

        public bool HasPinForShot(string shotId)
        {
            if (String.IsNullOrEmpty(shotId)) return false;
            return active.Any(p => !p.IsClosed && String.Equals(p.ShotId, shotId, StringComparison.OrdinalIgnoreCase));
        }

        public int CloseForShot(string shotId)
        {
            if (String.IsNullOrEmpty(shotId)) return 0;
            var matches = active.Where(p => !p.IsClosed && String.Equals(p.ShotId, shotId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0) return 0;
            bool prev = suppressChanged;
            suppressChanged = true;
            try
            {
                foreach (var pin in matches) pin.ClosePin();
            }
            finally
            {
                suppressChanged = prev;
            }
            RaiseChanged();
            return matches.Count;
        }

        public void CloseAll()
        {
            if (active.Count == 0)
            {
                ReleaseForegroundHook();
                return;
            }
            var snapshot = new List<PinWindow>(active);
            bool prev = suppressChanged;
            suppressChanged = true;
            try
            {
                foreach (var pin in snapshot) pin.ClosePin();
            }
            finally
            {
                suppressChanged = prev;
            }
            active.Clear();
            ReleaseForegroundHook();
            RaiseChanged();
        }

        public void ApplyTheme()
        {
            var snapshot = new List<PinWindow>(active);
            foreach (var pin in snapshot)
            {
                if (!pin.IsClosed) pin.ApplyTheme();
            }
        }

        public void RestoreTopmostAll()
        {
            if (topmostPaused || hiddenForCapture) return;
            var snapshot = new List<PinWindow>(active);
            foreach (var pin in snapshot)
            {
                if (!pin.IsClosed && !pin.IsContextMenuOpen && !pin.IsHiddenForCapture) pin.ReinforceTopmost();
            }
        }

        public void SetHiddenForCapture(bool hidden)
        {
            if (hiddenForCapture == hidden) return;
            hiddenForCapture = hidden;
            var snapshot = new List<PinWindow>(active);
            foreach (var pin in snapshot)
            {
                if (!pin.IsClosed) pin.SetHiddenForCapture(hidden);
            }
            if (hidden)
            {
                PinNative.TryDwmFlush();
            }
            else if (!topmostPaused)
            {
                RestoreTopmostAll();
            }
        }

        public void PauseTopmost(bool paused)
        {
            if (topmostPaused == paused) return;
            topmostPaused = paused;
            var snapshot = new List<PinWindow>(active);
            foreach (var pin in snapshot)
            {
                if (!pin.IsClosed) pin.SetTopmostPaused(paused);
            }
        }

        internal void NotifyClosed(PinWindow pin)
        {
            if (pin == null) return;
            if (!active.Remove(pin)) return;
            if (active.Count == 0) ReleaseForegroundHook();
            if (!suppressChanged) RaiseChanged();
        }

        void RaiseChanged()
        {
            var handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        void EnsureForegroundHook()
        {
            if (foregroundHook != IntPtr.Zero || active.Count == 0) return;
            foregroundHook = PinNative.SetWinEventHook(
                PinNative.EVENT_SYSTEM_FOREGROUND,
                PinNative.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                foregroundDelegate,
                0u,
                0u,
                PinNative.WINEVENT_OUTOFCONTEXT);
        }

        void ReleaseForegroundHook()
        {
            if (foregroundHook == IntPtr.Zero) return;
            PinNative.UnhookWinEvent(foregroundHook);
            foregroundHook = IntPtr.Zero;
        }

        void OnForegroundWindowChanged(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (topmostPaused || hiddenForCapture || active.Count == 0) return;

            for (int i = 0; i < active.Count; i++)
            {
                var p = active[i];
                if (p.IsClosed) continue;
                if (p.IsContextMenuOpen) return;
                if (new WindowInteropHelper(p).Handle == hwnd) return;
            }

            if (PinNative.IsSameProcessTopmost(hwnd)) return;

            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted || app.Dispatcher.HasShutdownFinished) return;
            app.Dispatcher.BeginInvoke(new Action(RestoreTopmostAll), DispatcherPriority.Background);
        }
    }
}
