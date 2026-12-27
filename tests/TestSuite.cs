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
        [STAThread] public static int Main(string[] args)
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            home=Path.Combine(Path.GetTempPath(),"ShiPingTest-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try
            {
                var app=new W.Application{ShutdownMode=W.ShutdownMode.OnExplicitShutdown};
                UI.Load(true);
                GeometryTests();SwipeTests();HistoryTests();StorageTests();RecordingTests();OcrTests();Screens(app,args.Contains("--screens"));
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
