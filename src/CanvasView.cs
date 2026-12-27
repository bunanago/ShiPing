using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using D=System.Drawing;

namespace ShiPing
{
    // Image coordinates, display coordinates and native desktop coordinates are intentionally separate.
    internal sealed class CanvasView : FrameworkElement
    {
        internal BitmapSource Image;
        internal BitmapSource Unmarked;
        internal D.Rectangle Area;
        internal Tool Mode=Tool.Arrow;
        internal int WidthPx=4;
        internal Color Ink=UI.ColorOf("#FF495E");
        internal Action<Edit> Finish;
        internal Func<Edit,D.Rectangle> FitText;
        internal Action<D.Point> TypeAt;
        internal Action<double,double> Pan;
        internal Action<int,Point> ZoomByWheel;
        internal Action<string> Hint;
        internal bool Drawing { get{return draft!=null || moving;} }
        Edit draft;
        Edit adjustedText;
        bool moving;
        Point previous;
        Point hover;
        static readonly Brush frame=UI.Paint("#35E5C2");
        static readonly Brush badge=UI.Paint("#142635");
        static readonly Brush shaded=UI.Paint("#85070F18");

        public CanvasView()
        {
            ClipToBounds=true; SnapsToDevicePixels=true;Focusable=true;
            RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
            FocusVisualStyle=null;
        }
        public void UpdateTool(Tool mode)
        {
            Cancel();
            Mode=mode;
            Cursor=mode==Tool.Pan?Cursors.Hand:mode==Tool.Text || mode==Tool.Ocr?Cursors.IBeam:Cursors.Cross;
            if(mode!=Tool.Erase) Unmarked=null;
            InvalidateVisual();
        }
        public void Cancel()
        {
            draft=null;adjustedText=null;moving=false;
            if(IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
        }
        public static D.Point ToImage(Point point,Size view,D.Rectangle pixels)
        {
            if(view.Width<=0 || view.Height<=0) return pixels.Location;
            int x=(int)Math.Round(point.X*pixels.Width/view.Width);
            int y=(int)Math.Round(point.Y*pixels.Height/view.Height);
            return new D.Point(pixels.Left+Math.Max(0,Math.Min(pixels.Width,x)),pixels.Top+Math.Max(0,Math.Min(pixels.Height,y)));
        }
        D.Point ToImage(Point point){return ToImage(point,RenderSize,Area);}
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if(ZoomByWheel!=null && Image!=null)
            {
                ZoomByWheel(e.Delta,e.GetPosition(this));e.Handled=true;
            }
        }
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.ChangedButton==MouseButton.Right){ Cancel(); e.Handled=true;return; }
            if(Image==null || Drawing || (e.ChangedButton!=MouseButton.Left && e.ChangedButton!=MouseButton.Middle)) return;
            Focus();e.Handled=true;
            if(Mode==Tool.Pan || e.ChangedButton==MouseButton.Middle || Keyboard.IsKeyDown(Key.Space))
            {
                previous=e.GetPosition(Window.GetWindow(this));moving=true;CaptureMouse();return;
            }
            D.Point p=ToImage(e.GetPosition(this));
            if(Mode==Tool.Text)
            {
                if(TypeAt!=null) TypeAt(p);
                return;
            }
            draft=new Edit{Kind=Mode,Width=WidthPx,Color=D.Color.FromArgb(255,Ink.R,Ink.G,Ink.B).ToArgb(),
                X=p.X,Y=p.Y,X2=p.X,Y2=p.Y};
            if(Freehand(Mode)) draft.Points=new List<Pixel>{new Pixel(p.X,p.Y)};
            CaptureMouse();InvalidateVisual();
        }
        static bool Freehand(Tool mode){return mode==Tool.Pen || mode==Tool.Highlighter || mode==Tool.Erase;}
        void SetEnd(Point pt)
        {
            if(draft==null) return;
            var p=ToImage(pt);
            if(Keyboard.Modifiers==ModifierKeys.Shift)
            {
                if(Mode==Tool.Arrow)
                {
                    double dx=p.X-draft.X,dy=p.Y-draft.Y;
                    double angle=Math.Round(Math.Atan2(dy,dx)/(Math.PI/4))*(Math.PI/4);
                    double length=Math.Sqrt(dx*dx+dy*dy);
                    p.X=Math.Max(Area.Left,Math.Min(Area.Right,draft.X+(int)Math.Round(length*Math.Cos(angle))));
                    p.Y=Math.Max(Area.Top,Math.Min(Area.Bottom,draft.Y+(int)Math.Round(length*Math.Sin(angle))));
                }
                if(Mode==Tool.Box || Mode==Tool.Oval)
                {
                    int side=Math.Min(Math.Abs(p.X-draft.X),Math.Abs(p.Y-draft.Y));
                    p.X=draft.X+Math.Sign(p.X-draft.X)*side;p.Y=draft.Y+Math.Sign(p.Y-draft.Y)*side;
                }
            }
            if(p.X==draft.X2 && p.Y==draft.Y2) return;
            draft.X2=p.X;draft.Y2=p.Y;
            if(draft.Kind==Tool.Ocr && FitText!=null)
            {
                var r=FitText(draft);
                adjustedText=new Edit{Kind=Tool.Ocr,X=r.Left,Y=r.Top,X2=r.Right,Y2=r.Bottom};
            }
            if(draft.Points!=null) draft.Points.Add(new Pixel(p.X,p.Y));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            hover=e.GetPosition(this);
            if(moving)
            {
                var now=e.GetPosition(Window.GetWindow(this));
                if(Pan!=null) Pan(previous.X-now.X,previous.Y-now.Y);
                previous=now;return;
            }
            if(draft!=null){SetEnd(hover);InvalidateVisual();}
            else if(Mode==Tool.Erase || Mode==Tool.Pen || Mode==Tool.Highlighter) InvalidateVisual();
        }
        protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);InvalidateVisual();}
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);moving=false;draft=null;adjustedText=null;InvalidateVisual();
        }
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if(e.ChangedButton!=MouseButton.Left && e.ChangedButton!=MouseButton.Middle) return;
            if(moving){Cancel();return;}
            if(draft==null) return;
            SetEnd(e.GetPosition(this));Edit result=adjustedText??draft;Cancel();e.Handled=true;
            var r=result.Box;
            if(result.Kind==Tool.Arrow && r.Width+r.Height<=3) return;
            if(result.Kind!=Tool.Arrow && !Freehand(result.Kind) && result.Kind!=Tool.Number && (r.Width<2 || r.Height<2))
            {
                if(Hint!=null) Hint("请按住鼠标左键，拖动框选区域");
                return;
            }
            if(Finish!=null) Finish(result);
        }
        static Pen Stroke(Brush brush,double width)
        {
            return new Pen(brush,width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        }
        static Geometry Path(Point[] pts,bool fill)
        {
            var path=new StreamGeometry();
            using(var ctx=path.Open())
            {
                ctx.BeginFigure(pts[0],fill,fill);
                for(int i=1;i<pts.Length;i++) ctx.LineTo(pts[i],true,true);
            }
            path.Freeze();return path;
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if(Image==null || Area.Width==0 || RenderSize.Width<=0) return;
            Rect box=new Rect(RenderSize);
            dc.DrawImage(Image,box);
            double sx=box.Width/Area.Width,sy=box.Height/Area.Height;
            if(draft!=null)
            {
                var op=(adjustedText??draft).Shifted(-Area.X,-Area.Y);
                var color=Ink;
                if(Mode==Tool.Highlighter) color.A=105;
                var brush=new SolidColorBrush(color);
                var pen=Stroke(brush,Math.Max(0.3,op.Width*sx));
                var r=op.Box;
                Rect rect=new Rect(r.X*sx,r.Y*sy,r.Width*sx,r.Height*sy);
                switch(Mode)
                {
                    case Tool.Arrow:
                        dc.DrawGeometry(brush,null,Path(Painter.Arrow(op.X,op.Y,op.X2,op.Y2,op.Width)
                            .Select(p=>new Point(p.X*sx,p.Y*sy)).ToArray(),true));break;
                    case Tool.Box: dc.DrawRectangle(null,pen,rect);break;
                    case Tool.Oval:
                        dc.DrawEllipse(null,pen,new Point(rect.Left+rect.Width/2,rect.Top+rect.Height/2),rect.Width/2,rect.Height/2);break;
                    case Tool.Cover: dc.DrawRectangle(Brushes.Black,null,rect);break;
                    case Tool.Erase:case Tool.Pen:case Tool.Highlighter:
                        var pts=op.Points.Select(p=>new Point(p.X*sx,p.Y*sy)).ToArray();
                        if(Mode==Tool.Erase && Unmarked!=null)
                        {
                            Geometry clip=pts.Length>1?(Geometry)Path(pts,false).GetWidenedPathGeometry(pen):
                                new EllipseGeometry(pts[0],pen.Thickness/2,pen.Thickness/2);
                            dc.PushClip(clip);dc.DrawImage(Unmarked,box);dc.Pop();
                        }
                        else if(pts.Length>1) dc.DrawGeometry(null,pen,Path(pts,false));
                        else dc.DrawEllipse(brush,null,pts[0],pen.Thickness/2,pen.Thickness/2);
                        break;
                    case Tool.Ocr:case Tool.Crop:case Tool.Pixelate:
                        if(Mode!=Tool.Pixelate)
                        {
                            dc.DrawGeometry(shaded,null,new CombinedGeometry(GeometryCombineMode.Exclude,
                                new RectangleGeometry(box),new RectangleGeometry(rect)));
                        }
                        else dc.DrawRectangle(UI.Paint("#905A7086"),null,rect);
                        dc.DrawRectangle(null,new Pen(frame,1.65){DashStyle=Mode==Tool.Ocr?DashStyles.Dash:DashStyles.Solid},rect);
                        var title=new FormattedText(Mode==Tool.Ocr?"松开识别":r.Width+" × "+r.Height,System.Globalization.CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),12,Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                        if(Mode==Tool.Ocr && (box.Width<title.Width+16 || (rect.Top<27 && box.Height-rect.Bottom<27)))break;
                        double x=Math.Max(0,Math.Min(rect.Left,box.Width-title.Width-16)),y=rect.Top>=27?rect.Top-27:Mode==Tool.Ocr?rect.Bottom+3:rect.Top;
                        dc.DrawRoundedRectangle(badge,null,new Rect(x,y,title.Width+16,24),4,4);
                        dc.DrawText(title,new Point(x+8,y+3));break;
                }
            }
            if(IsMouseOver && !moving && (Mode==Tool.Erase || Mode==Tool.Pen || Mode==Tool.Highlighter))
            {
                double radius=Math.Max(2,WidthPx*sx/2);
                dc.DrawEllipse(null,new Pen(Brushes.White,2.8),hover,radius,radius);
                dc.DrawEllipse(null,new Pen(Brushes.Black,1),hover,radius,radius);
            }
        }
    }
}
