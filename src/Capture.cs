using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShiPing
{
    internal enum CaptureMode { Region, Screen, Last, Delayed }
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
        public static Bitmap Capture(CaptureMode mode,Rectangle monitor)
        {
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
            using(var chooser=new RegionPicker(frame,desktop))
            {
                if(chooser.ShowDialog()!=DialogResult.OK) return null;
                var rect=chooser.Chosen;
                LastArea=new Rectangle(rect.X+desktop.X,rect.Y+desktop.Y,rect.Width,rect.Height);
                using(var part=frame.Clone(rect,PixelFormat.Format32bppRgb)) return Pixels.Copy(part);
            }
        }
    }

    // The picker has one physical-pixel coordinate system, even for a virtual desktop with a negative origin.
    internal sealed class RegionPicker : Form
    {
        readonly Bitmap frame;
        readonly Rectangle desktop;
        readonly float scale;
        readonly Font label;
        readonly Font digits;
        static readonly Color accent=Color.FromArgb(51,237,196);
        static readonly Color dark=Color.FromArgb(18,45,50);
        Point pointer,start;
        bool dragging;
        bool ready;
        Rectangle whole,cancel,panel;
        public Rectangle Chosen { get; private set; }
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        int D(float n){return (int)Math.Round(n*scale);}
        public RegionPicker(Bitmap image,Rectangle desktop)
        {
            frame=image;
            this.desktop=desktop;
            scale=Math.Max(1f,GetDpiForSystem()/96f);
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
            Cursor=Cursors.Cross;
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
            int w=D(398),h=D(42);
            panel=new Rectangle(rect.Left+(rect.Width-w)/2,rect.Top+D(21),w,h);
            whole=new Rectangle(panel.Right-D(157),panel.Top+D(5),D(74),h-D(10));
            cancel=new Rectangle(panel.Right-D(79),whole.Top,D(72),whole.Height);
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
            if(e.KeyCode==Keys.Return && !dragging){ e.Handled=true; Chosen=CurrentMonitor();Finish(true);return; }
            base.OnKeyDown(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Right){ Finish(false);return; }
            if(e.Button!=MouseButtons.Left) return;
            pointer=e.Location;UpdatePanel();
            if(whole.Contains(pointer)){Chosen=CurrentMonitor();Finish(true);return;}
            if(cancel.Contains(pointer)){Finish(false);return;}
            start=e.Location;
            Capture=true;dragging=true;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            pointer=e.Location;
            if(!dragging) UpdatePanel();
            Cursor=!dragging && (whole.Contains(pointer)||cancel.Contains(pointer))?Cursors.Hand:Cursors.Cross;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if(!dragging || e.Button!=MouseButtons.Left) return;
            pointer=e.Location;dragging=false;Capture=false;
            var r=Selection(start,pointer,frame.Size);
            if(r.Width<3 || r.Height<3){Invalidate();return;}
            Chosen=r; Finish(true);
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
        protected override void OnPaintBackground(PaintEventArgs e){}
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.DrawImageUnscaled(frame,0,0);
            var selected=Selection(start,pointer,frame.Size);
            using(var shade=new SolidBrush(Color.FromArgb(94,7,19,25)))
            {
                var saved=g.Save();
                if(dragging) g.ExcludeClip(selected);
                g.FillRectangle(shade,ClientRectangle);g.Restore(saved);
            }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(!dragging)
            {
                Rounded(g,panel,D(11),dark);
                Center(g,"拖动框选  ·  松开截图  ·  右键取消",new Rectangle(panel.X+D(4),panel.Y,D(234),panel.Height),label,Color.White);
                Rounded(g,whole,D(7),whole.Contains(pointer)?Color.White:accent);
                Center(g,"截全屏",whole,label,dark);
                if(cancel.Contains(pointer)) Rounded(g,cancel,D(7),Color.FromArgb(50,78,80));
                Center(g,"取消 Esc",cancel,label,Color.White);
            }
            else
            {
                using(var stroke=new Pen(accent,Math.Max(1,D(1.6f)))) g.DrawRectangle(stroke,selected);
                foreach(var pt in new[]{new Point(selected.Left,selected.Top),new Point(selected.Right,selected.Top),
                    new Point(selected.Left,selected.Bottom),new Point(selected.Right,selected.Bottom)})
                    g.FillEllipse(Brushes.White,pt.X-D(3),pt.Y-D(3),D(6),D(6));
                var monitor=CurrentMonitor();
                int top=selected.Top-D(34);
                if(top<monitor.Top) top=Math.Min(monitor.Bottom-D(30),selected.Top+D(6));
                var dims=new Rectangle(Math.Min(monitor.Right-D(136),Math.Max(monitor.Left,selected.Left)),top,D(134),D(27));
                Rounded(g,dims,D(6),dark);
                Center(g,selected.Width+"  ×  "+selected.Height,dims,digits,Color.White);
            }
            if(!dragging && panel.Contains(pointer)) return;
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
