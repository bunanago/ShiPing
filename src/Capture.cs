using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShiPing
{
    internal enum CaptureMode { Region, Text, Screen, Last, Delayed }
    internal static class DesktopCapture
    {
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        internal static Rectangle LastArea;
        public static Bitmap Read(Rectangle desktop)
        {
            Pixels.CheckSize(desktop.Width,desktop.Height);
            DwmFlush();
            var image=new Bitmap(desktop.Width,desktop.Height,PixelFormat.Format32bppRgb);
            try
            {
                using(var g=Graphics.FromImage(image))
                    g.CopyFromScreen(desktop.Location,Point.Empty,desktop.Size,CopyPixelOperation.SourceCopy);
                return image;
            }
            catch{image.Dispose();throw;}
        }
        public static Bitmap Capture(CaptureMode mode,Rectangle monitor,out bool recognize)
        {
            recognize=false;
            var desktop=SystemInformation.VirtualScreen;
            if(mode==CaptureMode.Screen)
            {
                using(var raw=Read(monitor)) return Pixels.Copy(raw);
            }
            if(mode==CaptureMode.Last && !LastArea.IsEmpty && desktop.Contains(LastArea))
            {
                using(var raw=Read(LastArea)) return Pixels.Copy(raw);
            }
            using(var frame=Read(desktop))
            using(var chooser=new RegionPicker(frame,desktop,mode==CaptureMode.Text?PickMode.Text:PickMode.Smart))
            {
                if(chooser.ShowDialog()!=DialogResult.OK) return null;
                var rect=chooser.Chosen;
                recognize=chooser.Recognize;
                LastArea=new Rectangle(rect.X+desktop.X,rect.Y+desktop.Y,rect.Width,rect.Height);
                using(var part=frame.Clone(rect,PixelFormat.Format32bppRgb)) return Pixels.Copy(part);
            }
        }
    }

    // The picker has one physical-pixel coordinate system, even for a virtual desktop with a negative origin.
    internal class RegionPicker : Form
    {
        readonly Bitmap frame;
        readonly Rectangle desktop;
        readonly float scale;
        readonly Font label;
        readonly Font digits;
        static readonly Color accent=Color.FromArgb(51,237,196);
        static readonly Color dark=Color.FromArgb(17,32,46);
        Point pointer,start;
        bool dragging;
        bool ready;
        PickMode mode;
        CaptureSelection preview;
        Rectangle whole,cancel,panel,smart,imageOnly,tip,barMonitor;
        Point barOffset;
        bool moveBar,missedLine;
        protected Rectangle TextButton {get;private set;}
        public Rectangle Chosen { get; private set; }
        public bool Recognize { get; private set; }
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        int D(float n){return (int)Math.Round(n*scale);}
        public RegionPicker(Bitmap image,Rectangle desktop,PickMode mode=PickMode.Smart)
        {
            frame=image;
            this.mode=mode;
            this.desktop=desktop;
            int smallestWidth=Int32.MaxValue;
            foreach(var screen in Screen.AllScreens)smallestWidth=Math.Min(smallestWidth,screen.Bounds.Width);
            scale=Math.Min(Math.Max(1f,GetDpiForSystem()/96f),Math.Max(0.8f,Math.Min(smallestWidth,desktop.Width)/400f));
            Text="拾屏 · 框选截图";
            label=new Font("Microsoft YaHei UI",D(13),FontStyle.Regular,GraphicsUnit.Pixel);
            digits=new Font("Segoe UI",D(13),FontStyle.Bold,GraphicsUnit.Pixel);
            FormBorderStyle=FormBorderStyle.None;
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false; TopMost=true; KeyPreview=true;
            DoubleBuffered=true;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            Bounds=desktop;
            Cursor=mode==PickMode.Text?Cursors.IBeam:Cursors.Cross;
            pointer=new Point(MousePosition.X-desktop.X,MousePosition.Y-desktop.Y);
            UpdatePanel();
        }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams options=base.CreateParams;
                options.ExStyle|=0x80; // WS_EX_TOOLWINDOW
                return options;
            }
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SetWindowPos(Handle,new IntPtr(-1),desktop.X,desktop.Y,desktop.Width,desktop.Height,0x40);
            Activate();
            SetForegroundWindow(Handle);
            ready=true;
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if(ready && !Disposing && DialogResult==DialogResult.None) Finish(false);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){label.Dispose();digits.Dispose();}
            base.Dispose(disposing);
        }
        static Rectangle ShrinkToFrame(Rectangle r,Size size)
        {
            return Rectangle.Intersect(r,new Rectangle(Point.Empty,size));
        }
        public static Rectangle Selection(Point a,Point b,Size size)
        {
            int x=b.X<1?0:b.X>=size.Width-1?size.Width:b.X;
            int y=b.Y<1?0:b.Y>=size.Height-1?size.Height:b.Y;
            if(a.X==size.Width-1)a.X=size.Width;
            if(a.Y==size.Height-1)a.Y=size.Height;
            return ShrinkToFrame(Edit.Bounds(a.X,a.Y,x,y),size);
        }
        Rectangle CurrentMonitor()
        {
            var m=Screen.FromPoint(new Point(pointer.X+desktop.X,pointer.Y+desktop.Y)).Bounds;
            m.Offset(-desktop.Left,-desktop.Top);
            return ShrinkToFrame(m,desktop.Size);
        }
        void UpdatePanel()
        {
            var rect=CurrentMonitor();
            if(rect==barMonitor && !moveBar && panel.Width>0)return;
            barMonitor=rect;
            int w=Math.Min(rect.Width-D(12),D(558)),h=D(46);
            int left=rect.Left+(rect.Width-w)/2,top=rect.Top+D(21);
            if(moveBar)
            {
                left=Math.Max(rect.Left,Math.Min(rect.Right-w,pointer.X-barOffset.X));
                top=Math.Max(rect.Top,Math.Min(rect.Bottom-h,pointer.Y-barOffset.Y));
            }
            panel=new Rectangle(left,top,w,h);
            int x=panel.Left+D(7),y=top+D(7),height=h-2*D(7);
            smart=new Rectangle(x,y,D(54),height);
            TextButton=new Rectangle(smart.Right+D(2),y,D(78),height);
            imageOnly=new Rectangle(TextButton.Right+D(2),y,D(64),height);
            cancel=new Rectangle(panel.Right-D(78),y,D(71),height);
            whole=new Rectangle(cancel.Left-D(79),y,D(76),height);
            tip=Rectangle.FromLTRB(imageOnly.Right+D(5),top,whole.Left-D(5),panel.Bottom);
        }
        void FullScreen()
        {
            Chosen=CurrentMonitor();Recognize=mode==PickMode.Text;Finish(true);
        }
        void Finish(bool ok)
        {
            ready=false;Capture=false;
            DialogResult=ok?DialogResult.OK:DialogResult.Cancel;
            Close();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(e.KeyCode==Keys.Escape){e.Handled=true; Finish(false);return;}
            if(e.KeyCode==Keys.Return && !dragging && !moveBar){e.Handled=true;FullScreen();return;}
            base.OnKeyDown(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Right){ Finish(false);return; }
            if(e.Button!=MouseButtons.Left) return;
            missedLine=false;
            pointer=e.Location;UpdatePanel();
            if(whole.Contains(pointer)){FullScreen();return;}
            if(cancel.Contains(pointer)){Finish(false);return;}
            if(panel.Contains(pointer))
            {
                if(smart.Contains(pointer))mode=PickMode.Smart;
                else if(TextButton.Contains(pointer))mode=PickMode.Text;
                else if(imageOnly.Contains(pointer))mode=PickMode.Image;
                else
                {
                    barOffset=new Point(pointer.X-panel.Left,pointer.Y-panel.Top);
                    moveBar=true;Capture=true;
                }
                Invalidate();return;
            }
            start=e.Location;
            preview=new CaptureSelection(Rectangle.Empty,false,false);
            Capture=true;dragging=true;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            pointer=e.Location;
            if(!dragging) UpdatePanel();
            else preview=TextSwipe.Select(frame,start,pointer,scale,mode);
            if(moveBar || (!dragging && tip.Contains(pointer)))Cursor=Cursors.SizeAll;
            else if(!dragging && panel.Contains(pointer))Cursor=Cursors.Hand;
            else Cursor=mode==PickMode.Text || (dragging && preview.IsLine)?Cursors.IBeam:Cursors.Cross;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            if(moveBar){moveBar=false;Capture=false;Invalidate();return;}
            if(!dragging)return;
            pointer=e.Location;dragging=false;Capture=false;
            preview=TextSwipe.Select(frame,start,pointer,scale,mode);
            if(!preview.Valid)
            {
                missedLine=mode==PickMode.Smart && Math.Abs(pointer.X-start.X)>=D(10);
                UpdatePanel();Invalidate();return;
            }
            Chosen=preview.Bounds;Recognize=preview.Recognize;Finish(true);
        }
        static void Rounded(Graphics g,Rectangle r,int radius, Color color)
        {
            using(var p=new GraphicsPath())
            using(var brush=new SolidBrush(color))
            {
                int d=radius*2;
                p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
                p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
                p.CloseFigure();g.FillPath(brush,p);
            }
        }
        static void Center(Graphics g,string text,Rectangle rect,Font font,Color color)
        {
            TextRenderer.DrawText(g,text,font,rect,color,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|
                TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        }
        void DrawMode(Graphics g,Rectangle hit,string caption,PickMode kind)
        {
            bool selected=mode==kind;
            if(selected || hit.Contains(pointer))
                Rounded(g,hit,D(7),selected?accent:Color.FromArgb(43,66,80));
            Center(g,caption,hit,label,selected?dark:Color.White);
        }
        void DrawBar(Graphics g)
        {
            var shadow=panel;shadow.Inflate(D(2),D(2));shadow.Offset(0,D(2));
            Rounded(g,shadow,D(14),Color.FromArgb(45,5,12,24));
            Rounded(g,panel,D(12),dark);
            DrawMode(g,smart,"智能",PickMode.Smart);
            DrawMode(g,TextButton,"提取文字",PickMode.Text);
            DrawMode(g,imageOnly,"只截图",PickMode.Image);
            if(tip.Width>D(148))
            {
                string instruction=missedLine?"试试点「提取文字」":mode==PickMode.Text?"横划单行  ·  框选多行":
                    mode==PickMode.Image?"拖动框选  ·  松开截图":"拖动截图  ·  横划取字";
                using(var rule=new Pen(Color.FromArgb(63,83,96),D(1)))
                    g.DrawLine(rule,tip.Left,tip.Top+D(14),tip.Left,tip.Bottom-D(14));
                Center(g,instruction,tip,label,missedLine?accent:Color.FromArgb(183,211,224));
            }
            Rounded(g,whole,D(7),whole.Contains(pointer)?Color.FromArgb(55,91,101):Color.FromArgb(35,63,75));
            Center(g,mode==PickMode.Text?"全屏取字":"截全屏",whole,label,accent);
            if(cancel.Contains(pointer))Rounded(g,cancel,D(7),Color.FromArgb(63,61,74));
            Center(g,"取消 Esc",cancel,label,Color.White);
        }
        protected override void OnPaintBackground(PaintEventArgs e){}
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.DrawImageUnscaled(frame,0,0);
            var selected=preview.Bounds;
            using(var shade=new SolidBrush(Color.FromArgb(94,7,19,25)))
            {
                var saved=g.Save();
                if(dragging) g.ExcludeClip(selected);
                g.FillRectangle(shade,ClientRectangle);g.Restore(saved);
            }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(!dragging)DrawBar(g);
            else if(selected.Width>0 && selected.Height>0)
            {
                if(preview.Recognize)
                {
                    using(var tint=new SolidBrush(Color.FromArgb(38,34,224,187)))g.FillRectangle(tint,selected);
                }
                using(var stroke=new Pen(accent,Math.Max(1,D(1.6f)))) g.DrawRectangle(stroke,selected);
                if(preview.IsLine)
                {
                    using(var fill=new SolidBrush(accent))
                    {
                        g.FillEllipse(fill,selected.Left-D(4),selected.Top-D(7),D(8),D(8));
                        g.FillEllipse(fill,selected.Right-D(4),selected.Bottom-D(1),D(8),D(8));
                    }
                }
                else
                    foreach(var pt in new[]{new Point(selected.Left,selected.Top),new Point(selected.Right,selected.Top),
                        new Point(selected.Left,selected.Bottom),new Point(selected.Right,selected.Bottom)})
                        g.FillEllipse(Brushes.White,pt.X-D(3),pt.Y-D(3),D(6),D(6));
                var monitor=CurrentMonitor();
                int top=selected.Top-D(39);
                if(top<monitor.Top)top=Math.Min(monitor.Bottom-D(31),selected.Bottom+D(10));
                var dims=new Rectangle(Math.Min(monitor.Right-D(152),Math.Max(monitor.Left,selected.Left)),top,D(150),D(29));
                Rounded(g,dims,D(6),dark);
                if(preview.Recognize)Center(g,preview.IsLine?"划词截图  ·  松开识别":"框选文字  ·  松开识别",dims,label,accent);
                else Center(g,selected.Width+"  ×  "+selected.Height,dims,digits,Color.White);
            }
            if((!dragging && panel.Contains(pointer)) || moveBar || (dragging && preview.IsLine))return;
            Lens(g);
        }
        void Lens(Graphics g)
        {
            int zoom=D(5), count=19, side=zoom*count;
            var m=CurrentMonitor();
            int x=pointer.X+D(26),y=pointer.Y+D(26);
            if(x+side+D(10)>m.Right) x=pointer.X-side-D(28);
            if(y+side+D(38)>m.Bottom) y=pointer.Y-side-D(60);
            var rect=new Rectangle(x,y,side,side);
            var back=new Rectangle(x-3,y-3,side+6,side+D(28)+3);
            if(!dragging && panel.IntersectsWith(back)) return;
            Rounded(g,back,D(4),dark);
            var old=g.Save();
            g.SmoothingMode=SmoothingMode.None;
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(frame,rect,pointer.X-count/2,pointer.Y-count/2,count,count,GraphicsUnit.Pixel);
            int cx=x+side/2,cy=y+side/2;
            using(var p=new Pen(Color.FromArgb(185,0,167,140),Math.Max(1,D(1))))
            {
                g.DrawLine(p,x,cy,cx-zoom,cy);g.DrawLine(p,cx+zoom,cy,x+side,cy);
                g.DrawLine(p,cx,y,cx,cy-zoom);g.DrawLine(p,cx,cy+zoom,cx,y+side);
                g.DrawRectangle(p,cx-zoom/2,cy-zoom/2,zoom,zoom);
            }
            g.Restore(old);
            Center(g,(pointer.X+desktop.Left)+", "+(pointer.Y+desktop.Top),
                new Rectangle(x,y+side,side,D(26)),digits,Color.White);
        }
    }
}
