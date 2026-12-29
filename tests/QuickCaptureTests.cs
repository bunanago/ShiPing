using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D=System.Drawing;

namespace ShiPing
{
    internal static class QuickCaptureTests
    {
        static void Pump()
        {
            Dispatcher.CurrentDispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
            Dispatcher.CurrentDispatcher.Invoke(new Action(delegate { }), DispatcherPriority.ApplicationIdle);
        }

        static D.Bitmap MakeBitmap(int w, int h, D.Color fill)
        {
            var bmp = new D.Bitmap(w, h, Pixels.Format);
            using (var g = D.Graphics.FromImage(bmp)) g.Clear(fill);
            return bmp;
        }

        static bool HasRedPixel(D.Bitmap bmp)
        {
            if (bmp == null) return false;
            for (int y = 0; y < bmp.Height; y++)
            {
                for (int x = 0; x < bmp.Width; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    if (c.R > 220 && c.G < 40 && c.B < 40) return true;
                }
            }
            return false;
        }

        static bool HasRedPixel(BitmapSource src)
        {
            if (src == null) return false;
            BitmapSource conv = (src.Format == PixelFormats.Pbgra32 || src.Format == PixelFormats.Bgra32)
                ? src
                : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int stride = conv.PixelWidth * 4;
            byte[] buf = new byte[stride * conv.PixelHeight];
            conv.CopyPixels(buf, stride, 0);
            for (int i = 0; i < buf.Length; i += 4)
            {
                if (buf[i + 2] > 220 && buf[i + 1] < 40 && buf[i] < 40) return true;
            }
            return false;
        }

        static List<T> FindDescendants<T>(DependencyObject root) where T : FrameworkElement
        {
            var list = new List<T>();
            if (root == null) return list;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                var typed = child as T;
                if (typed != null) list.Add(typed);
                list.AddRange(FindDescendants<T>(child));
            }
            return list;
        }

        static void LayoutEditor(InlineEditorWindow editor)
        {
            var root = (FrameworkElement)editor.Content;
            for (int pass = 0; pass < 3; pass++)
            {
                Pump();
                root.InvalidateMeasure();
                root.Measure(new System.Windows.Size(editor.Width, editor.Height));
                root.Arrange(new Rect(0, 0, editor.Width, editor.Height));
                root.UpdateLayout();
            }
        }

        static void AssertToolbarUnclipped(InlineEditorWindow editor, string label, Action<bool, string> check)
        {
            Border imageCard = editor.ImageCard;
            Border toolbarCard = editor.ToolbarCard;
            var root = (FrameworkElement)editor.Content;

            System.Windows.Point imgBottom = imageCard.TranslatePoint(new System.Windows.Point(0, imageCard.ActualHeight), root);
            System.Windows.Point barTop = toolbarCard.TranslatePoint(new System.Windows.Point(0, 0), root);
            check(imgBottom.Y <= barTop.Y + 0.5, label + ": toolbar sits strictly below image");

            var buttons = FindDescendants<Button>(toolbarCard).Where(b => b.Visibility == Visibility.Visible).ToList();
            check(buttons.Count >= 22, label + ": all tools, undo/redo, colors/sizes, and action buttons rendered (" + buttons.Count + ")");
            bool allInside = true;
            for (int i = 0; i < buttons.Count; i++)
            {
                Button b = buttons[i];
                System.Windows.Point tl = b.TranslatePoint(new System.Windows.Point(0, 0), toolbarCard);
                System.Windows.Point br = b.TranslatePoint(new System.Windows.Point(b.ActualWidth, b.ActualHeight), toolbarCard);
                if (b.ActualWidth < 20.0 || b.ActualHeight < 22.0 ||
                    tl.X < -0.5 || tl.Y < -0.5 ||
                    br.X > toolbarCard.ActualWidth + 0.5 || br.Y > toolbarCard.ActualHeight + 0.5)
                {
                    allInside = false;
                    break;
                }
            }
            check(allInside, label + ": zero button clipping inside bottom toolbar");
        }

