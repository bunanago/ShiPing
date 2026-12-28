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
        [STAThread] public static int Main(string[] args)
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            home=Path.Combine(Path.GetTempPath(),"ShiPingTest-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try
            {
                var app=new W.Application{ShutdownMode=W.ShutdownMode.OnExplicitShutdown};
                UI.Load(true);
                GeometryTests();SwipeTests();HistoryTests();StorageTests();RecordingTests();OcrTests();Screens(app,args.Contains("--screens"));ItemDeleteTests();
                if(args.Contains("--video"))VideoTest(false);
                if(args.Contains("--loopback"))VideoTest(true);
                Console.WriteLine("PASS  "+count+" assertions.");
                return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally
            {
                string resolved=Path.GetFullPath(home);
                if(Path.GetDirectoryName(resolved).TrimEnd('\\').Equals(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
                    && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(resolved),"^ShiPingTest-[a-f0-9]{32}$"))
                    try{Directory.Delete(resolved,true);}catch(IOException){}
            }
        }
    }
}
