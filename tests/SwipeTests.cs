using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using VisualTreeHelper=System.Windows.Media.VisualTreeHelper;
using Forms=System.Windows.Forms;

namespace ShiPing
{
    internal static partial class TestSuite
    {
        static Bitmap SmallType(int size,Color background,Color letters)
        {
            var b=new Bitmap(size*22,size*6,Pixels.Format);
            using(var g=Graphics.FromImage(b))
            using(var font=new Font("Microsoft YaHei UI",size,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var ink=new SolidBrush(letters))
            {
                g.Clear(background);
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString("其他任务",font,ink,10,1);
                g.DrawString("会议地点",font,ink,10,size*1.5f+1);
                g.DrawString("周一上午",font,ink,10,size*3f+1);
            }
            return b;
        }
        // Drive the real form with a generated picture, without reading the user's desktop.
        sealed class TestPicker:RegionPicker
        {
            public TestPicker(Bitmap sample,PickMode mode=PickMode.Smart):base(sample,new Rectangle(Point.Empty,sample.Size),mode){}
            public void ChooseText()
            {
                var target=TextButton;
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,target.X+target.Width/2,target.Y+target.Height/2,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,target.X+target.Width/2,target.Y+target.Height/2,0));
            }
            public void Drag(Point a,Point b)
            {
                OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,a.X,a.Y,0));
                OnMouseMove(new Forms.MouseEventArgs(Forms.MouseButtons.Left,0,b.X,b.Y,0));
                OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,b.X,b.Y,0));
            }
            public void Draw(string name,Point? start,Point end)
            {
                if(start.HasValue)
                    OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,start.Value.X,start.Value.Y,0));
                OnMouseMove(new Forms.MouseEventArgs(start.HasValue?Forms.MouseButtons.Left:Forms.MouseButtons.None,0,end.X,end.Y,0));
                using(var image=new Bitmap(Width,Height))
                using(var g=Graphics.FromImage(image))
                {
                    OnPaint(new Forms.PaintEventArgs(g,ClientRectangle));
                    image.Save(System.IO.Path.Combine("out",name+".png"),ImageFormat.Png);
                }
                if(start.HasValue)
                    OnMouseUp(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,end.X,end.Y,0));
            }
        }
        static void SwipeTests()
        {
            using(var small=SmallType(16,Color.FromArgb(22,30,44),Color.White))
            {
                var middle=TextSwipe.Select(small,new Point(9,37),new Point(93,39),1,PickMode.Smart);
                Check(middle.IsLine && middle.Bounds.Top>=22 && middle.Bounds.Top<=31 &&
                    middle.Bounds.Bottom>=41 && middle.Bounds.Bottom<=51,
                    "a small line in a dark UI does not include the preceding or following row");
            }
            using(var large=SmallType(32,Color.White,Color.Black))
            {
                var pick=TextSwipe.Select(large,new Point(163,72),new Point(0,81),2,PickMode.Smart);
                Check(pick.IsLine && pick.Bounds.Left==0 && pick.Bounds.Top>39 && pick.Bounds.Bottom<103,
                    "at 200 percent scale a slanted swipe can reach the left screen edge");
            }
            using(var edge=new Bitmap(130,45,Pixels.Format))
            {
                var fallback=TextSwipe.Select(edge,new Point(130,44),new Point(68,42),1.25f,PickMode.Text);
                Check(fallback.Valid && fallback.Recognize && fallback.Bounds.Right==130 && fallback.Bounds.Bottom==45,
                    "explicit text mode keeps a usable fallback strip inside the bottom-right corner");
                Check(!TextSwipe.Select(edge,new Point(70,28),new Point(71,28),1,PickMode.Text).Valid,
                    "clicks or tiny unintentional movements do not create screenshots");
            }
            using(var sample=Samples.TestWords())
            {
                var pick=TextSwipe.Select(sample,new Point(11,24),new Point(296,24),1,PickMode.Smart);
                Check(pick.Recognize && pick.Bounds.Top<=14 && pick.Bounds.Bottom>=39 && pick.Bounds.Bottom<51,
                    "one horizontal swipe captures a readable line and requests OCR without the next row");
                var reverse=TextSwipe.Select(sample,new Point(296,18),new Point(11,17),1,PickMode.Smart);
                Check(reverse.IsLine && reverse.Bounds==pick.Bounds,
                    "a reversed swipe near the top of the same letters selects the whole same line");
                var empty=TextSwipe.Select(sample,new Point(405,40),new Point(520,44),1,PickMode.Smart);
                Check(!empty.Recognize && empty.Bounds==new Rectangle(405,40,115,4),
                    "dragging a thin blank strip does not unexpectedly capture or recognize nearby content");
                var phrase=TextSwipe.Select(sample,new Point(150,24),new Point(237,25),1,PickMode.Smart);
                Check(phrase.Recognize && phrase.Bounds.Left>=131 && phrase.Bounds.Left<=139 && phrase.Bounds.Right>=249 && phrase.Bounds.Right<260,
                    "swiping from the first glyph to the last includes complete endpoints without the preceding phrase");
                var visible=new Rectangle(110,0,200,90);
                using(var crop=Pixels.Crop(sample,visible))
                {
                    var swipe=new Edit{Kind=Tool.Ocr,X=237,Y=25,X2=150,Y2=24};
                    var box=TextSwipe.OnPhoto(crop,visible,swipe,1);
                    Check(box==phrase.Bounds && swipe.X==237 && swipe.X2==150,
                        "an edited and cropped picture selects text in original image coordinates");
                }
                using(var desktop=new Bitmap(1024,480,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    using(var g=Graphics.FromImage(desktop)){g.Clear(Color.White);g.DrawImageUnscaled(sample,100,175);}
                    using(var picker=new TestPicker(desktop))
                    {
                        picker.Drag(new Point(250,199),new Point(337,199));
                        Check(picker.DialogResult==Forms.DialogResult.OK && picker.Chosen.Height>=26 && picker.Chosen.Bottom<226,
                            "the desktop picker finishes a zero-height swipe on mouse release");
                        Check(picker.Recognize,"swiping text opens recognition as part of capture");
                    }
                    using(var picker=new TestPicker(desktop))
                    {
                        picker.ChooseText();
                        picker.Drag(new Point(109,179),new Point(525,269));
                        Check(picker.Recognize && picker.Chosen==new Rectangle(109,179,416,90),
                            "selecting text mode in the toolbar recognizes an exact multi-line rectangle");
                    }
                    using(var picker=new TestPicker(desktop))
                    {
                        picker.Drag(new Point(525,269),new Point(109,179));
                        Check(!picker.Recognize && picker.Chosen==new Rectangle(109,179,416,90),
                            "normal diagonal drag still captures a picture and opens the editor");
                    }
                    using(var picker=new TestPicker(desktop,PickMode.Image))
                    {
                        picker.Drag(new Point(235,199),new Point(296,203));
                        Check(!picker.Recognize && picker.Chosen==new Rectangle(235,199,61,4),
                            "image-only mode never expands thin strips");
                    }
                }
            }
            ExtendedSwipeTests();
        }
        static void SwipeOcrTests(string language)
        {
            using(var dark=SmallType(16,Color.FromArgb(22,30,44),Color.White))
            {
                var pick=TextSwipe.Select(dark,new Point(9,37),new Point(93,39),1,PickMode.Smart);
                using(var crop=Pixels.Crop(dark,pick.Bounds))
                {
                    var darkText=LocalOcr.ReadAsync(crop,language).GetAwaiter().GetResult();
                    Console.WriteLine("Dark small type: "+darkText);
                    Check(darkText.Replace(" ","")=="会议地点","read the selected small text on a dark surface");
                }
            }
            using(var source=Samples.TestWords())
            {
                var cut=TextSwipe.Select(source,new Point(150,25),new Point(237,25),1,PickMode.Smart);
                using(var actual=Pixels.Crop(source,cut.Bounds))
                {
                    string result=LocalOcr.ReadAsync(actual,language).GetAwaiter().GetResult();
                    Console.WriteLine("Selected words: "+result);
                    Check(result.Replace(" ","")=="下午三点","swipe recognizes just the chosen phrase, without neighbors");
                }
                var english=TextSwipe.Select(source,new Point(385,70),new Point(9,67),1,PickMode.Smart);
                using(var actual=Pixels.Crop(source,english.Bounds))
                {
                    string text=LocalOcr.ReadAsync(actual,language).GetAwaiter().GetResult();
                    Console.WriteLine("Reverse swipe: "+text);
                    Check(text.Contains("Windows 11") && text.Contains("2026") && !text.Contains("下午"),
                        "reverse swipe keeps Latin words and numbers on their own row");
                }
            }
            ExtendedOcrTests(language);
        }
        static TextBox FindResult(System.Windows.DependencyObject root)
        {
            var editor=root as TextBox;if(editor!=null)return editor;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var field=FindResult(VisualTreeHelper.GetChild(root,i));if(field!=null)return field;
            }
            return null;
        }
        static void SwipeResult(System.Windows.Window owner,Preferences prefs)
        {
            using(var doc=Samples.Document())
            using(var selection=Pixels.Crop(doc,TextSwipe.Select(doc,new Point(220,219),new Point(318,220),1,PickMode.Smart).Bounds))
            {
                string clipboard="existing";
                var result=new Recognition(owner,prefs,selection,true,value=>clipboard=value);
                var task=Dispatcher.CurrentDispatcher.Invoke(new Func<System.Threading.Tasks.Task>(result.Recognize));
                var until=DateTime.UtcNow.AddSeconds(25);
                while(!task.IsCompleted && DateTime.UtcNow<until)
                {
                    Dispatcher.CurrentDispatcher.Invoke(new Action(()=>{}),DispatcherPriority.Background);
                    System.Threading.Thread.Sleep(8);
                }
                Check(task.IsCompleted,"swipe OCR finishes in the results dialog");task.GetAwaiter().GetResult();
                DrawWindow(result.Window,"swipe-result",590,529);
                Check(result.Result.Replace(" ","")=="下午三点" && !result.Copied && clipboard=="existing",
                    "the result is ready without changing the clipboard");
                var content=FindResult(result.Window.Content as System.Windows.DependencyObject);
                Check(content!=null && !content.IsReadOnly,"result can be corrected before copying");
                content.Text="明天上午九点";content.Select(2,4);result.Copy();
                Check(clipboard=="上午九点" && result.Copied,"copy only the manually selected portion of a corrected result");
            }
        }
        static void SwipeScreens()
        {
            using(var desktop=new Bitmap(1032,500,PixelFormat.Format32bppRgb))
            using(var doc=Samples.Document())
            {
                using(var g=Graphics.FromImage(desktop))
                {
                    g.Clear(Color.White);
                    g.DrawImageUnscaled(doc,0,0);
                }
                using(var picker=new TestPicker(desktop))picker.Draw("swipe-toolbar",null,new Point(515,42));
                using(var picker=new TestPicker(desktop))
                    picker.Draw("swipe-line",new Point(220,219),new Point(318,220));
            }
        }
    }
}