        internal static void Run(Action<bool, string> check)
        {
            if (check == null) throw new ArgumentNullException("check");
            string tempHome = Path.Combine(Path.GetTempPath(), "ShiPingQuickTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempHome);
            bool initialNight = UI.Night;
            var pins = new PinManager();
            var batch = new ClipBatch { SuppressToast = true, StagingDirectory = Path.Combine(tempHome, "ClipStaging") };
            var toast = new ClipToast { Duration = TimeSpan.FromSeconds(10) };
            Window focusWindow = null;

            try
            {
                var store = new HistoryStore(tempHome);

                // =========================================================================
                // PART 1: ClipBatch deterministic clipboard accumulation + ClipToast tests
                // =========================================================================
                DateTime now = new DateTime(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);
                uint clipSeq = 100u;
                int singleCalls = 0;
                int multiCalls = 0;
                bool lastSingleHadRed = false;
                string[] lastMultiPaths = null;
                int changedCount = 0;

                batch.Clock = delegate { return now; };
                batch.SequenceReader = delegate { return clipSeq; };
                batch.CopySingle = delegate(D.Bitmap bmp)
                {
                    singleCalls++;
                    lastSingleHadRed = HasRedPixel(bmp);
                    clipSeq++;
                };
                batch.CopyMulti = delegate(string[] paths)
                {
                    multiCalls++;
                    lastMultiPaths = (string[])paths.Clone();
                    clipSeq++;
                };
                batch.Changed += delegate { changedCount++; };

                Shot shot1, shot2, shot3, shot4, shot5;
                using (var b1 = MakeBitmap(220, 140, D.Color.White)) shot1 = store.Create(b1, now);
                using (var b2 = MakeBitmap(240, 150, D.Color.LightGray)) shot2 = store.Create(b2, now.AddSeconds(10));
                using (var b3 = MakeBitmap(200, 130, D.Color.AliceBlue)) shot3 = store.Create(b3, now.AddSeconds(20));
                using (var b4 = MakeBitmap(210, 140, D.Color.Beige)) shot4 = store.Create(b4, now.AddSeconds(30));
                using (var b5 = MakeBitmap(260, 160, D.Color.Honeydew)) shot5 = store.Create(b5, now.AddSeconds(120));

                // 1a. Single shot copies single image
                using (var b1 = MakeBitmap(220, 140, D.Color.White))
                {
                    int n = batch.RecordCapture(shot1, b1);
                    check(n == 1 && batch.Count == 1 && singleCalls == 1 && multiCalls == 0 && changedCount == 1,
                        "ClipBatch first capture copies single image and sets Count=1");
                    check(batch.Paths.Length == 1 && File.Exists(batch.Paths[0]) && batch.ExpectedSequence == clipSeq,
                        "ClipBatch records existing PNG path and post-write clipboard sequence");
                }

                // 1b. Second & third shots within 60s with unchanged clipboard sequence accumulate into multi-file FileDrop
                now = now.AddSeconds(15);
                using (var b2 = MakeBitmap(240, 150, D.Color.LightGray))
                {
                    int n = batch.RecordCapture(shot2, b2);
                    check(n == 2 && batch.Count == 2 && singleCalls == 1 && multiCalls == 1,
                        "ClipBatch second capture within 60s switches to multi-file CopyFiles");
                    check(lastMultiPaths != null && lastMultiPaths.Length == 2 &&
                        lastMultiPaths[0] == shot1.Picture && lastMultiPaths[1] == shot2.Picture,
                        "ClipBatch multi-file FileDrop preserves exact capture order");
                }

                now = now.AddSeconds(20);
                using (var b3 = MakeBitmap(200, 130, D.Color.AliceBlue))
                {
                    int n = batch.RecordCapture(shot3, b3);
                    check(n == 3 && batch.Count == 3 && multiCalls == 2 && lastMultiPaths.Length == 3 &&
                        lastMultiPaths.All(File.Exists),
                        "ClipBatch third capture accumulates 3 existing PNG files");
                }

                // 1c. RecordEdited on an existing shot in the active 3-shot batch updates in place without duplicating
                var edit3 = store.Load(shot3).Next(Samples.Mark(Tool.Box, 15, 15, 120, 80, 6, "#FF0000"));
                using (var orig3 = Pixels.Load(shot3.Original))
                using (var flat3 = Painter.Flatten(orig3, edit3))
                {
                    store.Save(shot3, edit3, flat3);
                    store.OutputFiles.Flush();
                    now = now.AddSeconds(5);
                    int n = batch.RecordEdited(shot3, flat3);
                    check(n == 3 && batch.Count == 3 && multiCalls == 3 && lastMultiPaths.Length == 3,
                        "ClipBatch RecordEdited updates active batch entry in place without duplicating");
                    using (var onDisk = Pixels.Load(lastMultiPaths[2]))
                        check(HasRedPixel(onDisk), "ClipBatch RecordEdited file on disk has updated edited pixels");
                }

                // 1d. KeepLatestOnly collapses 3-item batch back to single image copy of latest shot
                int singleBeforeKeep = singleCalls;
                bool kept = batch.KeepLatestOnly();
                check(kept && batch.Count == 1 && singleCalls == singleBeforeKeep + 1 && lastSingleHadRed &&
                    batch.ShotIds.Length == 1 && batch.ShotIds[0] == shot3.Id,
                    "ClipBatch KeepLatestOnly reduces batch to latest shot and re-copies single image");

                // 1e. External clipboard change breaks batch window even within 5 seconds
                now = now.AddSeconds(5);
                clipSeq += 5u; // external app wrote clipboard
                int singleBeforeExt = singleCalls;
                int multiBeforeExt = multiCalls;
                using (var b4 = MakeBitmap(210, 140, D.Color.Beige))
                {
                    int n = batch.RecordCapture(shot4, b4);
                    check(n == 1 && batch.Count == 1 && singleCalls == singleBeforeExt + 1 && multiCalls == multiBeforeExt &&
                        batch.ShotIds[0] == shot4.Id,
                        "ClipBatch external clipboard sequence change resets to fresh single-image batch");
                }

                // 1f. >60s elapsed timeout resets even when clipboard sequence is untouched
                now = now.AddSeconds(61);
                int singleBeforeTimeout = singleCalls;
                int multiBeforeTimeout = multiCalls;
                using (var b5 = MakeBitmap(260, 160, D.Color.Honeydew))
                {
                    int n = batch.RecordCapture(shot5, b5);
                    check(n == 1 && batch.Count == 1 && singleCalls == singleBeforeTimeout + 1 && multiCalls == multiBeforeTimeout &&
                        batch.ShotIds[0] == shot5.Id,
                        "ClipBatch >60s timeout starts fresh single-image batch");
                }

                // 1g. Manual Reset() clears batch so next shot 1s later starts fresh single image
                int changedBeforeReset = changedCount;
                batch.Reset();
                check(batch.Count == 0 && batch.Paths.Length == 0 && changedCount == changedBeforeReset + 1,
                    "ClipBatch Reset clears active batch and raises Changed");
                now = now.AddSeconds(1);
                int singleBeforeAfterReset = singleCalls;
                using (var b1 = MakeBitmap(220, 140, D.Color.White))
                {
                    int n = batch.RecordCapture(shot1, b1);
                    check(n == 1 && batch.Count == 1 && singleCalls == singleBeforeAfterReset + 1,
                        "ClipBatch capture immediately after Reset starts fresh 1-item batch");
                }

                // 1h. ClipToast non-activating floating HUD + theme awareness
                Rect work = SystemParameters.WorkArea;
                focusWindow = new Window
                {
                    Title = "Focus Guard",
                    Width = 260,
                    Height = 160,
                    Left = work.Left + 40,
                    Top = work.Top + 40,
                    ShowInTaskbar = false
                };
                focusWindow.Show();
                focusWindow.Activate();
                Pump();

                bool toastMainClicked = false;
                toast.ShowMessage("已复制到剪贴板", 1, null, null, delegate { toastMainClicked = true; });
                Pump();
                check(toast.IsToastVisible && toast.MessageText == "已复制到剪贴板" && toast.DisplayedBatchCount == 1,
                    "ClipToast displays single-shot status message");
                check(toast.Window != null && toast.Window.Owner == null && !toast.Window.ShowInTaskbar &&
                    toast.HasNoActivateToolTopmostExStyles(),
                    "ClipToast is unowned with WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST");
                check(!toast.Window.IsActive, "ClipToast never steals focus from active window");

                toast.ShowMessage("已连截 3 张 · 可直接粘贴多图", 3, delegate { }, delegate { }, delegate { toastMainClicked = true; });
                UI.ChangeTheme(!initialNight);
                toast.ApplyTheme();
                UI.ChangeTheme(initialNight);
                toast.ApplyTheme();
                Pump();
                check(toast.IsToastVisible && toast.DisplayedBatchCount == 3 && !toastMainClicked,
                    "ClipToast updates for multi-shot batch and theme switch without errors");
                toast.CloseToast();
                Pump();
                check(!toast.IsToastVisible, "ClipToast closes cleanly");

                focusWindow.Close();
                focusWindow = null;

                // =========================================================================
                // PART 2: InlineEditorWindow layout, clamping, narrow crop, edit/pin/cancel
                // =========================================================================

                // 2a. Normal capture positioned at target rect, toolbar strictly below image, edit + live text + CommitAndComplete
                Shot editShot;
                using (var clean = MakeBitmap(420, 260, D.Color.White))
                    editShot = store.Create(clean, now.AddSeconds(10));

                batch.Reset();
                int persistedCalls = 0;
                Rect targetRect = new Rect(work.Left + 120, work.Top + 90, 420, 260);
                var editor = new InlineEditorWindow(store, editShot, targetRect, batch, pins, delegate(Shot s) { persistedCalls++; });
                editor.Show();
                LayoutEditor(editor);

                check(editor.Owner == null && !editor.ShowInTaskbar && editor.Topmost &&
                    editor.WindowStyle == WindowStyle.None && editor.AllowsTransparency,
                    "InlineEditorWindow is unowned, borderless, transparent, topmost, hidden from taskbar");
                check(editor.ActiveTool == Tool.Arrow && InlineEditorWindow.OpenCount == 1,
                    "InlineEditorWindow starts with Arrow tool active and tracks OpenCount");
                check(editor.Left >= work.Left - 0.5 && editor.Top >= work.Top - 0.5 &&
                    editor.Left + editor.Width <= work.Right + 0.5 && editor.Top + editor.Height <= work.Bottom + 0.5,
                    "InlineEditorWindow stays 100% clamped inside monitor work area");
                AssertToolbarUnclipped(editor, "InlineEditor normal 420x260", check);

                // Verify Undo/Redo + Arrow edit + Live Text typing committed on CommitAndComplete()
                editor.AddEditForTest(Samples.Mark(Tool.Arrow, 30, 30, 200, 120, 6, "#FF0000"));
                check(editor.State.CanUndo && editor.UndoButton.IsEnabled && !editor.RedoButton.IsEnabled,
                    "InlineEditorWindow enables Undo after adding edit");
                editor.Undo();
                check(!editor.State.CanUndo && editor.State.CanRedo && editor.RedoButton.IsEnabled,
                    "InlineEditorWindow Undo updates state and enables Redo");
                editor.Redo();
                check(editor.State.CanUndo && !editor.State.CanRedo,
                    "InlineEditorWindow Redo restores edit");

                editor.SelectTool(Tool.Text);
                check(editor.ActiveTool == Tool.Text, "InlineEditorWindow SelectTool switches active tool");
                editor.StartTyping(new D.Point(40, 160));
                var liveBox = FindDescendants<TextBox>(editor.ImageCard).FirstOrDefault();
                check(liveBox != null, "InlineEditorWindow opens live TextBox overlay on canvas for Tool.Text");
                liveBox.Text = "就地标注";

                int singleBeforeCommit = singleCalls;
                editor.CommitAndComplete();
                Pump();
                check(editor.IsClosed && editor.Outcome == InlineEditorOutcome.Completed && InlineEditorWindow.OpenCount == 0,
                    "InlineEditorWindow CommitAndComplete closes window with Completed outcome");
                check(persistedCalls == 1, "InlineEditorWindow CommitAndComplete invokes onPersisted callback");
                Scene savedScene = store.Load(editShot);
                check(savedScene.Modified &&
                    savedScene.Steps.Any(st => st.Kind == Tool.Arrow) &&
                    savedScene.Steps.Any(st => st.Kind == Tool.Text && st.Text == "就地标注"),
                    "InlineEditorWindow CommitAndComplete commits active text and persists edits to HistoryStore");
                using (var savedPng = Pixels.Load(editShot.Picture))
                    check(HasRedPixel(savedPng), "InlineEditorWindow CommitAndComplete flushes edited pixels to managed PNG");
                check(batch.Count == 1 && singleCalls == singleBeforeCommit + 1 && lastSingleHadRed,
                    "InlineEditorWindow CommitAndComplete copies edited image via ClipBatch");

                // 2b. Edge clamping near bottom-right taskbar corner: toolbar stays 100% inside WorkArea
                Shot edgeShot;
                using (var clean = MakeBitmap(360, 240, D.Color.White))
                    edgeShot = store.Create(clean, now.AddSeconds(20));
                Rect bottomEdgeRect = new Rect(work.Right - 340, work.Bottom - 200, 360, 240);
                var edgeEditor = new InlineEditorWindow(store, edgeShot, bottomEdgeRect, batch, pins);
                edgeEditor.Show();
                LayoutEditor(edgeEditor);
                check(edgeEditor.Left >= work.Left - 0.5 && edgeEditor.Top >= work.Top - 0.5 &&
                    edgeEditor.Left + edgeEditor.Width <= work.Right + 0.5 &&
                    edgeEditor.Top + edgeEditor.Height <= work.Bottom + 0.5,
                    "InlineEditorWindow near bottom-right corner clamps cleanly so bottom toolbar is never clipped by taskbar");
                AssertToolbarUnclipped(edgeEditor, "InlineEditor bottom-edge clamp", check);
                edgeEditor.CancelEdit();
                Pump();

                // 2c. Very narrow crop (160x120): toolbar keeps sensible min width centered under image with zero button clipping
                Shot narrowShot;
                using (var clean = MakeBitmap(160, 120, D.Color.White))
                    narrowShot = store.Create(clean, now.AddSeconds(30));
                Rect narrowRect = new Rect(work.Left + 300, work.Top + 160, 160, 120);
                var narrowEditor = new InlineEditorWindow(store, narrowShot, narrowRect, batch, pins);
                narrowEditor.Show();
                LayoutEditor(narrowEditor);
                check(narrowEditor.ToolbarCard.ActualWidth >= 500.0 &&
                    narrowEditor.ToolbarCard.ActualWidth > narrowEditor.ImageCard.ActualWidth,
                    "InlineEditorWindow narrow 160px crop keeps full readable toolbar width centered below image");
                AssertToolbarUnclipped(narrowEditor, "InlineEditor narrow 160x120", check);

                // Theme switch while open
                UI.ChangeTheme(!initialNight);
                InlineEditorWindow.ApplyThemeAll();
                UI.ChangeTheme(initialNight);
                InlineEditorWindow.ApplyThemeAll();
                Pump();

                // 2d. CancelEdit closes cleanly without persisting edits or modifying clipboard
                narrowEditor.AddEditForTest(Samples.Mark(Tool.Box, 10, 10, 120, 90, 5, "#FF0000"));
                int singleBeforeCancel = singleCalls;
                int multiBeforeCancel = multiCalls;
                narrowEditor.CancelEdit();
                Pump();
                check(narrowEditor.IsClosed && narrowEditor.Outcome == InlineEditorOutcome.Cancelled,
                    "InlineEditorWindow CancelEdit closes cleanly with Cancelled outcome");
                check(!store.Load(narrowShot).Modified && singleCalls == singleBeforeCancel && multiCalls == multiBeforeCancel,
                    "InlineEditorWindow CancelEdit does not persist discarded edits or touch clipboard");

                // 2e. PinAndComplete persists edits, updates clipboard, pins edited image at screen position, and closes editor
                Shot pinShot;
                using (var clean = MakeBitmap(320, 200, D.Color.White))
                    pinShot = store.Create(clean, now.AddSeconds(40));
                batch.Reset();
                int singleBeforePin = singleCalls;
                Rect pinTargetRect = new Rect(work.Left + 240, work.Top + 140, 320, 200);
                var pinEditor = new InlineEditorWindow(store, pinShot, pinTargetRect, batch, pins);
                pinEditor.Show();
                LayoutEditor(pinEditor);
                pinEditor.AddEditForTest(Samples.Mark(Tool.Box, 24, 24, 180, 120, 6, "#FF0000"));

                PinWindow createdPin = pinEditor.PinAndComplete();
                Pump();
                check(pinEditor.IsClosed && pinEditor.Outcome == InlineEditorOutcome.Pinned && InlineEditorWindow.OpenCount == 0,
                    "InlineEditorWindow PinAndComplete closes editor with Pinned outcome");
                check(createdPin != null && !createdPin.IsClosed && createdPin.IsVisible && createdPin.IsTopmostExStyle() &&
                    pins.Count == 1 && HasRedPixel(createdPin.SourceImage),
                    "InlineEditorWindow PinAndComplete creates topmost pin containing edited pixels");
                check(store.Load(pinShot).Modified && batch.Count == 1 && singleCalls == singleBeforePin + 1 && lastSingleHadRed,
                    "InlineEditorWindow PinAndComplete persists edits and copies edited image to ClipBatch");

                pins.CloseAll();
                Pump();
                check(pins.Count == 0 && InlineEditorWindow.OpenCount == 0,
                    "QuickCaptureTests finished with zero lingering pins or inline editors");
            }
            finally
            {
                UI.ChangeTheme(initialNight);
                InlineEditorWindow.CloseAll();
                toast.CloseToast();
                batch.CloseToast();
                pins.CloseAll();
                if (focusWindow != null)
                {
                    try { focusWindow.Close(); } catch (Exception) { }
                }
                if (Directory.Exists(tempHome))
                {
                    try { Directory.Delete(tempHome, true); } catch (Exception) { }
                }
            }
        }
    }
}
