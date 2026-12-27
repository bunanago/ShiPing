using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Serialization;

namespace ShiPing
{
    public enum Tool
    {
        Pan, Arrow, Pen, Highlighter, Box, Oval, Text, Number, Pixelate, Cover, Erase, Crop, Ocr, Reset
    }

    // Geometry always uses physical pixels of the first, uncropped image.
    public sealed class Edit
    {
        [XmlAttribute] public Tool Kind;
        [XmlAttribute] public int Color;
        [XmlAttribute] public int Width;
        [XmlAttribute] public int X;
        [XmlAttribute] public int Y;
        [XmlAttribute] public int X2;
        [XmlAttribute] public int Y2;
        [XmlElement] public string Text;
        [XmlElement("p")] public List<Pixel> Points;
        [XmlIgnore] public Rectangle Box { get { return Bounds(X,Y,X2,Y2); } }
        public static Rectangle Bounds(int x, int y, int a, int b)
        {
            return Rectangle.FromLTRB(Math.Min(x,a),Math.Min(y,b),Math.Max(x,a),Math.Max(y,b));
        }
        public Edit Shifted(int dx, int dy)
        {
            Edit e = (Edit)MemberwiseClone();
            e.X += dx; e.X2 += dx; e.Y += dy; e.Y2 += dy;
            if (Points != null) e.Points = Points.Select(p => new Pixel(p.X+dx, p.Y+dy)).ToList();
            return e;
        }
    }
    public struct Pixel
    {
        [XmlAttribute] public int X;
        [XmlAttribute] public int Y;
        public Pixel(int x,int y) { X=x; Y=y; }
    }

    [XmlRoot("Screenshot")]
    public sealed class Scene
    {
        [XmlAttribute] public int Version = 1;
        [XmlAttribute] public long CreatedUtc;
        [XmlAttribute] public string Label;
        [XmlAttribute] public int Width;
        [XmlAttribute] public int Height;
        [XmlAttribute] public int Cursor;
        [XmlAttribute] public int DisplayW;
        [XmlAttribute] public int DisplayH;
        [XmlAttribute] public bool HasEdits;
        [XmlElement("edit")] public List<Edit> Steps = new List<Edit>();

        [XmlIgnore] public bool CanUndo {get {return Cursor>0;}}
        [XmlIgnore] public bool CanRedo {get {return Cursor<Steps.Count;}}
        [XmlIgnore] public bool Modified {get {return CanUndo && Steps[Cursor-1].Kind!=Tool.Reset;}}
        [XmlIgnore] public int Start
        {
            get { for(int i=Cursor-1;i>=0;--i) if(Steps[i].Kind==Tool.Reset) return i+1; return 0; }
        }
        [XmlIgnore] public Rectangle Visible
        {
            get
            {
                var r = new Rectangle(0,0,Width,Height);
                for(int i=Start;i<Cursor;++i)
                    if(Steps[i].Kind==Tool.Crop) r.Intersect(Steps[i].Box);
                return r;
            }
        }
        public int NextNumber()
        {
            int n=1;
            for(int i=Start;i<Cursor;i++) if(Steps[i].Kind==Tool.Number) n++;
            return n;
        }
        // New lists are committed only after saving, so a failed write never advances undo.
        public Scene Next(Edit e)
        {
            Scene copy=(Scene)MemberwiseClone();
            copy.Steps=Steps.GetRange(0,Cursor);
            copy.Steps.Add(e);
            copy.Cursor=Cursor+1;
            copy.Validate();
            return copy;
        }
        public Scene Jump(int direction)
        {
            Scene copy=(Scene)MemberwiseClone();
            copy.Cursor=Math.Max(0,Math.Min(Cursor+direction,Steps.Count));
            return copy;
        }
        public void Validate()
        {
            Pixels.CheckSize(Width,Height);
            PictureNames.Validate(Label);
            if(Version!=1 || Steps==null || Cursor<0 || Cursor>Steps.Count ||
                CreatedUtc<=0 || CreatedUtc>DateTime.MaxValue.Ticks) throw BadData();
            var rect = new Rectangle(0,0,Width,Height);
            foreach(var edit in Steps)
            {
                if(edit==null || edit.Kind==Tool.Pan || edit.Kind==Tool.Ocr || !Enum.IsDefined(typeof(Tool),edit.Kind))
                    throw BadData();
                if(edit.Kind==Tool.Reset){ rect=new Rectangle(0,0,Width,Height); continue; }
                if(edit.Width<1 || edit.Width>1024 || edit.X<0 || edit.X2<0 || edit.Y<0 || edit.Y2<0 ||
                   edit.X>Width || edit.X2>Width || edit.Y>Height || edit.Y2>Height) throw BadData();
                if(edit.Points!=null && edit.Points.Any(p=>p.X<0 || p.X>Width || p.Y<0 || p.Y>Height)) throw BadData();
                if(edit.Kind==Tool.Crop)
                {
                    var area=edit.Box;
                    if(area.Width<=0 || area.Height<=0 || !rect.Contains(area)) throw BadData();
                    rect=area;
                }
                if((edit.Kind==Tool.Text || edit.Kind==Tool.Number) && String.IsNullOrEmpty(edit.Text)) throw BadData();
            }
        }
        static InvalidDataException BadData() { return new InvalidDataException("这条截图的编辑记录不完整，已停止载入。"); }
    }

