using System;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using W=System.Windows;
using Forms=System.Windows.Forms;

namespace ShiPing
{
    internal static partial class TestSuite
    {
        static string home;
        static int count;
        static void Check(bool ok,string name)
        {
            if(!ok)throw new Exception("FAILED "+name);
            ++count;Console.WriteLine("  OK  "+name);
        }
        static void Throws(Action f,string name)
        {
            bool hit=false;try{f();}catch(Exception){hit=true;}
            Check(hit,name);
        }
        static Bitmap Solid(int w,int h)
        {
            var b=new Bitmap(w,h,Pixels.Format);
            using(var g=Graphics.FromImage(b))g.Clear(Color.White);
            return b;
        }
        static bool Red(Bitmap b,int x,int y){var c=b.GetPixel(x,y);return c.R>230 && c.G<25 && c.B<25;}
        static bool White(Bitmap b,int x,int y){return b.GetPixel(x,y).ToArgb()==Color.White.ToArgb();}
        static void GeometryTests()
        {
            Check(RegionPicker.Selection(new Point(60,82),new Point(12,12),new Size(150,100))==new Rectangle(12,12,48,70),"drag in reverse");
            Check(RegionPicker.Selection(Point.Empty,new Point(159,89),new Size(160,90))==new Rectangle(0,0,160,90),"edge selection");
            Check(RegionPicker.Selection(new Point(30,25),new Point(-200,110),new Size(160,90))==new Rectangle(0,25,30,65),"monitor bounds");
            var shifted=new Rectangle(-1920,-270,4480,1710);
            var clip=RegionPicker.Selection(new Point(1590,300),new Point(2510,730),shifted.Size);
            clip.Offset(shifted.Location);
            Check(clip.Left==-330 && clip.Top==30 && clip.Right==590 && clip.Height==430,"negative-origin dual monitor math");
            foreach(double factor in new[]{0.25,0.5,1.0,1.25,1.5,1.75,2,4,8})
            {
                var p=CanvasView.ToImage(new W.Point(320*factor,144*factor),new W.Size(720*factor,480*factor),new Rectangle(90,150,720,480));
                Check(p==new Point(410,294),"cropped selection at "+factor+"x");
            }
            Check(Shortcut.Default.Modifiers==4 && Shortcut.Default.Key=='Q',"default hotkey Shift + Q");
            var prefs=Preferences.Load(home);prefs.Night=false;prefs.CaptureKey=new Shortcut(3,'G');prefs.Save();
            var saved=Preferences.Load(home);
            Check(saved.CaptureKey.Text=="Ctrl + Alt + G" && !saved.Night,"custom shortcut persisted in isolated directory");
            Check(new Shortcut(0,0x76).Valid && !new Shortcut(0,0x7b).Valid && !new Shortcut(4,0x7b).Valid,"F7 accepted and reserved F12 rejected");
            Check(!new Shortcut(0,'J').Valid && !new Shortcut(8,'S').Valid,"avoid unmodified text keys and OS chords");
            Check(new Shortcut(5,'P').Valid && new Shortcut(7,0x62).Valid && Shortcut.Off.Valid,"custom modifier chords and disabled option");
        }
        static void HistoryTests()
        {
            var store=new HistoryStore(home);
            Shot one,two;
            using(var b=Solid(300,180)){one=store.Create(b);two=store.Create(b);}
            Check(store.Entries().Count()==2 && one.Id!=two.Id,"two captures in succession, unique history");
            var source=File.ReadAllBytes(one.Original);
            var s=store.Load(one);
            var pen=Samples.Mark(Tool.Pen,20,60,240,60,10,"#FF0000");
            pen.Points=new List<Pixel>{new Pixel(20,60),new Pixel(240,60)};
            s=s.Next(pen);
            var eraser=Samples.Mark(Tool.Erase,110,35,110,90,22,"#FF0000");
            eraser.Points=new List<Pixel>{new Pixel(110,35),new Pixel(110,90)};
            s=s.Next(eraser);
            using(var white=Solid(300,180))
            using(var view=Painter.Flatten(white,s))
            {
                Check(Red(view,55,60) && White(view,110,60) && Red(view,135,60),"partial eraser restores original pixels");
                store.Save(one,s,view);
            }
            using(var pic=store.Render(one,false)) Check(Red(pic,60,60) && White(pic,110,60),"persist stroke data and eraser");
            using(var pic=store.Render(two,false)) Check(White(pic,60,60) && !store.Load(two).Modified,"independent histories");
            s=store.Load(one).Jump(-1);
            using(var white=Solid(300,180))
            using(var view=Painter.Flatten(white,s))
            {
                Check(Red(view,110,60) && s.CanRedo,"undo eraser");
                store.Save(one,s,view);
            }
            Check(store.Load(one).CanRedo,"redo survives reopening");
            var area=Samples.Mark(Tool.Crop,30,20,180,120,2,"#FF0000");
            s=s.Next(area);
            Check(!s.CanRedo && s.Visible.Width==150,"new edit after undo removes discarded branch");
            s=s.Next(Samples.Mark(Tool.Box,35,30,90,80,5,"#FF0000"));
            s=s.Next(Samples.Mark(Tool.Cover,55,40,109,65,5,"#000000"));
            s=s.Next(Samples.Mark(Tool.Crop,42,30,155,100,5,"#000000"));
            using(var white=Solid(300,180))
            using(var view=Painter.Flatten(white,s))
            {
                Check(view.Size==new Size(113,70) && Red(view,48,45),"absolute coordinates survive nested crops");
                Check(view.GetPixel(13,10).ToArgb()==Color.Black.ToArgb() && view.GetPixel(66,34).ToArgb()==Color.Black.ToArgb(),
                    "opaque redaction covers first and last selected pixels");
                store.Save(one,s,view);
            }
            Check(File.ReadAllBytes(one.Original).SequenceEqual(source),"source bytes remain unchanged");
            Check(store.Entries().Single(x=>x.Id==one.Id).Edited,"edited badge persisted");
            var reset=s.Next(new Edit{Kind=Tool.Reset});
            Check(!reset.Modified && reset.Visible.Width==300 && reset.Jump(-1).Visible==s.Visible,"restore and undo restore");
            Throws(()=>s.Next(Samples.Mark(Tool.Crop,0,0,40,30,1,"#FF0000")),"invalid crop rejected");
            using(var white=Solid(300,180))
            {
                foreach(var tool in new[]{Tool.Oval,Tool.Arrow,Tool.Box,Tool.Text,Tool.Highlighter,Tool.Number,Tool.Pen})
                {
                    var mark=Samples.Mark(tool,49,40,230,118,tool==Tool.Text?22:tool==Tool.Number?40:9,"#FF0000");
                    if(tool==Tool.Text)mark.Text="文本测试\nText";
                    if(tool==Tool.Number)mark.Text="2";
                    var state=store.Load(two).Next(mark);
                    using(var view=Painter.Flatten(white,state))
                        Check(!Pixels.Bytes(view).SequenceEqual(Pixels.Bytes(white)),"draw "+tool);
                }
            }
            using(var pattern=Solid(120,60))
            {
                using(var g=Graphics.FromImage(pattern))g.FillRectangle(Brushes.Black,0,0,8,60);
                var state=new Scene{Width=120,Height=60,CreatedUtc=DateTime.UtcNow.Ticks};
                state=state.Next(Samples.Mark(Tool.Pixelate,0,0,40,40,20,"#FF0000"));
                using(var view=Painter.Flatten(pattern,state))
                    Check(view.GetPixel(3,3).R==view.GetPixel(14,3).R && view.GetPixel(3,3).R>0 && White(view,49,33),"pixelate only inside bounds");
            }
            var exchange=new Outbox(home,store);
            var ready=exchange.Prepare(new[]{new Choice(two,false),new Choice(one,false)});
            using(var e1=Pixels.Load(ready[0]))
            using(var e2=Pixels.Load(ready[1]))
            {
                Check(e1.Width==300 && e2.Width==113 && e2.GetPixel(16,14).R==0,"send order, edited pixels and crop");
                Check(e2.PropertyItems.All(p=>p.Id!=0x9286 && p.Id!=0x010e),"no annotation journal in exported PNG");
            }
            var originals=exchange.Prepare(new[]{new Choice(one,true)});
            using(var pic=Pixels.Load(originals[0])) Check(pic.Width==300 && White(pic,59,40),"explicit original output");
            using(var joined=Outbox.Join(ready))
                Check(joined.Height==250 && joined.Width==300 && joined.GetPixel(110,193).R==0,"vertical merged image respects selection order");
            var data=Pasteboard.MakeFiles(ready);
            Check(data.GetFileDropList().Cast<string>().SequenceEqual(ready),"clipboard file-drop order");
            var dir=Directory.CreateDirectory(Path.Combine(home,"export")).FullName;
            var first=Outbox.Export(ready,dir);var second=Outbox.Export(ready,dir);
            Check(first.Concat(second).Distinct().Count()==4 && Directory.GetFiles(dir).Length==4,"export does not overwrite existing images");
            var resolving=WindowsShare.Resolve(ready);
            Check(resolving.Wait(TimeSpan.FromSeconds(12)),"resolve files even after a Windows Forms picker has closed");
            var staged=resolving.GetAwaiter().GetResult();
            Check(staged.Length==2 && staged[0].Name==Path.GetFileName(ready[0]),"Windows share resolves local PNGs in order");
            using(var hwnd=new HwndSource(new HwndSourceParameters("ShiPing Share Test"){WindowStyle=0,Width=1,Height=1}))
            using(var manager=new WindowsShare(hwnd.Handle)) Check(manager!=null,"Windows share initialized (no external sending)");
            var batch=Path.GetDirectoryName(ready[0]);
            var unrelated=Path.Combine(batch,"extra.txt");File.WriteAllText(unrelated,"keep");
            Directory.SetLastWriteTimeUtc(batch,DateTime.UtcNow.AddDays(-2));exchange.Purge(false);
            Check(!File.Exists(ready[0]) && File.Exists(unrelated) && File.Exists(originals[0]),"only expired application-owned copies removed");
            string valid=File.ReadAllText(one.Journal);
            File.WriteAllText(one.Journal,"<unreadable>");
            Throws(()=>exchange.Prepare(new[]{new Choice(one,false)}),"never substitute raw screenshot if journal is corrupt");
            File.WriteAllText(one.Journal,valid);
            File.Delete(one.Journal);
            Throws(()=>store.Render(one,false),"missing journal blocks export");
            Check(store.Entries().Single(s2=>s2.Id==one.Id).Broken,"bad record isolated");
        }
        static void OcrTests()
        {
            var languages=LocalOcr.Installed();
            Console.WriteLine("OCR languages: "+String.Join(", ",languages.Select(l=>l.Tag)));
            var zh=languages.FirstOrDefault(l=>l.Tag.StartsWith("zh-Hans"));
            if(zh==null){Console.WriteLine("  SKIP zh-Hans OCR fixtures (simplified Chinese OCR unavailable)");return;}
            SwipeOcrTests(zh.Tag);
            using(var b=Samples.TestWords())
            {
                var text=LocalOcr.ReadAsync(b,zh.Tag).GetAwaiter().GetResult();
                Console.WriteLine(text);
                Check(text.Replace(" ","").Contains("会议时间下午三点"),"recognize Chinese text");
                Check(text.Contains("Windows 11") && text.Contains("2026"),"English + digits and spacing");
                using(var part=Pixels.Crop(b,new Rectangle(0,0,b.Width,48)))
                {
                    string one=LocalOcr.ReadAsync(part,zh.Tag).GetAwaiter().GetResult();
                    Check(one.Contains("三点") && !one.Contains("Windows"),"OCR confined to manually selected region");
                }
            }
            using(var b=Samples.Document())
            using(var part=Pixels.Crop(b,new Rectangle(40,182,500,134)))
            {
                string selected=LocalOcr.ReadAsync(part,zh.Tag).GetAwaiter().GetResult();
                Console.WriteLine(selected);
                Check(selected.Contains("下午三点") && selected.Contains("二楼") && !selected.Contains("主题"),"recognize multiple selected lines");
            }
        }
        internal static void DrawWindow(W.Window win,string name,int width,int height)
        {
            var parent=(W.FrameworkElement)win.Content;
            // Off-screen controls have no presentation source to schedule the next
            // layout automatically after a size-dependent template or binding changes.
            for(int pass=0;pass<3;pass++)
            {
                Dispatcher.CurrentDispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                parent.InvalidateMeasure();
                parent.Measure(new W.Size(width,height));
                parent.Arrange(new W.Rect(0,0,width,height));
                parent.UpdateLayout();
            }
            var target=new RenderTargetBitmap(width,height,96,96,W.Media.PixelFormats.Pbgra32);
            target.Render(parent);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));
            using(var f=File.Create(Path.Combine("out",name+".png")))png.Save(f);
        }
        static void Screens(W.Application app,bool dump)
        {
            string data=Path.Combine(home,"visual");
            var store=new HistoryStore(data);var options=Preferences.Load(data);
            var box=new Outbox(data,store);
            var win=new Shell(store,box,options,m=>{},k=>true,()=>{});
            if(dump){SwipeScreens();DrawWindow(win.Win,"welcome",1156,754);}
            Check(win.Current==null && !win.Button("Send").IsEnabled,"empty app does not share anything");
            Check(win.Get<W.Controls.TextBlock>("EmptyHint").Text.Contains("横划"),
                "the first-run screen explains the gesture after the history list refreshes");
            Samples.Seed(store);
            foreach(var shot in store.Entries().Reverse()) win.AddCaptured(shot);
            Check(win.Items.Count==3 && win.Current.Edited && win.Chosen.Count==0,"new captures open for editing and stay unchecked");
            win.Items[1].Chosen=true;win.Items[0].Chosen=true;
            Check(win.Chosen.Count==2 && win.Chosen.First()==win.Items[1],"manual checkbox order retained");
            if(dump)
            {
                DrawWindow(win.Win,"editor",1156,754);
                win.RecordingSaved(new RecordingResult{Path=Path.Combine(data,"sample.mp4"),Elapsed=TimeSpan.FromSeconds(83)});
                DrawWindow(win.Win,"finished",1156,754);
                win.Get<W.Controls.Border>("SavedMovie").Visibility=W.Visibility.Collapsed;
                win.List.SelectedIndex=1;win.ChooseTool(Tool.Ocr);
                DrawWindow(win.Win,"ocr",1156,754);
                win.List.SelectedIndex=0;win.ChooseTool(Tool.Arrow);
                win.AdaptTo(844);DrawWindow(win.Win,"compact",844,522);
                Check(win.Button("Save").ActualWidth>=42 && win.Get<W.Controls.TextBox>("ShotName").ActualWidth>=110,
                    "compact editor keeps rename field and save icon accessible");
                win.AdaptTo(1080);win.SwitchTheme();DrawWindow(win.Win,"light",1080,690);win.SwitchTheme();
                Check(win.Button("Save").ActualWidth>=88 && win.Get<W.Controls.TextBox>("ShotName").ActualWidth>=145,
                    "wide editor restores save label and expanded rename field");
                win.AdaptTo(1156);
                var helper=new WindowInteropHelper(win.Win);helper.EnsureHandle();
                var review=new Review(win.Win,box,win.Chosen,s=>s.Chosen=false);
                DrawWindow(review.Window,"send",687,560);
                var demoFolder=new HistoryStore(@"D:\拾屏",true);
                var prefs=new SettingsPanel(win.Win,options,box,demoFolder,i=>true);
                DrawWindow(prefs.Window,"settings",562,675);
                var location=new LocationDialog(win.Win,options,demoFolder);
                DrawWindow(location.Window,"location",570,355);
                var recorder=new ScreenRecorder(IntPtr.Zero,true,data,true,30);
                var status=new RecordBar(recorder,()=>{});
                DrawWindow(status.Win,"recordbar",216,49);
                var keys=new KeyRecorder(win.Win,Shortcut.Default,i=>true);
                DrawWindow(keys.Window,"key",474,302);
                PinScreens(win);
                InlineEditorScreens(options);
                TrashScreens(options);
            }
            win.List.SelectedIndex=1;
            var second=win.Current;
            win.MoveHistory(-1);
            Check(!store.Load(second).Modified && store.Load(win.Items[0]).Modified,"edit in second image independent of first");
            win.List.SelectedIndex=0;win.List.SelectedIndex=1;
            Check(win.State.CanRedo,"return to previous image with redo");
            win.MoveHistory(1);
            win.Filter(3);
            Check(win.List.Items.Count==2,"filter chosen photos");
            win.ClearChosen();win.Filter(0);win.SelectVisible(true);
            Check(win.Chosen.Count==3 && win.Chosen[0]==win.Items[2],"select all chronologically");
            win.ReleasePhoto();win.OpenPhoto(win.Items[1]);
            Check(win.State.Modified,"hidden editor reopens saved selection");
            var host=(W.FrameworkElement)win.Win.Content;
            host.Measure(new W.Size(1156,754));host.Arrange(new W.Rect(0,0,1156,754));host.UpdateLayout();
            win.ChooseTool(Tool.Text);win.StartTyping(new Point(70,95));
            var input=win.Get<W.Controls.Grid>("Surface").Children.OfType<W.Controls.Canvas>()
                .SelectMany(c=>c.Children.OfType<W.Controls.TextBox>()).Single();
            input.Text="确认时间\r\n14:30";
            win.EndTyping(true);
            var typed=store.Load(second).Steps.Last();
            Check(typed.Kind==Tool.Text && typed.Text.Replace("\r","")=="确认时间\n14:30","multiline text survives disk reload");
            int beforeCancel=win.State.Cursor;
            win.StartTyping(new Point(35,40));win.EndTyping(false);
            Check(win.State.Cursor==beforeCancel,"cancelling text does not leave an empty undo step");
            var name=win.Get<W.Controls.TextBox>("ShotName");
            name.Text="更改会议时间";
            Check(win.CommitName() && File.Exists(second.Picture) && second.FileLabel=="更改会议时间",
                "editing the file name renames the selected PNG");
            name.Text="";
            Check(win.CommitName() && second.FileLabel==PictureNames.Generated(second.When),"empty name restores automatic title");
            win.SetRecording(true,false);
            Check(win.Button("MovieKey").IsEnabled==false && win.Button("Record").IsEnabled,"stop button remains available while recording");
            win.SetRecording(true,true);
            Check(!win.Button("Record").IsEnabled,"no second recording during finalization");
            win.SetRecording(false,false);
            if(dump && LocalOcr.Installed().Any(x=>x.Tag.StartsWith("zh-Hans")))
            {
                SwipeResult(win.Win,options);
                using(var doc=Samples.Document())
                using(var selection=Pixels.Crop(doc,new Rectangle(40,182,500,134)))
                {
                    var recognition=new Recognition(win.Win,options,selection);
                    var task=Dispatcher.CurrentDispatcher.Invoke(new Func<System.Threading.Tasks.Task>(recognition.Recognize));
                    var until=DateTime.UtcNow.AddSeconds(30);
                    while(!task.IsCompleted && DateTime.UtcNow<until)
                    {
                        Dispatcher.CurrentDispatcher.Invoke(new Action(()=>{}),DispatcherPriority.Background);
                        System.Threading.Thread.Sleep(8);
                    }
                    Check(task.IsCompleted,"OCR dialog completes within 30 seconds");
                    task.GetAwaiter().GetResult();
                    DrawWindow(recognition.Window,"recognition",590,529);
                    Check(recognition.Result.Contains("下午三点") && recognition.Result.Contains("二楼"),
                        "OCR dialog presents text from selected area");
                }
            }
            win.ReleasePhoto();
        }
        static void TrashScreens(Preferences options)
        {
            string data=Path.Combine(home,"visual-trash");
            var store=new HistoryStore(data);
            var box=new Outbox(data,store);
            Samples.Seed(store);
            var win=new Shell(store,box,options,m=>{},k=>true,()=>{});
            var helper=new WindowInteropHelper(win.Win);helper.EnsureHandle();
            // Delete 1 item to showcase inline undo bar + header TrashHistory badge in dark and light themes
            win.DeleteShots(new[]{win.Items[1]});
            DrawWindow(win.Win,"undo",1156,754);
            win.AdaptTo(1080);win.SwitchTheme();DrawWindow(win.Win,"undo-light",1080,690);win.SwitchTheme();
            win.AdaptTo(1156);
            // Delete second (edited) item so TrashDialog showcases multiple entries with thumbnails and edited badge
            win.DeleteShots(new[]{win.Items[0]});
            var trashDark=win.CreateTrashDialog();
            DrawWindow(trashDark.Window,"trash",700,560);
            win.SwitchTheme();
            var trashLight=win.CreateTrashDialog();
            DrawWindow(trashLight.Window,"trash-light",700,560);
            win.SwitchTheme();
            // Delete final remaining item (1 -> 0) to verify empty welcome state keeps Undo bar & TrashHistory visible
            win.DeleteShots(new[]{win.Items[0]});
            DrawWindow(win.Win,"undo-empty",1156,754);
            win.ReleasePhoto();
        }
        static T FindChild<T>(W.DependencyObject root,string name=null) where T:W.FrameworkElement
        {
            if(root==null)return null;
            var match=root as T;
            if(match!=null && (name==null || match.Name==name))return match;
            for(int i=0;i<W.Media.VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var found=FindChild<T>(W.Media.VisualTreeHelper.GetChild(root,i),name);
                if(found!=null)return found;
            }
            return null;
        }
        static void LayoutWindow(W.Window win,double width,double height)
        {
            var parent=(W.FrameworkElement)win.Content;
            for(int pass=0;pass<3;pass++)
            {
                Dispatcher.CurrentDispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                parent.InvalidateMeasure();
                parent.Measure(new W.Size(width,height));
                parent.Arrange(new W.Rect(0,0,width,height));
                parent.UpdateLayout();
            }
        }
        static W.Controls.Button DeleteButtonOf(Shell win,Shot item)
        {
            var row=win.List.ItemContainerGenerator.ContainerFromItem(item) as W.Controls.ListBoxItem;
            Check(row!=null,"history row materialized for "+item.Title);
            row.ApplyTemplate();row.UpdateLayout();
            var button=FindChild<W.Controls.Button>(row,"DeleteItem");
            Check(button!=null,"per-item delete button present on "+item.Title);
            return button;
        }
        static void ClickItemDelete(W.Controls.Button button)
        {
            var down=new W.Input.MouseButtonEventArgs(W.Input.Mouse.PrimaryDevice,0,W.Input.MouseButton.Left){
                RoutedEvent=W.UIElement.MouseLeftButtonDownEvent,Source=button};
            button.RaiseEvent(down);
            Check(down.Handled,"per-item delete button stops mouse down from selecting row");
            var up=new W.Input.MouseButtonEventArgs(W.Input.Mouse.PrimaryDevice,0,W.Input.MouseButton.Left){
                RoutedEvent=W.UIElement.MouseLeftButtonUpEvent,Source=button};
            button.RaiseEvent(up);
            button.RaiseEvent(new W.RoutedEventArgs(W.Controls.Primitives.ButtonBase.ClickEvent,button));
        }
        static void ClickButton(W.Controls.Button button)
        {
            Check(button!=null && button.IsEnabled,"button ready to click");
            button.RaiseEvent(new W.RoutedEventArgs(W.Controls.Primitives.ButtonBase.ClickEvent,button));
        }
        static List<T> FindChildren<T>(W.DependencyObject root,string name=null) where T:W.FrameworkElement
        {
            var found=new List<T>();
            if(root==null)return found;
            var match=root as T;
            if(match!=null && (name==null || match.Name==name))found.Add(match);
            for(int i=0;i<W.Media.VisualTreeHelper.GetChildrenCount(root);i++)
                found.AddRange(FindChildren<T>(W.Media.VisualTreeHelper.GetChild(root,i),name));
            return found;
        }
        static void CheckHeaderLayout(Shell win,double width,double height,string mode)
        {
            win.AdaptTo(width);LayoutWindow(win.Win,width,height);
            var title=win.Get<W.Controls.TextBlock>("HistoryTitle");
            var countText=win.Get<W.Controls.TextBlock>("HistoryCount");
            var trashBtn=win.Button("TrashHistory");
            var filterBtn=win.Button("Filter");
            var manageBtn=win.Button("Manage");
            var parent=(W.FrameworkElement)win.Win.Content;
            Check(trashBtn.Visibility==W.Visibility.Visible && trashBtn.IsEnabled &&
                trashBtn.ActualWidth>=28 && trashBtn.ActualHeight>=28,
                "TrashHistory header button visible and clickable in "+mode);
            double titleRight=title.TranslatePoint(new W.Point(title.ActualWidth,0),parent).X;
            double leftEnd=countText.Visibility==W.Visibility.Visible
                ?Math.Max(titleRight,countText.TranslatePoint(new W.Point(countText.ActualWidth,0),parent).X)
                :titleRight;
            double trashLeft=trashBtn.TranslatePoint(new W.Point(0,0),parent).X;
            double trashRight=trashBtn.TranslatePoint(new W.Point(trashBtn.ActualWidth,0),parent).X;
            double filterLeft=filterBtn.TranslatePoint(new W.Point(0,0),parent).X;
            double filterRight=filterBtn.TranslatePoint(new W.Point(filterBtn.ActualWidth,0),parent).X;
            double manageLeft=manageBtn.TranslatePoint(new W.Point(0,0),parent).X;
            Check(leftEnd<=trashLeft+0.5 && trashRight<=filterLeft+0.5 && filterRight<=manageLeft+0.5,
                "TrashHistory button sits left of Filter without overlapping header text in "+mode);
            var undoBar=win.Get<W.Controls.Border>("UndoDeleteBar");
            if(undoBar.Visibility==W.Visibility.Visible)
            {
                var undoText=win.Get<W.Controls.TextBlock>("UndoDeleteText");
                var undoBtn=win.Button("UndoDelete");
                var dismissBtn=win.Button("DismissUndoDelete");
                double undoTextRight=undoText.TranslatePoint(new W.Point(undoText.ActualWidth,0),undoBar).X;
                double undoBtnLeft=undoBtn.TranslatePoint(new W.Point(0,0),undoBar).X;
                double undoBtnRight=undoBtn.TranslatePoint(new W.Point(undoBtn.ActualWidth,0),undoBar).X;
                double dismissLeft=dismissBtn.TranslatePoint(new W.Point(0,0),undoBar).X;
                double dismissRight=dismissBtn.TranslatePoint(new W.Point(dismissBtn.ActualWidth,0),undoBar).X;
                Check(undoBtn.ActualWidth>=40 && dismissBtn.ActualWidth>=20 &&
                    undoTextRight<=undoBtnLeft+0.5 && undoBtnRight<=dismissLeft+0.5 && dismissRight<=undoBar.ActualWidth+0.5,
                    "inline undo bar controls stay clear and unclipped in "+mode);
            }
        }
        static void ItemDeleteTests()
        {
            string data=Path.Combine(home,"delete");
            var store=new HistoryStore(data);
            var options=Preferences.Load(data);
            var box=new Outbox(data,store);
            var start=DateTime.Today.AddHours(10).AddMinutes(0).ToUniversalTime();
            Shot broken,mid2,mid1,newest;
            using(var bmp=Solid(320,200))
            {
                broken=store.Create(bmp,start);
                mid2=store.Create(bmp,start.AddSeconds(10));
                mid1=store.Create(bmp,start.AddSeconds(20));
                newest=store.Create(bmp,start.AddSeconds(30));
                var s1=store.Load(mid1).Next(Samples.Mark(Tool.Box,20,20,90,70,4,"#FF0000"));
                using(var v=Painter.Flatten(bmp,s1))store.Save(mid1,s1,v);
                var s2=store.Load(newest).Next(Samples.Mark(Tool.Arrow,30,30,140,90,5,"#FFDF48"));
                using(var v=Painter.Flatten(bmp,s2)){store.Save(newest,s2,v);store.Rename(newest,s2,"单图删除测试",v);}
            }
            File.Delete(broken.Journal);
            var win=new Shell(store,box,options,m=>{},k=>true,()=>{});
            new WindowInteropHelper(win.Win).EnsureHandle();
            Check(win.Items.Count==4 && win.Current.Id==newest.Id,"isolated delete suite loaded four records");
            Check(win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Collapsed &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Collapsed,
                "undo bar and trash badge stay hidden before any deletion");
            var loadedNewest=win.Items[0];
            var loadedMid1=win.Items[1];
            var loadedMid2=win.Items[2];
            var loadedBroken=win.Items[3];
            Check(loadedBroken.Broken,"corrupt fixture marked broken");

            // Verify header TrashHistory button and per-item delete geometry across wide/medium/compact widths
            CheckHeaderLayout(win,1156,754,"wide-260");
            var wideDelete=DeleteButtonOf(win,loadedNewest);
            Check(wideDelete.Visibility==W.Visibility.Visible && wideDelete.ActualWidth>=24 && wideDelete.ActualHeight>=24,
                "per-item delete button visible with usable hit target in wide layout");
            CheckHeaderLayout(win,844,522,"medium-242");
            var compactRow=win.List.ItemContainerGenerator.ContainerFromItem(loadedNewest) as W.Controls.ListBoxItem;
            var compactDelete=DeleteButtonOf(win,loadedNewest);
            var compactGrid=FindChild<W.Controls.Grid>(compactRow);
            var compactMeta=compactGrid.Children.OfType<W.Controls.StackPanel>().Single(p=>W.Controls.Grid.GetColumn(p)==2);
            double metaRight=compactMeta.TranslatePoint(new W.Point(compactMeta.ActualWidth,0),compactRow).X;
            double deleteLeft=compactDelete.TranslatePoint(new W.Point(0,0),compactRow).X;
            Check(compactDelete.Visibility==W.Visibility.Visible && compactDelete.ActualWidth>=24 && compactDelete.ActualHeight>=24 &&
                metaRight<=deleteLeft+0.5 && compactMeta.ActualWidth>=64,
                "per-item delete button stays clear of timestamps and edited badge in medium layout");
            CheckHeaderLayout(win,780,522,"compact-214");
            win.AdaptTo(1156);LayoutWindow(win.Win,1156,754);

            // Direct delete non-active unchecked item without confirmation popup or selection change
            int selectionChanges=0;
            win.List.SelectionChanged+=delegate{selectionChanges++;};
            string mid2Folder=loadedMid2.Folder,mid2Picture=loadedMid2.Picture;
            ClickItemDelete(DeleteButtonOf(win,loadedMid2));
            LayoutWindow(win.Win,1156,754);
            Check(selectionChanges==0 && win.List.SelectedItem==loadedNewest && win.Current==loadedNewest,
                "direct non-active delete preserves active selection and editor with zero confirmation");
            Check(win.Items.Count==3 && !win.Items.Contains(loadedMid2) && win.Chosen.Count==0,
                "non-active item removed without toggling checkbox");
            Check(!Directory.Exists(mid2Folder) && !File.Exists(mid2Picture) && store.TrashCount()==1,
                "direct delete moves item folder and managed PNG into persistent Trash");
            Check(win.Get<W.Controls.TextBlock>("HistoryCount").Text=="3" &&
                win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("UndoDeleteText").Text=="已删除 1 张" &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("TrashBadgeText").Text=="1",
                "direct delete shows inline undo bar and trash count badge");

            // Check inline undo bar layout across all sidebar widths
            CheckHeaderLayout(win,1156,754,"wide-260-undo");
            CheckHeaderLayout(win,844,522,"medium-242-undo");
            CheckHeaderLayout(win,780,522,"compact-214-undo");
            win.AdaptTo(1156);LayoutWindow(win.Win,1156,754);

            // Second consecutive delete (checked edited non-active item) pushes multi-step undo stack
            loadedNewest.Chosen=true;loadedMid1.Chosen=true;
            Check(win.Chosen.Count==2,"two items checked before deleting one");
            string mid1Folder=loadedMid1.Folder,mid1Picture=loadedMid1.Picture;
            ClickItemDelete(DeleteButtonOf(win,loadedMid1));
            LayoutWindow(win.Win,1156,754);
            Check(selectionChanges==0 && win.Current==loadedNewest && win.Chosen.Count==1 && win.Chosen[0]==loadedNewest,
                "deleting checked non-active item updates checked list and keeps selection");
            Check(!Directory.Exists(mid1Folder) && !File.Exists(mid1Picture) && store.TrashCount()==2 && win.UndoDepth==2,
                "second consecutive delete increments trash count and multi-step undo stack");

            // Multi-step Undo: step 1 restores edited mid1 (shot + PNG + annotations) and opens it
            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            var restoredMid1=win.Items.SingleOrDefault(s=>s.Id==mid1.Id);
            Check(restoredMid1!=null && win.Items.Count==3 && win.Current==restoredMid1 && restoredMid1.Edited,
                "first undo restores last deleted item with edited flag and opens it");
            Check(File.Exists(restoredMid1.Picture) && store.Load(restoredMid1).Modified && store.TrashCount()==1 && win.UndoDepth==1,
                "first undo restores managed PNG and edit journal while keeping earlier undo step");
            using(var rendered=store.Render(restoredMid1,false))
                Check(Red(rendered,20,20),"restored screenshot retains saved annotations");
            Check(win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("TrashBadgeText").Text=="1",
                "undo bar remains visible for remaining undo step");

            // Multi-step Undo: step 2 restores mid2 and hides undo bar & trash badge
            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            var restoredMid2=win.Items.SingleOrDefault(s=>s.Id==mid2.Id);
            Check(restoredMid2!=null && win.Items.Count==4 && win.Current==restoredMid2 && File.Exists(restoredMid2.Picture),
                "second undo restores earlier deleted item and managed PNG");
            Check(win.Items[0].Id==newest.Id && win.Items[1].Id==mid1.Id && win.Items[2].Id==mid2.Id && win.Items[3].Id==broken.Id,
                "restored items return in descending capture order");
            Check(win.UndoDepth==0 && store.TrashCount()==0 &&
                win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Collapsed &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Collapsed,
                "exhausting undo stack hides undo bar and clears trash badge");

            // Delete broken non-active item (checkbox disabled, delete button enabled)
            win.List.SelectedItem=loadedNewest;
            LayoutWindow(win.Win,1156,754);
            var brokenRow=win.List.ItemContainerGenerator.ContainerFromItem(loadedBroken) as W.Controls.ListBoxItem;
            var brokenCheck=FindChild<W.Controls.CheckBox>(brokenRow);
            var brokenDelete=DeleteButtonOf(win,loadedBroken);
            Check(brokenCheck!=null && !brokenCheck.IsEnabled && brokenDelete.IsEnabled,
                "broken item disables checkbox while keeping per-item delete enabled");
            string brokenFolder=loadedBroken.Folder;
            ClickItemDelete(brokenDelete);
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==3 && win.Current==loadedNewest && !Directory.Exists(brokenFolder),
                "broken item soft-deleted cleanly");

            // Dismiss undo bar hides bar without removing items from Trash
            ClickButton(win.Button("DismissUndoDelete"));
            Check(win.UndoDepth==0 && win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Collapsed &&
                store.TrashCount()==1 && win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Visible,
                "dismissing undo bar hides bar while keeping trashed item in 历史删除");

            // Clear broken item from Trash via TrashDialog before next tests
            var cleanTrash=win.CreateTrashDialog();
            cleanTrash.ConfirmClear=p=>true;
            cleanTrash.ClearAll();
            Check(store.TrashCount()==0,"cleaned broken item from trash");

            // Toolbar Delete button & Delete key both soft-delete directly with zero confirmation
            win.List.SelectedItem=restoredMid2;
            LayoutWindow(win.Win,1156,754);
            ClickButton(win.Button("Delete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==2 && !win.Items.Contains(restoredMid2) && store.TrashCount()==1 && win.UndoDepth==1,
                "bottom toolbar delete button soft-deletes active shot directly");
            win.List.SelectedItem=restoredMid1;
            LayoutWindow(win.Win,1156,754);
            using(var src=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("KeyTest"){Width=1,Height=1}))
            {
                var delKey=new W.Input.KeyEventArgs(W.Input.Keyboard.PrimaryDevice,src,0,W.Input.Key.Delete){
                    RoutedEvent=W.UIElement.PreviewKeyDownEvent,Source=win.Win};
                win.Win.RaiseEvent(delKey);
                LayoutWindow(win.Win,1156,754);
                Check(delKey.Handled && win.Items.Count==1 && !win.Items.Contains(restoredMid1) && store.TrashCount()==2 && win.UndoDepth==2,
                    "Delete key soft-deletes active shot directly without confirmation");
            }

            // Undo both back, then test bulk delete-selected + single-click Undo restoring batch
            ClickButton(win.Button("UndoDelete"));
            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==3 && store.TrashCount()==0,"restored toolbar and Delete-key items");
            win.ClearChosen();
            win.Items[1].Chosen=true;win.Items[2].Chosen=true;
            win.DeleteShots(win.Chosen.ToList());
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==1 && win.Chosen.Count==0 && store.TrashCount()==2 &&
                win.Get<W.Controls.TextBlock>("UndoDeleteText").Text=="已删除 2 张",
                "bulk delete-selected shows batch count in undo bar");
            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==3 && store.TrashCount()==0,"single undo click restores entire deleted batch");

            // Filtered view: deleting last matching item shows filtered empty state while keeping undo & TrashHistory accessible
            loadedNewest.Chosen=true;
            win.Filter(3);
            LayoutWindow(win.Win,1156,754);
            Check(win.List.Items.Count==1 && win.Current==loadedNewest,"checked filter shows only checked item");
            ClickItemDelete(DeleteButtonOf(win,loadedNewest));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==2 && win.List.Items.Count==0 && win.Current==null && win.Chosen.Count==0,
                "deleting last filtered item clears selection and checked state while preserving hidden items");
            Check(win.Get<W.Controls.StackPanel>("NoHistory").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("HistoryEmptyText").Text=="暂无符合条件的截图" &&
                win.Button("AllAgain").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Visible &&
                win.Button("TrashHistory").IsEnabled,
                "deleting last filtered item keeps undo bar and TrashHistory accessible");
            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==3 && win.Current!=null && win.Current.Id==newest.Id && win.List.Items.Count==3,
                "undo from empty filtered view resets filter and reopens restored shot");

            // Failed MoveToTrash rolls back cleanly without pushing undo or modifying files
            var victim=win.Items[0];
            store.MoveDirectory=(src,dst)=>{throw new IOException("simulated lock");};
            ClickItemDelete(DeleteButtonOf(win,victim));
            Check(win.Items.Count==3 && win.Current==victim && Directory.Exists(victim.Folder) && File.Exists(victim.Picture),
                "failed soft-delete preserves item and rolls back managed PNG");
            Check(win.UndoDepth==0 && store.TrashCount()==0 && win.Get<W.Controls.TextBlock>("NoticeText").Text.Contains("未能"),
                "failed soft-delete leaves undo stack untouched and reports notice");
            store.MoveDirectory=null;

            // Delete active item with in-progress text entry commits text, advances selection, and undo restores typed text
            win.ChooseTool(Tool.Text);win.StartTyping(new Point(20,20));
            var activeInput=win.Get<W.Controls.Grid>("Surface").Children.OfType<W.Controls.Canvas>()
                .SelectMany(c=>c.Children.OfType<W.Controls.TextBox>()).Single();
            activeInput.Text="待撤回文字";
            var secondItem=win.Items[1];
            ClickItemDelete(DeleteButtonOf(win,victim));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==2 && win.List.SelectedItem==secondItem && win.Current==secondItem,
                "deleting active item with open text input advances selection to remaining item");
            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Current!=null && win.Current.Id==victim.Id &&
                store.Load(win.Current).Steps.Any(st=>st.Kind==Tool.Text && st.Text=="待撤回文字"),
                "undoing active delete restores committed in-progress text edit");

            // CRITICAL EDGE CASE: Deleting VERY LAST item (1 -> 0) keeps Undo bar & 历史删除 visible and clickable!
            win.DeleteShots(new[]{win.Items[0],win.Items[1]});
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==1,"one item remaining before final delete");
            var lastShot=win.Items[0];
            ClickItemDelete(DeleteButtonOf(win,lastShot));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==0 && win.List.Items.Count==0 && win.List.SelectedIndex==-1 && win.Current==null && win.Output==null,
                "deleting final remaining item clears list and editor");
            Check(win.Get<W.Controls.Grid>("Editor").Visibility==W.Visibility.Collapsed &&
                win.Get<W.Controls.Grid>("Empty").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.StackPanel>("NoHistory").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("HistoryEmptyText").Text=="暂无截图" &&
                win.Get<W.Controls.TextBlock>("HistoryCount").Text=="0" &&
                !win.Get<W.Controls.CheckBox>("SelectAll").IsEnabled &&
                !win.Button("DeletePicked").IsEnabled &&
                !win.Button("Send").IsEnabled && !win.Button("Uncheck").IsEnabled,
                "deleting final remaining item transitions cleanly to empty welcome state");
            Check(win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Visible &&
                win.Button("UndoDelete").IsEnabled &&
                win.Button("TrashHistory").Visibility==W.Visibility.Visible &&
                win.Button("TrashHistory").IsEnabled &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("TrashBadgeText").Text=="3",
                "deleting very last item (1->0) keeps Undo bar and 历史删除 visible and clickable");
            CheckHeaderLayout(win,1156,754,"empty-wide-undo");
            CheckHeaderLayout(win,780,522,"empty-compact-undo");
            win.AdaptTo(1156);LayoutWindow(win.Win,1156,754);

            // Undo directly from 0-item empty state brings shot + editor back cleanly
            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==1 && win.Current!=null && win.Current.Id==lastShot.Id &&
                win.Get<W.Controls.Grid>("Editor").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.Grid>("Empty").Visibility==W.Visibility.Collapsed,
                "clicking Undo in 0-item empty state restores shot and reopens editor");

            // Delete that item again so all 3 items are in Trash for 历史删除 dialog tests (2 undo batches: [newest,mid1] and [lastShot])
            ClickItemDelete(DeleteButtonOf(win,win.Items[0]));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==0 && store.TrashCount()==3 && win.UndoDepth==2,"three items staged in 历史删除");

            // Open 历史删除 dialog and test live Restore, single Permanent Delete (no confirm), undo-stack pruning, and Clear All
            var trash=win.CreateTrashDialog();
            LayoutWindow(trash.Window,700,560);
            Check(trash.Entries.Count==3,"TrashDialog displays all three persisted deleted screenshots");
            Check(trash.Entries[0].Id==lastShot.Id,"TrashDialog sorts newest-deleted first");

            // Restore an edited item from 历史删除 -> live main window update + undo stack pruned
            var editedEntry=trash.Entries.Single(e=>e.Id==mid1.Id);
            Check(editedEntry.Edited && editedEntry.Thumb!=null,"TrashDialog entry exposes edited flag and thumbnail");
            var trashRoot=(W.DependencyObject)trash.Window.Content;
            var restoreBtn=FindChildren<W.Controls.Button>(trashRoot,"RestoreTrashItem")
                .Single(b=>String.Equals(b.Tag as string,editedEntry.Id,StringComparison.OrdinalIgnoreCase));
            ClickButton(restoreBtn);
            LayoutWindow(trash.Window,700,560);
            LayoutWindow(win.Win,1156,754);
            Check(trash.Entries.Count==2 && win.Items.Count==1 && win.Current!=null && win.Current.Id==mid1.Id &&
                win.Current.Edited && File.Exists(win.Current.Picture),
                "restoring from 历史删除 updates main window live with PNG and edits intact");
            Check(win.Get<W.Controls.TextBlock>("TrashBadgeText").Text=="2","TrashBadge decrements live on restore");

            // Permanent delete ("彻底删除") newest-deleted item -> files completely gone from disk + pruned from undo stack!
            var permEntry=trash.Entries.Single(e=>e.Id==lastShot.Id);
            string permFolder=permEntry.Folder;
            Check(Directory.Exists(permFolder),"trashed folder exists before permanent delete");
            var permBtn=FindChildren<W.Controls.Button>(trashRoot,"PermanentDeleteTrashItem")
                .Single(b=>String.Equals(b.Tag as string,permEntry.Id,StringComparison.OrdinalIgnoreCase));
            ClickButton(permBtn);
            LayoutWindow(trash.Window,700,560);
            LayoutWindow(win.Win,1156,754);
            Check(!Directory.Exists(permFolder) && trash.Entries.Count==1 && store.TrashCount()==1,
                "single-row permanent delete wipes files completely from disk with no confirmation popup");
            Check(win.UndoDepth==1 && win.Get<W.Controls.TextBlock>("TrashBadgeText").Text=="1" &&
                win.Get<W.Controls.TextBlock>("UndoDeleteText").Text=="已删除 1 张",
                "permanent delete prunes deleted ID from undo stack and updates remaining batch count");

            // Clear All ("清空历史删除"): cancel keeps item, confirm wipes disk & collapses undo bar and badge
            var clearPrompts=new List<string>();
            bool allowClear=false;
            trash.ConfirmClear=p=>{clearPrompts.Add(p);return allowClear;};
            var remainingFolder=trash.Entries[0].Folder;
            var clearBtn=FindChild<W.Controls.Button>(trashRoot,"ClearAllTrash");
            ClickButton(clearBtn);
            Check(clearPrompts.Count==1 && trash.Entries.Count==1 && Directory.Exists(remainingFolder),
                "cancelling Clear All keeps trashed screenshot on disk");
            allowClear=true;
            ClickButton(clearBtn);
            LayoutWindow(trash.Window,700,560);
            LayoutWindow(win.Win,1156,754);
            Check(clearPrompts.Count==2 && trash.Entries.Count==0 && store.TrashCount()==0 && !Directory.Exists(remainingFolder),
                "confirming Clear All permanently deletes all trashed files from disk");
            Check(!clearBtn.IsEnabled && win.UndoDepth==0 &&
                win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Collapsed &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Collapsed,
                "Clear All disables Clear button, clears undo stack, and hides undo bar and badge");
            var emptyLabels=FindChildren<W.Controls.TextBlock>(trashRoot).Select(t=>t.Text).ToList();
            Check(emptyLabels.Contains("暂无已删除的截图"),"TrashDialog shows clean empty state after clearing");
            win.ReleasePhoto();
        }
        static void ClickCheckBox(W.Controls.CheckBox box,bool value)
        {
            Check(box!=null && box.IsEnabled,"checkbox ready to click");
            box.IsChecked=value;
            box.RaiseEvent(new W.RoutedEventArgs(W.Controls.Primitives.ButtonBase.ClickEvent,box));
        }
        static void CheckFooterLayout(Shell win,double width,double height,string mode)
        {
            win.AdaptTo(width);LayoutWindow(win.Win,width,height);
            var footer=win.Get<W.Controls.Grid>("FooterActions");
            var selectAll=win.Get<W.Controls.CheckBox>("SelectAll");
            var deleteBtn=win.Button("DeletePicked");
            var uncheckBtn=win.Button("Uncheck");
            Check(deleteBtn.Visibility==W.Visibility.Visible &&
                deleteBtn.ActualWidth>=44 && deleteBtn.ActualHeight>=24,
                "DeletePicked footer button visible with usable hit target in "+mode);
            var delIcon=FindChild<W.Shapes.Path>(deleteBtn);
            var delLabel=FindChild<W.Controls.TextBlock>(deleteBtn);
            string expectedLabel=width<810?"删除":"删除所选";
            Check(delIcon!=null && delLabel!=null && delLabel.Text==expectedLabel,
                "DeletePicked shows Trash icon and '"+expectedLabel+"' label in "+mode);
            double selectLeft=selectAll.TranslatePoint(new W.Point(0,0),footer).X;
            double selectRight=selectAll.TranslatePoint(new W.Point(selectAll.ActualWidth,0),footer).X;
            double delLeft=deleteBtn.TranslatePoint(new W.Point(0,0),footer).X;
            double delRight=deleteBtn.TranslatePoint(new W.Point(deleteBtn.ActualWidth,0),footer).X;
            double uncheckLeft=uncheckBtn.TranslatePoint(new W.Point(0,0),footer).X;
            double uncheckRight=uncheckBtn.TranslatePoint(new W.Point(uncheckBtn.ActualWidth,0),footer).X;
            double labelNaturalRight=delLabel.TranslatePoint(new W.Point(delLabel.DesiredSize.Width,0),deleteBtn).X;
            Check(selectLeft>=-0.5 && selectRight<=delLeft-2.0 &&
                delRight<=uncheckLeft-2.0 && uncheckRight<=footer.ActualWidth+0.5 &&
                labelNaturalRight<=deleteBtn.ActualWidth+0.5,
                "DeletePicked sits cleanly between SelectAll and Uncheck with zero clipping in "+mode);
        }
        static void BulkDeletePickedTests()
        {
            string data=Path.Combine(home,"bulk-delete");
            var store=new HistoryStore(data);
            var options=Preferences.Load(data);
            var box=new Outbox(data,store);
            var start=DateTime.Today.AddHours(11).AddMinutes(0).ToUniversalTime();
            Shot first,second,third;
            using(var bmp=Solid(320,200))
            {
                first=store.Create(bmp,start);
                second=store.Create(bmp,start.AddSeconds(10));
                third=store.Create(bmp,start.AddSeconds(20));
                var s2=store.Load(second).Next(Samples.Mark(Tool.Box,20,20,90,70,4,"#FF0000"));
                using(var v=Painter.Flatten(bmp,s2))store.Save(second,s2,v);
                var s3=store.Load(third).Next(Samples.Mark(Tool.Arrow,30,30,140,90,5,"#FFDF48"));
                using(var v=Painter.Flatten(bmp,s3))store.Save(third,s3,v);
            }
            var win=new Shell(store,box,options,m=>{},k=>true,()=>{});
            new WindowInteropHelper(win.Win).EnsureHandle();
            LayoutWindow(win.Win,1156,754);

            // 1. Disabled at 0 checked with descriptive tooltip and zero overlap across all sidebar widths
            var selectAll=win.Get<W.Controls.CheckBox>("SelectAll");
            var deletePicked=win.Button("DeletePicked");
            var uncheck=win.Button("Uncheck");
            Check(win.Items.Count==3 && win.Chosen.Count==0,"bulk-delete fixture loaded three records");
            Check(!deletePicked.IsEnabled && (deletePicked.ToolTip as string)=="请先勾选要删除的截图" &&
                W.Controls.ToolTipService.GetShowOnDisabled(deletePicked),
                "DeletePicked starts disabled with helpful tooltip enabled on disabled state");
            Check(!uncheck.IsEnabled && (uncheck.Content as string)=="已选 0 张",
                "Uncheck shows 0 selected at initial state");
            CheckFooterLayout(win,1156,754,"wide-260-unchecked");
            CheckFooterLayout(win,844,522,"medium-242-unchecked");
            CheckFooterLayout(win,780,522,"compact-214-unchecked");

            // 2. Checking individual items enables DeletePicked with dynamic count tooltip
            win.Items[0].Chosen=true;
            Check(deletePicked.IsEnabled && (deletePicked.ToolTip as string)=="一键删除已勾选的 1 张截图（可撤回）",
                "checking 1 item enables DeletePicked with count-1 tooltip");
            win.Items[1].Chosen=true;
            Check(deletePicked.IsEnabled && (deletePicked.ToolTip as string)=="一键删除已勾选的 2 张截图（可撤回）" &&
                uncheck.IsEnabled && (uncheck.Content as string)=="取消勾选",
                "checking 2 items updates DeletePicked tooltip and enables Uncheck");
            CheckFooterLayout(win,1156,754,"wide-260-checked-dark");
            CheckFooterLayout(win,844,522,"medium-242-checked-dark");
            CheckFooterLayout(win,780,522,"compact-214-checked-dark");
            win.SwitchTheme();
            CheckFooterLayout(win,1156,754,"wide-260-checked-light");
            CheckFooterLayout(win,844,522,"medium-242-checked-light");
            CheckFooterLayout(win,780,522,"compact-214-checked-light");
            win.SwitchTheme();
            win.AdaptTo(1156);LayoutWindow(win.Win,1156,754);

            // 3. Clearing selection disables DeletePicked again
            ClickButton(uncheck);
            Check(win.Chosen.Count==0 && !deletePicked.IsEnabled &&
                (deletePicked.ToolTip as string)=="请先勾选要删除的截图",
                "clicking Uncheck disables DeletePicked and resets tooltip");

            // 4. Partial one-click bulk delete (2 of 3) with zero confirmation + single-click Undo restoring entire batch
            var shotThird=win.Items[0];
            var shotSecond=win.Items[1];
            var shotFirst=win.Items[2];
            string thirdFolder=shotThird.Folder,thirdPic=shotThird.Picture;
            string secondFolder=shotSecond.Folder,secondPic=shotSecond.Picture;
            shotThird.Chosen=true;shotSecond.Chosen=true;
            ClickButton(deletePicked);
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==1 && win.Items[0]==shotFirst && win.Current==shotFirst && win.Chosen.Count==0,
                "one-click DeletePicked removes only checked shots with zero confirmation");
            Check(selectAll.IsChecked==false && !deletePicked.IsEnabled &&
                (deletePicked.ToolTip as string)=="请先勾选要删除的截图" &&
                !uncheck.IsEnabled && (uncheck.Content as string)=="已选 0 张" && !win.Button("Send").IsEnabled,
                "one-click DeletePicked resets SelectAll, counts, DeletePicked, and Send state");
            Check(!Directory.Exists(thirdFolder) && !File.Exists(thirdPic) &&
                !Directory.Exists(secondFolder) && !File.Exists(secondPic) &&
                store.TrashCount()==2 && win.UndoDepth==1,
                "one-click DeletePicked moves all checked shots to Trash as one undoable batch");
            Check(win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("UndoDeleteText").Text=="已删除 2 张" &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("TrashBadgeText").Text=="2",
                "one-click DeletePicked updates inline undo bar and 历史删除 badge");

            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==3 && store.TrashCount()==0 && win.UndoDepth==0 &&
                win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Collapsed &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Collapsed,
                "single-click Undo restores entire deleted batch and clears undo bar and badge");
            var restoredSecond=win.Items.Single(s=>s.Id==second.Id);
            Check(restoredSecond.Edited && File.Exists(restoredSecond.Picture),
                "restored batch preserves edited flag and managed PNG");
            using(var rendered=store.Render(restoredSecond,false))
                Check(Red(rendered,20,20),"restored batch retains saved annotations");

            // 5. Filtered view: SelectAll selects visible filtered items and DeletePicked deletes those checked items
            win.Filter(2);
            LayoutWindow(win.Win,1156,754);
            Check(win.List.Items.Count==2,"edited filter shows only 2 edited shots");
            ClickCheckBox(selectAll,true);
            Check(win.Chosen.Count==2 && deletePicked.IsEnabled &&
                (deletePicked.ToolTip as string)=="一键删除已勾选的 2 张截图（可撤回）",
                "SelectAll in filtered view checks only visible items and enables DeletePicked");
            ClickButton(deletePicked);
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==1 && win.List.Items.Count==0 && win.Chosen.Count==0 && !deletePicked.IsEnabled &&
                store.TrashCount()==2 && win.UndoDepth==1 &&
                win.Get<W.Controls.TextBlock>("TrashBadgeText").Text=="2" &&
                win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Visible,
                "DeletePicked in filtered view deletes only checked visible shots while keeping hidden items and undo accessible");
            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==3 && win.List.Items.Count==2 && store.TrashCount()==0,
                "Undo after filtered DeletePicked restores edited shots back into active edited filter");
            win.Filter(0);
            LayoutWindow(win.Win,1156,754);
            Check(win.List.Items.Count==3,"clearing filter displays all three shots");

            // 6. SelectAll -> one-click DeletePicked deletes ALL shots (3 -> 0 welcome state) + single-click Undo restores all
            ClickCheckBox(selectAll,true);
            Check(win.Chosen.Count==3 && selectAll.IsChecked==true && deletePicked.IsEnabled &&
                (deletePicked.ToolTip as string)=="一键删除已勾选的 3 张截图（可撤回）",
                "SelectAll checks all 3 shots and enables DeletePicked with count-3 tooltip");
            ClickButton(deletePicked);
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==0 && win.List.Items.Count==0 && win.Current==null && win.Output==null && win.Chosen.Count==0,
                "SelectAll + DeletePicked deletes all shots (3->0) cleanly");
            Check(win.Get<W.Controls.Grid>("Editor").Visibility==W.Visibility.Collapsed &&
                win.Get<W.Controls.Grid>("Empty").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.StackPanel>("NoHistory").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("HistoryEmptyText").Text=="暂无截图" &&
                win.Get<W.Controls.TextBlock>("HistoryCount").Text=="0" &&
                !selectAll.IsEnabled && selectAll.IsChecked==false &&
                !deletePicked.IsEnabled && (deletePicked.ToolTip as string)=="请先勾选要删除的截图" &&
                !uncheck.IsEnabled && (uncheck.Content as string)=="已选 0 张" && !win.Button("Send").IsEnabled,
                "all->0 bulk delete resets footer and transitions cleanly to empty welcome state");
            Check(win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("UndoDeleteText").Text=="已删除 3 张" &&
                win.Button("UndoDelete").IsEnabled &&
                win.Button("TrashHistory").Visibility==W.Visibility.Visible &&
                win.Button("TrashHistory").IsEnabled &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.TextBlock>("TrashBadgeText").Text=="3" &&
                store.TrashCount()==3 && win.UndoDepth==1,
                "all->0 bulk delete keeps Undo bar and 历史删除 button and badge accessible");
            CheckFooterLayout(win,1156,754,"empty-wide-260");
            CheckFooterLayout(win,780,522,"empty-compact-214");
            win.AdaptTo(1156);LayoutWindow(win.Win,1156,754);

            ClickButton(win.Button("UndoDelete"));
            LayoutWindow(win.Win,1156,754);
            Check(win.Items.Count==3 && win.Current!=null &&
                win.Get<W.Controls.Grid>("Editor").Visibility==W.Visibility.Visible &&
                win.Get<W.Controls.Grid>("Empty").Visibility==W.Visibility.Collapsed &&
                win.Items[0].Id==third.Id && win.Items[1].Id==second.Id && win.Items[2].Id==first.Id &&
                store.TrashCount()==0 && win.UndoDepth==0 &&
                win.Get<W.Controls.Border>("UndoDeleteBar").Visibility==W.Visibility.Collapsed &&
                win.Get<W.Controls.Border>("TrashBadge").Visibility==W.Visibility.Collapsed &&
                selectAll.IsEnabled && selectAll.IsChecked==false && !deletePicked.IsEnabled,
                "single-click Undo from all->0 welcome state restores all 3 shots in order and reopens editor");
            win.ReleasePhoto();
        }
        static RenderTargetBitmap RenderElement(W.FrameworkElement element,int width,int height)
        {
            for(int pass=0;pass<3;pass++)
            {
                Dispatcher.CurrentDispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                element.InvalidateMeasure();
                element.Measure(new W.Size(width,height));
                element.Arrange(new W.Rect(0,0,width,height));
                element.UpdateLayout();
            }
            var target=new RenderTargetBitmap(width,height,96,96,W.Media.PixelFormats.Pbgra32);
            target.Render(element);
            return target;
        }
        static void SavePinShowcase(string name,bool night,PinWindow primary,PinWindow secondary)
        {
            const int canvasW=960,canvasH=580;
            var root=new W.Controls.Grid{
                Width=canvasW,Height=canvasH,
                Background=UI.Paint(night?"#0D1520":"#E8EFF3"),
                UseLayoutRounding=true
            };
            // Subtle simulated underlying desktop app window so pinned windows clearly float above it
            var appCard=new W.Controls.Border{
                Width=540,Height=360,HorizontalAlignment=W.HorizontalAlignment.Left,VerticalAlignment=W.VerticalAlignment.Top,
                Margin=new W.Thickness(42,36,0,0),CornerRadius=new W.CornerRadius(10),
                Background=UI.Paint(night?"#151F2E":"#FFFFFF"),
                BorderBrush=UI.Paint(night?"#253447":"#CFDCE1"),BorderThickness=new W.Thickness(1)
            };
            var appStack=new W.Controls.StackPanel{Margin=new W.Thickness(18,14,18,14)};
            var appTitle=new W.Controls.TextBlock{
                Text="桌面窗口（底层参考窗口）",FontFamily=UI.Font,FontSize=13,FontWeight=W.FontWeights.SemiBold,
                Foreground=UI.Paint(night?"#8FA5B8":"#5C747E"),Margin=new W.Thickness(0,0,0,12)
            };
            appStack.Children.Add(appTitle);
            for(int i=0;i<7;i++)
            {
                appStack.Children.Add(new W.Controls.Border{
                    Height=12,Width=i%2==0?420:320,HorizontalAlignment=W.HorizontalAlignment.Left,
                    Margin=new W.Thickness(0,0,0,14),CornerRadius=new W.CornerRadius(4),
                    Background=UI.Paint(night?"#1E2C3E":"#EBF1F4")
                });
            }
            appCard.Child=appStack;
            root.Children.Add(appCard);

            var secondRoot=(W.FrameworkElement)secondary.Content;
            int sw=Math.Max(1,(int)Math.Ceiling(secondary.Width));
            int sh=Math.Max(1,(int)Math.Ceiling(secondary.Height));
            var secondBmp=RenderElement(secondRoot,sw,sh);
            var secondImg=new W.Controls.Image{
                Source=secondBmp,Width=sw,Height=sh,
                HorizontalAlignment=W.HorizontalAlignment.Left,VerticalAlignment=W.VerticalAlignment.Top,
                Margin=new W.Thickness(Math.Max(20,canvasW-sw-26),Math.Max(24,canvasH-sh-26),0,0)
            };
            W.Media.RenderOptions.SetBitmapScalingMode(secondImg,W.Media.BitmapScalingMode.HighQuality);
            root.Children.Add(secondImg);

            var firstRoot=(W.FrameworkElement)primary.Content;
            int pw=Math.Max(1,(int)Math.Ceiling(primary.Width));
            int ph=Math.Max(1,(int)Math.Ceiling(primary.Height));
            var firstBmp=RenderElement(firstRoot,pw,ph);
            var firstImg=new W.Controls.Image{
                Source=firstBmp,Width=pw,Height=ph,
                HorizontalAlignment=W.HorizontalAlignment.Left,VerticalAlignment=W.VerticalAlignment.Top,
                Margin=new W.Thickness(64,76,0,0)
            };
            W.Media.RenderOptions.SetBitmapScalingMode(firstImg,W.Media.BitmapScalingMode.HighQuality);
            root.Children.Add(firstImg);

            var composite=RenderElement(root,canvasW,canvasH);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(composite));
            using(var f=File.Create(Path.Combine("out",name+".png"))) png.Save(f);
        }
        static void PinScreens(Shell win)
        {
            var previewPins=new PinManager();
            bool wasNight=UI.Night;
            try
            {
                var firstBmp=win.RenderPinnedBitmap(win.Items[0]);
                var secondBmp=win.RenderPinnedBitmap(win.Items[1]);
                var pin1=previewPins.Pin(firstBmp,win.Items[0].FileLabel,win.Items[0].Id,new W.Point(340,260));
                var pin2=previewPins.Pin(secondBmp,win.Items[1].FileLabel,win.Items[1].Id,new W.Point(640,360));
                double s1=Math.Min(1.0,Math.Min(460.0/Math.Max(1,firstBmp.PixelWidth),300.0/Math.Max(1,firstBmp.PixelHeight)));
                double s2=Math.Min(1.0,Math.Min(360.0/Math.Max(1,secondBmp.PixelWidth),240.0/Math.Max(1,secondBmp.PixelHeight)));
                pin1.SetScale(s1,null,false);
                pin2.SetScale(s2,null,false);
                pin1.SetOverlayVisibleForPreview(true,true);
                pin2.SetOverlayVisibleForPreview(false,false);
                UI.ChangeTheme(true);previewPins.ApplyTheme();
                SavePinShowcase("pin-dark",true,pin1,pin2);
                UI.ChangeTheme(false);previewPins.ApplyTheme();
                SavePinShowcase("pin-light",false,pin1,pin2);
            }
            finally
            {
                previewPins.CloseAll();
                if(UI.Night!=wasNight) UI.ChangeTheme(wasNight);
            }
        }
        static bool HasRedPixel(BitmapSource src)
        {
            if(src==null)return false;
            var converted=src.Format==W.Media.PixelFormats.Pbgra32 || src.Format==W.Media.PixelFormats.Bgra32
                ?src:new FormatConvertedBitmap(src,W.Media.PixelFormats.Bgra32,null,0);
            int w=converted.PixelWidth,h=converted.PixelHeight,stride=w*4;
            var pixels=new byte[stride*h];
            converted.CopyPixels(pixels,stride,0);
            for(int i=0;i<pixels.Length;i+=4)
                if(pixels[i+2]>220 && pixels[i+1]<35 && pixels[i]<35) return true;
            return false;
        }
        static void CheckBottomBarLayout(Shell win,double width,double height,string mode)
        {
            win.AdaptTo(width);LayoutWindow(win.Win,width,height);
            var parent=(W.FrameworkElement)win.Win.Content;
            var nameBox=win.Get<W.Controls.TextBox>("ShotName");
            var delBtn=win.Button("Delete");
            var pinBtn=win.Button("Pin");
            var saveBtn=win.Button("Save");
            var copyBtn=win.Button("Copy");
            Check(pinBtn.Visibility==W.Visibility.Visible && pinBtn.IsEnabled &&
                pinBtn.ActualWidth>=(width<810?42:68) && pinBtn.ActualHeight>=34,
                "bottom bar Pin button visible and sized cleanly in "+mode);
            double nameRight=nameBox.TranslatePoint(new W.Point(nameBox.ActualWidth,0),parent).X;
            double delLeft=delBtn.TranslatePoint(new W.Point(0,0),parent).X;
            double delRight=delBtn.TranslatePoint(new W.Point(delBtn.ActualWidth,0),parent).X;
            double pinLeft=pinBtn.TranslatePoint(new W.Point(0,0),parent).X;
            double pinRight=pinBtn.TranslatePoint(new W.Point(pinBtn.ActualWidth,0),parent).X;
            double saveLeft=saveBtn.TranslatePoint(new W.Point(0,0),parent).X;
            double saveRight=saveBtn.TranslatePoint(new W.Point(saveBtn.ActualWidth,0),parent).X;
            double copyLeft=copyBtn.TranslatePoint(new W.Point(0,0),parent).X;
            double copyRight=copyBtn.TranslatePoint(new W.Point(copyBtn.ActualWidth,0),parent).X;
            Check(nameRight<=delLeft+40.0 && delRight<=pinLeft+0.5 && pinRight<=saveLeft+0.5 &&
                saveRight<=copyLeft+0.5 && copyRight<=width+0.5,
                "bottom bar Delete/Pin/Save/Copy stay strictly ordered and unclipped in "+mode);
        }
        static List<string> MenuHeaders(Menu menu)
        {
            return menu.Popup.Items.OfType<W.Controls.MenuItem>()
                .Select(m=>m.Header as string).Where(s=>!String.IsNullOrEmpty(s)).ToList();
        }
        static void PumpIdle()
        {
            Dispatcher.CurrentDispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
        }
        static void PinIntegrationTests()
        {
            string data=Path.Combine(home,"pin-integration");
            var store=new HistoryStore(data);
            var options=Preferences.Load(data);
            var box=new Outbox(data,store);
            var start=DateTime.Today.AddHours(11).ToUniversalTime();
            Shot shot1,shot2,shot3;
            using(var bmp=Solid(320,200))
            {
                shot3=store.Create(bmp,start);
                shot2=store.Create(bmp,start.AddSeconds(10));
                shot1=store.Create(bmp,start.AddSeconds(20));
                var edited=store.Load(shot1).Next(Samples.Mark(Tool.Box,24,24,140,110,6,"#FF0000"));
                using(var v=Painter.Flatten(bmp,edited)) store.Save(shot1,edited,v);
            }
            var pins=new PinManager();
            var win=new Shell(store,box,options,m=>{},k=>true,()=>{},null,null,pins);
            win.Win.ShowInTaskbar=false;
            win.Win.WindowStartupLocation=W.WindowStartupLocation.Manual;
            win.Win.Left=80;win.Win.Top=80;
            try
            {
                new WindowInteropHelper(win.Win).EnsureHandle();
                // 1. Wide & compact layout non-overlap check on bottom bar with new Pin button
                CheckBottomBarLayout(win,1156,754,"pin-wide-1156");
                CheckBottomBarLayout(win,1080,690,"pin-light-1080");
                CheckBottomBarLayout(win,844,522,"pin-compact-844");
                CheckBottomBarLayout(win,780,522,"pin-narrow-780");
                win.AdaptTo(1156);LayoutWindow(win.Win,1156,754);

                // 2. Bottom bar Pin button pins current edited screenshot (annotations + flushed typing included, zero disk lock)
                win.ChooseTool(Tool.Text);win.StartTyping(new Point(40,120));
                var textBox=win.Get<W.Controls.Grid>("Surface").Children.OfType<W.Controls.Canvas>()
                    .SelectMany(c=>c.Children.OfType<W.Controls.TextBox>()).Single();
                textBox.Text="置顶测试";
                ClickButton(win.Button("Pin"));
                PumpIdle();
                Check(pins.Count==1,"clicking bottom bar Pin button creates one floating pin window");
                var firstPin=pins.Pins[0];
                Check(firstPin.SourceImage!=null && firstPin.SourceImage.IsFrozen && HasRedPixel(firstPin.SourceImage),
                    "pinned image is frozen in memory and contains edited annotations");
                Check(store.Load(win.Current).Steps.Any(st=>st.Kind==Tool.Text && st.Text=="置顶测试"),
                    "pinning current image flushes in-progress text annotation");
                // Deleting the source shot while pinned must NOT hit any file lock
                var pinnedShot=win.Items[0];
                win.DeleteShots(new[]{pinnedShot});
                Check(win.Items.Count==2 && pins.Count==1 && !firstPin.IsClosed,
                    "deleting source shot succeeds with zero disk lock while pin remains open");
                win.UndoLastDelete();
                LayoutWindow(win.Win,1156,754);
                Check(win.Items.Count==3,"undo restores shot after pin non-lock check");
                pins.CloseAll();
                Check(pins.Count==0,"CloseAll clears baseline pin before drag tests");

                // 3. History card exclusion check (CheckBox & DeleteItem must NOT start pin drag)
                var row0=win.List.ItemContainerGenerator.ContainerFromItem(win.Items[0]) as W.Controls.ListBoxItem;
                row0.ApplyTemplate();row0.UpdateLayout();
                var cb0=FindChild<W.Controls.CheckBox>(row0);
                var del0=FindChild<W.Controls.Button>(row0,"DeleteItem");
                cb0.RaiseEvent(new W.Input.MouseButtonEventArgs(W.Input.Mouse.PrimaryDevice,0,W.Input.MouseButton.Left){
                    RoutedEvent=W.UIElement.PreviewMouseLeftButtonDownEvent,Source=cb0});
                win.UpdatePinDrag(new W.Point(100,100),new W.Point(500,300),true);
                Check(!win.IsPinDragActive,"pressing CheckBox inside history card never starts pin drag");
                del0.RaiseEvent(new W.Input.MouseButtonEventArgs(W.Input.Mouse.PrimaryDevice,0,W.Input.MouseButton.Left){
                    RoutedEvent=W.UIElement.PreviewMouseLeftButtonDownEvent,Source=del0});
                win.UpdatePinDrag(new W.Point(100,100),new W.Point(500,300),true);
                Check(!win.IsPinDragActive,"pressing DeleteItem button inside history card never starts pin drag");

                // 4. Single history card drag-out simulation (inside cancels cleanly; outside pins at drop coords)
                win.BeginHistoryCardPress(win.Items[1],new W.Point(80,220));
                win.UpdatePinDrag(new W.Point(83,222),new W.Point(163,302),false);
                Check(!win.IsPinDragActive,"movement under drag threshold keeps normal click untouched");
                win.UpdatePinDrag(new W.Point(96,232),new W.Point(176,312),false);
                Check(win.IsPinDragActive && win.PinDragGhostBadge=="拖出窗口外桌面置顶",
                    "dragging single card past threshold inside window shows drag-out ghost prompt");
                win.UpdatePinDrag(new W.Point(96,232),new W.Point(620,340),true);
                Check(win.PinDragGhostBadge=="松开即可桌面置顶",
                    "dragging single card outside window updates ghost badge to release-to-pin");
                var canceled=win.CompletePinDrag(new W.Point(200,260),false);
                Check(canceled.Count==0 && pins.Count==0 && !win.IsPinDragActive,
                    "releasing drag back inside main window cancels cleanly with zero pins");

                var dropSingle=new W.Point(560,340);
                win.BeginHistoryCardPress(win.Items[1],new W.Point(80,220));
                win.UpdatePinDrag(new W.Point(100,240),dropSingle,true);
                var singlePinned=win.CompletePinDrag(dropSingle,true);
                PumpIdle();
                Check(singlePinned.Count==1 && pins.Count==1,"releasing single history card outside window creates one pin");
                double pinCenterX=singlePinned[0].Left+singlePinned[0].Width/2.0;
                double pinCenterY=singlePinned[0].Top+singlePinned[0].Height/2.0;
                Check(Math.Abs(pinCenterX-dropSingle.X)<80 && Math.Abs(pinCenterY-dropSingle.Y)<80,
                    "dropped single pin opens near cursor release position");

                // 5. Multi-checked batch drag-out simulation (2+ checked items drag together; unchecked item drags solo)
                win.ClearChosen();
                win.Items[0].Chosen=true;
                win.Items[1].Chosen=true;
                Check(win.Chosen.Count==2,"two history cards checked for multi-pin drag");
                win.BeginHistoryCardPress(win.Items[0],new W.Point(80,180));
                win.UpdatePinDrag(new W.Point(100,200),new W.Point(180,280),false);
                Check(win.IsPinDragActive && win.PinDragGhostBadge=="拖出窗口外置顶 2 张",
                    "dragging checked card inside window shows batch count prompt");
                var dropBatch=new W.Point(680,360);
                win.UpdatePinDrag(new W.Point(100,200),dropBatch,true);
                Check(win.PinDragGhostBadge=="松开即可置顶 2 张",
                    "dragging checked card outside window shows 松开即可置顶 2 张");
                var batchPinned=win.CompletePinDrag(dropBatch,true);
                PumpIdle();
                Check(batchPinned.Count==2 && pins.Count==3,
                    "releasing multi-checked drag outside window creates all checked pins simultaneously");
                Check(Math.Abs(batchPinned[0].Left-batchPinned[1].Left)>5 || Math.Abs(batchPinned[0].Top-batchPinned[1].Top)>5,
                    "multi-pinned windows cascade to distinct positions");

                // Dragging an UNCHECKED card while 2 others are checked drags ONLY that 1 card
                win.BeginHistoryCardPress(win.Items[2],new W.Point(80,300));
                win.UpdatePinDrag(new W.Point(100,320),new W.Point(480,320),true);
                Check(win.IsPinDragActive && win.PinDragGhostBadge=="松开即可桌面置顶",
                    "dragging an unchecked card while others are checked drags only that single card");
                win.CancelPinDrag();

                // 6. Editor canvas Pan drag-out vs Arrow drawing tool safety
                win.ChooseTool(Tool.Arrow);
                win.BeginCanvasPanPress(new W.Point(420,300));
                win.UpdatePinDrag(new W.Point(460,340),new W.Point(1400,400),true);
                Check(!win.IsPinDragActive,"editor canvas in Arrow tool never triggers pin drag");
                win.ChooseTool(Tool.Pan);
                win.BeginCanvasPanPress(new W.Point(420,300));
                win.UpdatePinDrag(new W.Point(460,340),new W.Point(540,380),false);
                Check(!win.IsPinDragActive,"editor canvas in Pan mode keeps normal panning inside main window");
                var dropCanvas=new W.Point(740,420);
                win.UpdatePinDrag(new W.Point(460,340),dropCanvas,true);
                Check(win.IsPinDragActive && win.PinDragGhostBadge=="松开即可桌面置顶",
                    "editor canvas in Pan mode transitions to PinDragGhost once dragged outside window");
                var canvasPinned=win.CompletePinDrag(dropCanvas,true);
                Check(canvasPinned.Count==1 && pins.Count==4,"releasing Pan canvas drag outside window pins current image");
                win.ChooseTool(Tool.Arrow);

                // 7. Pin button drag-out also drops at cursor without double-pinning, resists child LostMouseCapture bubbling,
                // cancels on Win LostMouseCapture, and leaves subsequent Pin button clicks working cleanly
                var dropBtn=new W.Point(520,420);
                win.BeginPinButtonPress(new W.Point(800,720));
                win.UpdatePinDrag(new W.Point(820,735),dropBtn,true);
                Check(win.IsPinDragActive && win.PinDragGhostBadge=="松开即可桌面置顶",
                    "dragging Pin button past threshold starts PinDragGhost");
                // Bubbled LostMouseCapture from child Pin button or ListBoxItem must NOT cancel active drag
                var childLost=new W.Input.MouseEventArgs(W.Input.Mouse.PrimaryDevice,0){
                    RoutedEvent=W.UIElement.LostMouseCaptureEvent,Source=win.Button("Pin")};
                win.Button("Pin").RaiseEvent(childLost);
                Check(win.IsPinDragActive,"child Pin button LostMouseCapture bubbling does not cancel active pin drag");
                var rowLost=new W.Input.MouseEventArgs(W.Input.Mouse.PrimaryDevice,0){
                    RoutedEvent=W.UIElement.LostMouseCaptureEvent,Source=row0};
                row0.RaiseEvent(rowLost);
                Check(win.IsPinDragActive,"child history row LostMouseCapture bubbling does not cancel active pin drag");
                var btnPinned=win.CompletePinDrag(dropBtn,true);
                Check(btnPinned.Count==1 && pins.Count==5,"releasing Pin button drag outside pins current image");
                // Immediate next Click on Pin button must NOT be swallowed by stale suppressPinClick
                ClickButton(win.Button("Pin"));
                PumpIdle();
                Check(pins.Count==6,"subsequent Pin button click works immediately after a Pin button drag");
                pins.Pins[pins.Count-1].ClosePin();
                PumpIdle();
                Check(pins.Count==5,"cleaned up extra pin after post-drag click regression check");
                // Win itself losing mouse capture MUST cancel an active pin drag and still leave next Pin click working
                win.BeginPinButtonPress(new W.Point(800,720));
                win.UpdatePinDrag(new W.Point(820,735),dropBtn,true);
                Check(win.IsPinDragActive,"active drag armed before Win LostMouseCapture test");
                var winLost=new W.Input.MouseEventArgs(W.Input.Mouse.PrimaryDevice,0){
                    RoutedEvent=W.UIElement.LostMouseCaptureEvent,Source=win.Win};
                win.Win.RaiseEvent(winLost);
                Check(!win.IsPinDragActive,"Win LostMouseCapture itself cancels active pin drag cleanly");
                ClickButton(win.Button("Pin"));
                PumpIdle();
                Check(pins.Count==6,"Pin button click works immediately after drag canceled via LostMouseCapture");
                pins.Pins[pins.Count-1].ClosePin();
                PumpIdle();
                Check(pins.Count==5,"restored baseline 5 pins after LostMouseCapture regression checks");

                // 8. Context menus, Manage (...) menu, and Tray menu counts + individual close vs CloseAll
                var listHeaders=MenuHeaders(win.BuildListMenu(win.Items[0]));
                Check(listHeaders.Contains("置顶到桌面") && listHeaders.Contains("置顶所选 (2)"),
                    "history right-click menu exposes 置顶到桌面 and 置顶所选 (N)");
                var manageHeaders=MenuHeaders(win.BuildManageMenu());
                Check(manageHeaders.Contains("置顶所选 (2)") && manageHeaders.Contains("关闭所有置顶 (5)"),
                    "manage menu exposes 置顶所选 (N) and 关闭所有置顶 (N)");
                using(var trayItem=new Forms.ToolStripMenuItem())
                using(var traySep=new Forms.ToolStripSeparator())
                {
                    DesktopApp.SyncPinTrayMenu(trayItem,traySep,pins);
                    Check(trayItem.Available && traySep.Available && trayItem.Text=="关闭所有置顶 (5)",
                        "tray menu shows 关闭所有置顶 (N) when pins are active");
                    pins.Pins[0].ClosePin();
                    PumpIdle();
                    DesktopApp.SyncPinTrayMenu(trayItem,traySep,pins);
                    Check(pins.Count==4 && trayItem.Available && trayItem.Text=="关闭所有置顶 (4)" &&
                        MenuHeaders(win.BuildManageMenu()).Contains("关闭所有置顶 (4)"),
                        "closing an individual pin decrements counts across tray and manage menus");

                    // 9. Hiding & minimizing main Shell window keeps pinned windows visible & topmost
                    win.Win.Show();
                    PumpIdle();
                    var survivor=pins.Pins[0];
                    win.Win.WindowState=W.WindowState.Minimized;
                    PumpIdle();
                    Check(survivor.IsVisible && !survivor.IsClosed && survivor.Owner==null && !survivor.ShowInTaskbar &&
                        survivor.IsTopmostExStyle() && survivor.IsToolWindowExStyle(),
                        "minimizing main Shell window keeps unowned pinned windows visible and topmost");
                    win.Win.WindowState=W.WindowState.Normal;
                    win.HideToTray();
                    PumpIdle();
                    Check(!win.Win.IsVisible && survivor.IsVisible && !survivor.IsClosed && survivor.IsTopmostExStyle(),
                        "hiding main Shell window to tray keeps pinned windows visible and topmost");

                    // 10. Auto-hide pinned windows during capture and exact geometry/scale/topmost restore on completion & cancel/error
                    survivor.MoveBy(25,-15);
                    survivor.SetScale(0.75,null,false);
                    PumpIdle();
                    double savedLeft=survivor.Left,savedTop=survivor.Top,savedW=survivor.Width,savedH=survivor.Height,savedScale=survivor.CurrentScale;
                    int savedCount=pins.Count;
                    bool hiddenDuringCapture=false;
                    int countDuringCapture=0;
                    DesktopCapture.WithPinsHiddenForCapture(pins,()=>{
                        hiddenDuringCapture=pins.HiddenForCapture && !survivor.IsVisible && !survivor.IsClosed;
                        countDuringCapture=pins.Count;
                        return true;
                    });
                    PumpIdle();
                    Check(hiddenDuringCapture && countDuringCapture==savedCount,
                        "capture auto-hides all pinned windows before screen grab without altering PinManager.Count");
                    Check(!pins.HiddenForCapture && survivor.IsVisible && !survivor.IsClosed && survivor.IsTopmostExStyle() &&
                        Math.Abs(survivor.Left-savedLeft)<0.5 && Math.Abs(survivor.Top-savedTop)<0.5 &&
                        Math.Abs(survivor.Width-savedW)<0.5 && Math.Abs(survivor.Height-savedH)<0.5 &&
                        Math.Abs(survivor.CurrentScale-savedScale)<0.001,
                        "capture completion restores pinned windows with exact geometry, scale, and WS_EX_TOPMOST");

                    bool threw=false;
                    try
                    {
                        DesktopCapture.WithPinsHiddenForCapture<bool>(pins,()=>{throw new InvalidOperationException("simulated cancel/error");});
                    }
                    catch(InvalidOperationException){threw=true;}
                    PumpIdle();
                    Check(threw && !pins.HiddenForCapture && survivor.IsVisible && survivor.IsTopmostExStyle() &&
                        Math.Abs(survivor.Left-savedLeft)<0.5 && Math.Abs(survivor.Top-savedTop)<0.5 &&
                        Math.Abs(survivor.Width-savedW)<0.5 && Math.Abs(survivor.Height-savedH)<0.5,
                        "capture cancel/error restores pinned windows via finally with exact geometry and topmost");

                    // Theme toggle propagates to active pins cleanly
                    win.SwitchTheme();
                    win.SwitchTheme();
                    Check(survivor.IsVisible && survivor.IsTopmostExStyle(),"theme toggle refreshes active pins cleanly");

                    // CloseAll updates menus cleanly
                    pins.CloseAll();
                    PumpIdle();
                    DesktopApp.SyncPinTrayMenu(trayItem,traySep,pins);
                    Check(pins.Count==0 && !trayItem.Available && !traySep.Available &&
                        !MenuHeaders(win.BuildManageMenu()).Any(h=>h.StartsWith("关闭所有置顶")),
                        "CloseAll removes 关闭所有置顶 from tray and manage menus");
                }
            }
            finally
            {
                pins.CloseAll();
                PinManager.Shared.CloseAll();
                win.ReleasePhoto();
                win.Quitting=true;
                if(win.Win.IsLoaded || win.Win.IsVisible) win.Win.Close();
            }
        }
        static void SaveInlineEditorShowcase(string name,bool night,InlineEditorWindow editor)
        {
            var editorRoot=(W.FrameworkElement)editor.Content;
            int ew=Math.Max(1,(int)Math.Ceiling(editor.Width));
            int eh=Math.Max(1,(int)Math.Ceiling(editor.Height));
            var editorBmp=RenderElement(editorRoot,ew,eh);

            int canvasW=Math.Max(820,ew+110);
            int canvasH=Math.Max(568,eh+120);
            var root=new W.Controls.Grid{
                Width=canvasW,Height=canvasH,
                Background=UI.Paint(night?"#0C141E":"#E7EEF2"),
                UseLayoutRounding=true
            };
            var bgCard=new W.Controls.Border{
                Width=canvasW-96,Height=canvasH-76,
                HorizontalAlignment=W.HorizontalAlignment.Left,VerticalAlignment=W.VerticalAlignment.Top,
                Margin=new W.Thickness(48,32,0,0),CornerRadius=new W.CornerRadius(10),
                Background=UI.Paint(night?"#131D2B":"#FFFFFF"),
                BorderBrush=UI.Paint(night?"#233346":"#CFDCE1"),BorderThickness=new W.Thickness(1)
            };
            var bgStack=new W.Controls.StackPanel{Margin=new W.Thickness(20,14,20,16)};
            bgStack.Children.Add(new W.Controls.TextBlock{
                Text="桌面工作区（中键框选就地浮窗编辑 · 工具栏位于图片下方）",
                FontFamily=UI.Font,FontSize=12.5,FontWeight=W.FontWeights.SemiBold,
                Foreground=UI.Paint(night?"#7C93A8":"#5D757F"),Margin=new W.Thickness(0,0,0,14)
            });
            for(int i=0;i<6;i++)
            {
                bgStack.Children.Add(new W.Controls.Border{
                    Height=11,Width=i%2==0?canvasW-220:canvasW-320,
                    HorizontalAlignment=W.HorizontalAlignment.Left,
                    Margin=new W.Thickness(0,0,0,16),CornerRadius=new W.CornerRadius(4),
                    Background=UI.Paint(night?"#1B293B":"#ECF2F5")
                });
            }
            bgCard.Child=bgStack;
            root.Children.Add(bgCard);

            var editorImg=new W.Controls.Image{
                Source=editorBmp,Width=ew,Height=eh,
                HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,
                Margin=new W.Thickness(0,68,0,0)
            };
            W.Media.RenderOptions.SetBitmapScalingMode(editorImg,W.Media.BitmapScalingMode.HighQuality);
            root.Children.Add(editorImg);

            var composite=RenderElement(root,canvasW,canvasH);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(composite));
            using(var f=File.Create(Path.Combine("out",name+".png"))) png.Save(f);
        }
        static void InlineEditorScreens(Preferences options)
        {
            string data=Path.Combine(home,"visual-inline");
            var store=new HistoryStore(data);
            var batch=new ClipBatch{SuppressToast=true,StagingDirectory=Path.Combine(data,"ClipStaging")};
            var pins=new PinManager();
            bool wasNight=UI.Night;
            InlineEditorWindow editor=null;
            try
            {
                Shot sample;
                using(var doc=Samples.Document())
                using(var crop=Pixels.Crop(doc,new Rectangle(24,96,520,280)))
                    sample=store.Create(crop);
                UI.ChangeTheme(true);
                editor=new InlineEditorWindow(store,sample,new W.Rect(140,90,520,280),batch,pins);
                editor.AddEditForTest(Samples.Mark(Tool.Box,32,88,330,152,4,"#FF4259"));
                editor.AddEditForTest(Samples.Mark(Tool.Arrow,438,52,338,104,4,"#FF4259"));
                editor.SelectTool(Tool.Arrow);
                SaveInlineEditorShowcase("inline-editor-dark",true,editor);
                UI.ChangeTheme(false);
                editor.ApplyTheme();
                SaveInlineEditorShowcase("inline-editor-light",false,editor);
            }
            finally
            {
                if(editor!=null && !editor.IsClosed) editor.CancelEdit();
                pins.CloseAll();
                batch.CloseToast();
                if(UI.Night!=wasNight) UI.ChangeTheme(wasNight);
            }
        }
        sealed class FlowTestPicker : RegionPicker
        {
            public FlowTestPicker(Bitmap sample,Rectangle desktop,PickMode mode=PickMode.Smart):base(sample,desktop,mode){}
            public void LeftDrag(Point a,Point b)
            {
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,a.X,a.Y,0));
                OnMouseMove(new Forms.MouseEventArgs(Forms.MouseButtons.Left,0,b.X,b.Y,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,b.X,b.Y,0));
            }
            public void RightDrag(Point a,Point b)
            {
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Right,1,a.X,a.Y,0));
                OnMouseMove(new Forms.MouseEventArgs(Forms.MouseButtons.Right,0,b.X,b.Y,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Right,1,b.X,b.Y,0));
            }
            public void RightClick(Point p)
            {
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Right,1,p.X,p.Y,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Right,1,p.X,p.Y,0));
            }
            public void MiddleDrag(Point a,Point b)
            {
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Middle,1,a.X,a.Y,0));
                OnMouseMove(new Forms.MouseEventArgs(Forms.MouseButtons.Middle,0,b.X,b.Y,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Middle,1,b.X,b.Y,0));
            }
            public void MiddleClick(Point p)
            {
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Middle,1,p.X,p.Y,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Middle,1,p.X,p.Y,0));
            }
            public void PressEscape()
            {
                OnKeyDown(new Forms.KeyEventArgs(Forms.Keys.Escape));
            }
            public void ClickDone()
            {
                var r=DoneButton;
                Check(!r.IsEmpty,"Done button visible when pins are queued");
                int cx=r.Left+r.Width/2,cy=r.Top+r.Height/2;
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,cx,cy,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,cx,cy,0));
            }
            public void ClickCancel()
            {
                var r=CancelActionButton;
                int cx=r.Left+r.Width/2,cy=r.Top+r.Height/2;
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,cx,cy,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,cx,cy,0));
            }
            public void ClickTextMode()
            {
                var r=TextButton;
                int cx=r.Left+r.Width/2,cy=r.Top+r.Height/2;
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,cx,cy,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,cx,cy,0));
            }
            public void PaintToBitmap()
            {
                using(var bmp=new Bitmap(Math.Max(1,Width),Math.Max(1,Height)))
                using(var g=Graphics.FromImage(bmp))
                    OnPaint(new Forms.PaintEventArgs(g,ClientRectangle));
            }
        }
        static void CaptureFlowIntegrationTests()
        {
            string data=Path.Combine(home,"capture-flow");
            var store=new HistoryStore(data);
            var options=Preferences.Load(data);
            var box=new Outbox(data,store);
            var pins=new PinManager();
            var batch=new ClipBatch{SuppressToast=true,StagingDirectory=Path.Combine(data,"ClipStaging")};

            DateTime clockNow=new DateTime(2026,12,29,10,0,0,DateTimeKind.Utc);
            uint clipSeq=500u;
            int singleCopies=0,multiCopies=0;
            string[] lastMulti=null;
            bool lastSingleRed=false;
            batch.Clock=delegate{return clockNow;};
            batch.SequenceReader=delegate{return clipSeq;};
            batch.CopySingle=delegate(Bitmap bmp){
                singleCopies++;
                lastSingleRed=false;
                for(int y=0;y<bmp.Height && !lastSingleRed;y+=2)
                    for(int x=0;x<bmp.Width;x+=2)
                        if(Red(bmp,x,y)){lastSingleRed=true;break;}
                clipSeq++;
            };
            batch.CopyMulti=delegate(string[] paths){
                multiCopies++;
                lastMulti=(string[])paths.Clone();
                clipSeq++;
            };

            var shell=new Shell(store,box,options,m=>{},k=>true,()=>{},null,null,pins);
            shell.Win.ShowInTaskbar=false;
            try
            {
                new WindowInteropHelper(shell.Win).EnsureHandle();
                Check(!shell.Win.IsVisible,"Shell starts hidden for silent capture flow tests");

                // -------------------------------------------------------------------------
                // 1. 3-Mouse-Button RegionPicker overlay gestures & negative-origin mapping
                // -------------------------------------------------------------------------
                using(var canvas=new Bitmap(1024,600,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    using(var g=Graphics.FromImage(canvas))
                    {
                        g.Clear(Color.FromArgb(242,246,248));
                        using(var doc=Samples.TestWords()) g.DrawImageUnscaled(doc,80,140);
                    }
                    var desktopRect=new Rectangle(0,0,1024,600);

                    // 1a. Hint bar mentions all 3 buttons without breaking Text mode pill
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        Check(p.CurrentHintText.Contains("左键") && p.CurrentHintText.Contains("右键") && p.CurrentHintText.Contains("中键"),
                            "3-button capture overlay toolbar explains left/right/middle mouse actions");
                        p.PaintToBitmap();
                        p.ClickTextMode();
                        p.LeftDrag(new Point(85,145),new Point(420,240));
                        Check(p.DialogResult==Forms.DialogResult.OK && p.Recognize && p.Action==CaptureAction.TextOcr,
                            "Text mode pill remains functional with 3-button overlay");
                    }

                    // 1b. Left-drag normal region -> CopySilent
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.LeftDrag(new Point(100,260),new Point(360,420));
                        Check(p.DialogResult==Forms.DialogResult.OK && p.Action==CaptureAction.CopySilent &&
                            !p.Recognize && p.Chosen==new Rectangle(100,260,260,160) && p.PinnedRegions.Count==0,
                            "left-drag region completes with CaptureAction.CopySilent");
                    }

                    // 1c. Left-drag horizontal text swipe -> TextOcr
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.LeftDrag(new Point(230,164),new Point(317,164));
                        Check(p.DialogResult==Forms.DialogResult.OK && p.Recognize && p.Action==CaptureAction.TextOcr,
                            "left horizontal swipe still triggers OCR recognition cleanly");
                    }

                    // 1d. Right-click without drag (<4px) when 0 pins queued -> cancels
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.RightClick(new Point(400,300));
                        Check(p.DialogResult==Forms.DialogResult.Cancel && p.PinnedRegions.Count==0 && p.Chosen.IsEmpty,
                            "right-click without drag and 0 queued pins cancels capture overlay");
                    }

                    // 1e. Continuous right-drag queues multiple regions, stays open, updates hint, and exits via Esc / right-click / Done / Cancel
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.RightDrag(new Point(60,120),new Point(260,260));
                        Check(p.DialogResult==Forms.DialogResult.None && p.PinnedRegions.Count==1 &&
                            p.CurrentHintText.Contains("已置顶 1 张"),
                            "first right-drag queues pin #1, updates top hint, and stays in capture overlay");
                        p.RightDrag(new Point(320,140),new Point(540,300));
                        p.RightDrag(new Point(600,200),new Point(820,380));
                        p.PaintToBitmap();
                        Check(p.DialogResult==Forms.DialogResult.None && p.PinnedRegions.Count==3 &&
                            p.CurrentHintText.Contains("已置顶 3 张"),
                            "subsequent right-drags continuously queue pins #2 and #3 in same session");
                        p.PressEscape();
                        Check(p.DialogResult==Forms.DialogResult.OK && p.PinnedRegions.Count==3 && p.Chosen.IsEmpty,
                            "pressing Esc after right-drag pins finishes and returns all 3 queued pins");
                    }
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.RightDrag(new Point(80,150),new Point(280,290));
                        p.RightDrag(new Point(340,150),new Point(540,290));
                        p.RightClick(new Point(620,320));
                        Check(p.DialogResult==Forms.DialogResult.OK && p.PinnedRegions.Count==2 && p.Chosen.IsEmpty,
                            "right-click without drag after queueing pins finishes and returns all queued pins");
                    }
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.RightDrag(new Point(90,150),new Point(270,280));
                        p.ClickDone();
                        Check(p.DialogResult==Forms.DialogResult.OK && p.PinnedRegions.Count==1 && p.Chosen.IsEmpty,
                            "clicking Done button on floating bar finishes and returns queued right-drag pins");
                    }
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.RightDrag(new Point(90,150),new Point(270,280));
                        p.ClickCancel();
                        Check(p.DialogResult==Forms.DialogResult.Cancel && p.PinnedRegions.Count==0,
                            "clicking Cancel button discards queued pins and exits with Cancel");
                    }

                    // 1f. Middle-drag -> InlineEdit; tiny middle-click stays in overlay; mixed right-drag + middle/left returns both
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.MiddleClick(new Point(300,300));
                        Check(p.DialogResult==Forms.DialogResult.None,"tiny middle-click (<4px) does not finish capture");
                        p.MiddleDrag(new Point(140,180),new Point(480,380));
                        Check(p.DialogResult==Forms.DialogResult.OK && p.Action==CaptureAction.InlineEdit &&
                            !p.Recognize && p.Chosen==new Rectangle(140,180,340,200),
                            "middle-drag (>=4px) completes with CaptureAction.InlineEdit and exact bounds");
                    }
                    using(var p=new FlowTestPicker(canvas,desktopRect))
                    {
                        p.RightDrag(new Point(60,120),new Point(240,240));
                        p.LeftDrag(new Point(300,260),new Point(520,420));
                        Check(p.DialogResult==Forms.DialogResult.OK && p.PinnedRegions.Count==1 &&
                            p.Action==CaptureAction.CopySilent && p.Chosen==new Rectangle(300,260,220,160),
                            "mixed right-drag pin + left-drag returns both queued pins and final silent capture");
                    }
                    using(var p=new FlowTestPicker(canvas,new Rectangle(-1920,-100,1024,600)))
                    {
                        p.RightDrag(new Point(50,120),new Point(250,260));
                        p.MiddleDrag(new Point(320,160),new Point(560,340));
                        using(var built=DesktopCapture.BuildResult(canvas,new Rectangle(-1920,-100,1024,600),p))
                        {
                            Check(built!=null && built.PinnedCaptures.Count==1 && built.Image!=null &&
                                built.Action==CaptureAction.InlineEdit &&
                                built.PinnedCaptures[0].ScreenBoundsPx==new Rectangle(-1870,20,200,140) &&
                                built.ScreenBoundsPx==new Rectangle(-1600,60,240,180),
                                "DesktopCapture.BuildResult preserves exact negative-origin screen bounds for queued pins and middle-drag edit");
                        }
                    }
                }

                // -------------------------------------------------------------------------
                // 2. Left-drag Silent Capture orchestration (single + 60s multi-shot + tray)
                // -------------------------------------------------------------------------
                using(var res1=new CaptureResult{
                    Action=CaptureAction.CopySilent,
                    Image=Solid(300,180),
                    ScreenBoundsPx=new Rectangle(120,100,300,180)
                })
                {
                    var out1=DesktopApp.ApplyCaptureResult(res1,store,options,batch,pins,shell);
                    Check(out1.SavedShots.Count==1 && out1.PrimaryShot!=null && store.Entries().Count()==1,
                        "silent capture saves shot into HistoryStore");
                    Check(!shell.Win.IsVisible && shell.Items.Count==1 && shell.Items[0].Id==out1.PrimaryShot.Id,
                        "silent capture syncs hidden Shell list silently without showing main window");
                    Check(batch.Count==1 && singleCopies==1 && multiCopies==0,
                        "first silent capture copies single image via ClipBatch");
                }

                clockNow=clockNow.AddSeconds(12);
                using(var res2=new CaptureResult{
                    Action=CaptureAction.CopySilent,
                    Image=Solid(280,170),
                    ScreenBoundsPx=new Rectangle(180,140,280,170)
                })
                {
                    var out2=DesktopApp.ApplyCaptureResult(res2,store,options,batch,pins,shell);
                    Check(!shell.Win.IsVisible && shell.Items.Count==2 && shell.Items[0].Id==out2.PrimaryShot.Id,
                        "second silent capture updates hidden Shell without showing main window");
                    Check(batch.Count==2 && multiCopies==1 && lastMulti!=null && lastMulti.Length==2 && lastMulti.All(File.Exists),
                        "consecutive silent capture within 60s accumulates into 2-file FileDrop batch");
                }

                using(var clipMenu=new Forms.ToolStripMenuItem())
                {
                    DesktopApp.SyncClipTrayMenu(clipMenu,batch);
                    Check(clipMenu.Available && clipMenu.Text=="重置连截剪贴板 (2 张)",
                        "tray menu shows 重置连截剪贴板 (2 张) when ClipBatch has multiple shots");
                    batch.Reset();
                    DesktopApp.SyncClipTrayMenu(clipMenu,batch);
                    Check(!clipMenu.Available,"tray menu hides 重置连截剪贴板 once ClipBatch resets");
                }

                // -------------------------------------------------------------------------
                // 3. Continuous Right-Drag Pin orchestration + pre-existing pin hide/restore
                // -------------------------------------------------------------------------
                double dpi=PinNative.SystemDpiScale();
                W.Rect work=W.SystemParameters.WorkArea;
                var existingPin=pins.Pin(Pixels.Source(Solid(180,120)),"existing","pre-pin",
                    new W.Point(work.Left+160,work.Top+160));
                PumpIdle();
                double oldLeft=existingPin.Left,oldTop=existingPin.Top;

                // Simulate capture hiding existing pin, capturing 3 right-drag regions, restoring existing pin, then applying result
                CaptureResult multiPinResult=null;
                bool hidDuringGrab=false;
                int pxBaseX=(int)Math.Round((work.Left+120)*dpi);
                int pxBaseY=(int)Math.Round((work.Top+120)*dpi);
                multiPinResult=DesktopCapture.WithPinsHiddenForCapture(pins,()=>{
                    hidDuringGrab=pins.HiddenForCapture && !existingPin.IsVisible;
                    var r=new CaptureResult();
                    r.PinnedCaptures.Add(new PinnedCapture(Solid(200,130),new Rectangle(pxBaseX,pxBaseY,200,130)));
                    r.PinnedCaptures.Add(new PinnedCapture(Solid(210,140),new Rectangle(pxBaseX+260,pxBaseY+40,210,140)));
                    r.PinnedCaptures.Add(new PinnedCapture(Solid(190,120),new Rectangle(pxBaseX+520,pxBaseY+90,190,120)));
                    return r;
                });
                PumpIdle();
                Check(hidDuringGrab && !pins.HiddenForCapture && existingPin.IsVisible &&
                    Math.Abs(existingPin.Left-oldLeft)<0.5 && Math.Abs(existingPin.Top-oldTop)<0.5,
                    "continuous right-drag capture hides pre-existing pin during screen grab and restores exact geometry");

                batch.Reset();
                int multiBeforePins=multiCopies;
                using(multiPinResult)
                {
                    var pinOutcome=DesktopApp.ApplyCaptureResult(multiPinResult,store,options,batch,pins,shell);
                    PumpIdle();
                    Check(!shell.Win.IsVisible,"continuous right-drag pin does NOT show hidden Shell window");
                    Check(pinOutcome.SavedShots.Count==3 && pinOutcome.CreatedPins.Count==3 && pins.Count==4,
                        "continuous right-drag pins all 3 regions and saves all 3 to HistoryStore alongside existing pin");
                    Check(batch.Count==3 && multiCopies==multiBeforePins+2 && lastMulti!=null && lastMulti.Length==3,
                        "continuous right-drag records all 3 pinned captures into ClipBatch multi-image clipboard");
                    // Verify each created pin lands near its exact captured screen center
                    bool positionsAccurate=true;
                    for(int i=0;i<3;i++)
                    {
                        var expectedCenter=DesktopCapture.ScreenCenterPxToDip(multiPinResult.PinnedCaptures[i].ScreenBoundsPx);
                        var created=pinOutcome.CreatedPins[i];
                        double actualX=created.Left+created.Width*0.5;
                        double actualY=created.Top+created.Height*0.5;
                        if(!created.IsVisible || !created.IsTopmostExStyle() ||
                            Math.Abs(actualX-expectedCenter.X)>40.0 || Math.Abs(actualY-expectedCenter.Y)>40.0)
                        {
                            positionsAccurate=false;
                            break;
                        }
                    }
                    Check(positionsAccurate,"all 3 continuous right-drag pins open topmost at their exact selected screen positions");
                }
                pins.CloseAll();
                PumpIdle();

                // -------------------------------------------------------------------------
                // 4. Middle-Drag InlineEditor orchestration (exact region, hidden Shell, edit + 完成)
                // -------------------------------------------------------------------------
                batch.Reset();
                int singleBeforeInline=singleCopies;
                int midX=(int)Math.Round((work.Left+160)*dpi);
                int midY=(int)Math.Round((work.Top+110)*dpi);
                int midW=(int)Math.Round(380*dpi);
                int midH=(int)Math.Round(220*dpi);
                using(var midRes=new CaptureResult{
                    Action=CaptureAction.InlineEdit,
                    Image=Solid(Math.Max(100,midW),Math.Max(80,midH)),
                    ScreenBoundsPx=new Rectangle(midX,midY,Math.Max(100,midW),Math.Max(80,midH))
                })
                {
                    var midOut=DesktopApp.ApplyCaptureResult(midRes,store,options,batch,pins,shell);
                    PumpIdle();
                    var ed=midOut.OpenedEditor;
                    Check(!shell.Win.IsVisible && ed!=null && !ed.IsClosed && ed.IsVisible,
                        "middle-drag opens InlineEditorWindow without showing hidden Shell window");
                    var rootEl=(W.FrameworkElement)ed.Content;
                    W.Point imgBot=ed.ImageCard.TranslatePoint(new W.Point(0,ed.ImageCard.ActualHeight),rootEl);
                    W.Point barTop=ed.ToolbarCard.TranslatePoint(new W.Point(0,0),rootEl);
                    Check(imgBot.Y<=barTop.Y+0.5 && ed.Left>=work.Left-0.5 && ed.Top>=work.Top-0.5 &&
                        ed.Top+ed.Height<=work.Bottom+0.5,
                        "middle-drag InlineEditorWindow places toolbar strictly below image inside work area");

                    ed.AddEditForTest(Samples.Mark(Tool.Arrow,24,24,180,120,6,"#FF0000"));
                    ed.CommitAndComplete();
                    PumpIdle();
                    Check(ed.IsClosed && ed.Outcome==InlineEditorOutcome.Completed && InlineEditorWindow.OpenCount==0,
                        "completing InlineEditorWindow closes editor cleanly");
                    Check(!shell.Win.IsVisible && store.Load(midOut.PrimaryShot).Modified &&
                        batch.Count==1 && singleCopies==singleBeforeInline+1 && lastSingleRed,
                        "completing InlineEditorWindow persists edits and copies edited image to ClipBatch without popping Shell");
                }

                // -------------------------------------------------------------------------
                // 5. Swipe OCR orchestration (does NOT show hidden Shell) + Visible Shell silent sync
                // -------------------------------------------------------------------------
                bool ocrInvoked=false;
                using(var ocrRes=new CaptureResult{
                    Action=CaptureAction.TextOcr,
                    Recognize=true,
                    Image=Solid(240,48),
                    ScreenBoundsPx=new Rectangle(200,200,240,48)
                })
                {
                    var ocrOut=DesktopApp.ApplyCaptureResult(ocrRes,store,options,batch,pins,shell,bmp=>{ocrInvoked=bmp!=null;});
                    Check(ocrOut.OpenedOcr && ocrInvoked && !shell.Win.IsVisible,
                        "swipe OCR saves shot and launches recognition without showing hidden Shell");
                }

                // Visible Shell refreshes history list silently without changing currently open photo
                shell.Show();
                PumpIdle();
                var openBefore=shell.Current;
                int itemsBefore=shell.Items.Count;
                using(var visRes=new CaptureResult{
                    Action=CaptureAction.CopySilent,
                    Image=Solid(220,140),
                    ScreenBoundsPx=new Rectangle(120,120,220,140)
                })
                {
                    var visOut=DesktopApp.ApplyCaptureResult(visRes,store,options,batch,pins,shell);
                    Check(shell.Win.IsVisible && shell.Items.Count==itemsBefore+1 &&
                        shell.Items[0].Id==visOut.PrimaryShot.Id && shell.Current==openBefore,
                        "silent capture while Shell is visible refreshes history list without disrupting current photo");
                }
            }
            finally
            {
                InlineEditorWindow.CloseAll();
                batch.CloseToast();
                pins.CloseAll();
                PinManager.Shared.CloseAll();
                shell.ReleasePhoto();
                shell.Quitting=true;
                if(shell.Win.IsLoaded || shell.Win.IsVisible) shell.Win.Close();
            }
        }
        [STAThread] public static int Main(string[] args)
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            home=Path.Combine(Path.GetTempPath(),"ShiPingTest-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try
            {
                var app=new W.Application{ShutdownMode=W.ShutdownMode.OnExplicitShutdown};
                UI.Load(true);
                GeometryTests();SwipeTests();HistoryTests();StorageTests();RecordingTests();OcrTests();Screens(app,args.Contains("--screens"));ItemDeleteTests();BulkDeletePickedTests();PinTests.Run(Check);PinIntegrationTests();QuickCaptureTests.Run(Check);CaptureFlowIntegrationTests();
                if(args.Contains("--video"))VideoTest(false);
                if(args.Contains("--loopback"))VideoTest(true);
                Console.WriteLine("PASS  "+count+" assertions.");
                return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally
            {
                try{InlineEditorWindow.CloseAll();}catch(Exception){}
                try{ClipBatch.Shared.CloseToast();}catch(Exception){}
                try{PinManager.Shared.CloseAll();}catch(Exception){}
                string resolved=Path.GetFullPath(home);
                if(Path.GetDirectoryName(resolved).TrimEnd('\\').Equals(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
                    && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(resolved),"^ShiPingTest-[a-f0-9]{32}$"))
                    try{Directory.Delete(resolved,true);}catch(IOException){}
            }
        }
    }
}