    internal static class Pixels
    {
        public const PixelFormat Format = PixelFormat.Format32bppPArgb;
        public static void CheckSize(int w,int h)
        {
            if(w<1 || h<1 || w>32760 || h>32760 || (long)w*h>64000000)
                throw new ArgumentException("图片尺寸超出限制，请使用较小的区域。");
        }
        public static Bitmap Copy(Image image)
        {
            CheckSize(image.Width,image.Height);
            var b = new Bitmap(image.Width,image.Height,Format);
            using(var g=Graphics.FromImage(b))
            {
                g.Clear(Color.White);
                g.DrawImage(image,new Rectangle(0,0,b.Width,b.Height),0,0,b.Width,b.Height,GraphicsUnit.Pixel);
            }
            return b;
        }
        public static Bitmap Load(string path)
        {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var image=Image.FromStream(f,false,false)) return Copy(image);
        }
        public static Bitmap Resize(Image image, int w,int h)
        {
            CheckSize(w,h);
            var b=new Bitmap(w,h,Format);
            using(var g=Graphics.FromImage(b))
            using(var attrs=new ImageAttributes())
            {
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                g.Clear(Color.White);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(image,new Rectangle(0,0,w,h),0,0,image.Width,image.Height,GraphicsUnit.Pixel,attrs);
            }
            return b;
        }
        public static Bitmap Thumb(Image image,int maxW,int maxH)
        {
            double factor = Math.Min(1d,Math.Min(maxW/(double)image.Width,maxH/(double)image.Height));
            int w=Math.Max(1,(int)Math.Round(image.Width*factor)),h=Math.Max(1,(int)Math.Round(image.Height*factor));
            var data=image as Bitmap;
            if(factor>=0.25 || data==null || data.PixelFormat!=Format)return Resize(image,w,h);
            // First reduce a large desktop to 3x the thumbnail size. The expensive bicubic pass
            // then touches only the small intermediate, not every pixel of the 4K frame.
            using(var small=new Bitmap(w*3,h*3,Format))
            {
                var raw=data.LockBits(new Rectangle(Point.Empty,data.Size),ImageLockMode.ReadOnly,Format);
                try
                {
                    var dest=small.LockBits(new Rectangle(Point.Empty,small.Size),ImageLockMode.WriteOnly,Format);
                    try
                    {
                        int sw=data.Width,sh=data.Height,dw=small.Width,dh=small.Height;
                        int[] xs=new int[dw],input=new int[sw],output=new int[dw];
                        for(int x=0;x<dw;x++)xs[x]=(2*x+1)*sw/(2*dw);
                        for(int y=0;y<dh;y++)
                        {
                            int row=(2*y+1)*sh/(2*dh);
                            Marshal.Copy(IntPtr.Add(raw.Scan0,row*raw.Stride),input,0,sw);
                            for(int x=0;x<dw;x++)output[x]=input[xs[x]];
                            Marshal.Copy(output,0,IntPtr.Add(dest.Scan0,y*dest.Stride),dw);
                        }
                    }
                    finally {small.UnlockBits(dest);}
                }
                finally {data.UnlockBits(raw);}
                return Resize(small,w,h);
            }
        }
        public static System.Windows.Media.Imaging.WriteableBitmap UpdateView(Bitmap b,System.Windows.Media.Imaging.BitmapSource previous)
        {
            var view=previous as System.Windows.Media.Imaging.WriteableBitmap;
            if(view==null || view.PixelWidth!=b.Width || view.PixelHeight!=b.Height)
                view=new System.Windows.Media.Imaging.WriteableBitmap(b.Width,b.Height,96,96,System.Windows.Media.PixelFormats.Pbgra32,null);
            var bits=b.LockBits(new Rectangle(Point.Empty,b.Size),ImageLockMode.ReadOnly,Format);
            try
            {
                view.WritePixels(new System.Windows.Int32Rect(0,0,b.Width,b.Height),bits.Scan0,checked(bits.Stride*b.Height),bits.Stride);
                return view;
            }
            finally{b.UnlockBits(bits);}
        }
        public static byte[] Bytes(Bitmap b)
        {
            var r=new Rectangle(Point.Empty,b.Size);
            var bits=b.LockBits(r,ImageLockMode.ReadOnly,Format);
            try
            {
                byte[] a=new byte[checked(b.Width*b.Height*4)];
                if(bits.Stride==b.Width*4) Marshal.Copy(bits.Scan0,a,0,a.Length);
                else for(int y=0;y<b.Height;y++) Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),a,y*b.Width*4,b.Width*4);
                return a;
            }
            finally { b.UnlockBits(bits); }
        }
        public static System.Windows.Media.Imaging.BitmapSource Source(Bitmap b)
        {
            var rect=new Rectangle(Point.Empty,b.Size);
            var bits=b.LockBits(rect,ImageLockMode.ReadOnly,Format);
            try
            {
                var result = System.Windows.Media.Imaging.BitmapSource.Create(b.Width,b.Height,96,96,
                    System.Windows.Media.PixelFormats.Pbgra32,null,bits.Scan0,bits.Stride*b.Height,bits.Stride);
                result.Freeze(); return result;
            }
            finally { b.UnlockBits(bits); }
        }
        public static Bitmap Crop(Bitmap image, Rectangle area)
        {
            area.Intersect(new Rectangle(Point.Empty,image.Size));
            CheckSize(area.Width,area.Height);
            return image.Clone(area,Format);
        }
    }

    internal static class Painter
    {
        // A transparent layer keeps the screenshot immutable. Erasing restores its pixels.
        public static Bitmap Flatten(Bitmap source,Scene scene)
        {
            scene.Validate();
            if(source.Width!=scene.Width || source.Height!=scene.Height)
                throw new InvalidDataException("原图尺寸与编辑记录不匹配。");
            Rectangle area=scene.Visible;
            Bitmap result=Pixels.Crop(source,area);
            try
            {
                if(!scene.Modified) return result;
                bool layer=false;
                int first=scene.Start;
                for(int j=first;j<scene.Cursor;j++)
                {
                    var kind=scene.Steps[j].Kind;
                    if(kind==Tool.Erase || kind==Tool.Pixelate){layer=true;break;}
                }
                if(!layer)
                {
                    using(var g=Graphics.FromImage(result))
                    {
                        for(int j=first;j<scene.Cursor;j++)
                        {
                            var step=scene.Steps[j];
                            if(step.Kind!=Tool.Crop)Draw(g,step.Shifted(-area.Left,-area.Top));
                        }
                    }
                    return result;
                }
                using(var ink=new Bitmap(area.Width,area.Height,Pixels.Format))
                {
                    for(int i=first;i<scene.Cursor;i++)
                    {
                        var step=scene.Steps[i];
                        if(step.Kind==Tool.Crop) continue;
                        var op=step.Shifted(-area.Left,-area.Top);
                        if(op.Kind==Tool.Pixelate)
                        {
                            Mosaic(result,ink,op.Box,op.Width);
                            continue;
                        }
                        using(var g=Graphics.FromImage(ink)) Draw(g,op);
                    }
                    using(var final=Graphics.FromImage(result)) final.DrawImageUnscaled(ink,0,0);
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }
        static void Mosaic(Bitmap original,Bitmap ink,Rectangle rect,int size)
        {
            rect.Intersect(new Rectangle(Point.Empty,original.Size));
            if(rect.Width<1 || rect.Height<1) return;
            // Include earlier concealing marks when sampling. Do not reveal the underlying screenshot.
            using(var sample=Pixels.Crop(original,rect))
            {
                using(var g=Graphics.FromImage(sample)) g.DrawImage(ink,new Rectangle(Point.Empty,rect.Size),rect,GraphicsUnit.Pixel);
                int cols=Math.Max(1,(rect.Width+size-1)/size), rows=Math.Max(1,(rect.Height+size-1)/size);
                using(var miniature=Pixels.Resize(sample,cols,rows))
                using(var g=Graphics.FromImage(ink))
                {
                    g.InterpolationMode=InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.DrawImage(miniature,rect,0,0,cols,rows,GraphicsUnit.Pixel);
                }
            }
        }
        public static PointF[] Arrow(float x,float y,float u,float v,float width)
        {
            double len = Math.Max(0.001,Math.Sqrt((u-x)*(u-x)+(v-y)*(v-y)));
            float dx=(float)((u-x)/len), dy=(float)((v-y)/len);
            float head=Math.Min((float)len*0.62f,Math.Max(width*4.6f,12f));
            float wing=head*0.45f, shaft=Math.Min(width*0.57f,wing*0.58f);
            float hx=u-dx*head,hy=v-dy*head;
            return new[]{
                new PointF(x-dy*shaft,y+dx*shaft),new PointF(hx-dy*shaft,hy+dx*shaft),
                new PointF(hx-dy*wing,hy+dx*wing),new PointF(u,v),
                new PointF(hx+dy*wing,hy-dx*wing),new PointF(hx+dy*shaft,hy-dx*shaft),
                new PointF(x+dy*shaft,y-dx*shaft)
            };
        }
        public static void Draw(Graphics g,Edit e)
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            var color=Color.FromArgb(e.Color);
            if(e.Kind==Tool.Highlighter) color=Color.FromArgb(105,color);
            if(e.Kind==Tool.Erase){g.CompositingMode=CompositingMode.SourceCopy; color=Color.Transparent;}
            using(var fill=new SolidBrush(color))
            using(var pen=new Pen(color,e.Width){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            {
                var box=e.Box;
                switch(e.Kind)
                {
                    case Tool.Arrow:
                        g.FillPolygon(fill,Arrow(e.X,e.Y,e.X2,e.Y2,e.Width)); break;
                    case Tool.Box: g.DrawRectangle(pen,box);break;
                    case Tool.Oval: if(box.Width>0 && box.Height>0)g.DrawEllipse(pen,box);break;
                    case Tool.Cover:
                        g.SmoothingMode=SmoothingMode.None;
                        g.PixelOffsetMode=PixelOffsetMode.None;
                        g.FillRectangle(Brushes.Black,box); break;
                    case Tool.Pen: case Tool.Erase: case Tool.Highlighter:
                        if(e.Points!=null && e.Points.Count>=2)
                            g.DrawLines(pen,e.Points.Select(p=>new Point(p.X,p.Y)).ToArray());
                        else g.FillEllipse(fill,e.X-e.Width/2f,e.Y-e.Width/2f,e.Width,e.Width);
                        break;
                    case Tool.Text:
                        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                        using(var font=new Font("Microsoft YaHei UI",e.Width,FontStyle.Bold,GraphicsUnit.Pixel))
                        using(var layout=new StringFormat(StringFormat.GenericTypographic){FormatFlags=StringFormatFlags.NoWrap})
                            g.DrawString(e.Text,font,fill,new PointF(e.X,e.Y),layout);
                        break;
                    case Tool.Number:
                        float radius=e.Width/2f;
                        g.FillEllipse(fill,e.X-radius,e.Y-radius,e.Width,e.Width);
                        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                        using(var font=new Font("Segoe UI",e.Width*(e.Text.Length<3?0.57f:0.43f),FontStyle.Bold,GraphicsUnit.Pixel))
                        using(var center=new StringFormat{Alignment=StringAlignment.Center, LineAlignment=StringAlignment.Center})
                            g.DrawString(e.Text,font,color.GetBrightness()>0.78?Brushes.Black:Brushes.White,
                                new PointF(e.X,e.Y-0.5f),center);
                        break;
                }
            }
        }
    }
}
