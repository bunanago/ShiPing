using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ShiPing
{
    internal enum PickMode { Smart, Text, Image }

    internal struct CaptureSelection
    {
        public readonly Rectangle Bounds;
        public readonly bool Recognize;
        public readonly bool IsLine;
        public CaptureSelection(Rectangle bounds,bool recognize,bool line)
        {
            Bounds=bounds;Recognize=recognize;IsLine=line;
        }
        public bool Valid{get{return Bounds.Width>=3 && Bounds.Height>=3;}}
    }

    // Input and output are frame pixels. A horizontal gesture selects a line even
    // when the two endpoints have exactly the same Y coordinate.
    internal static class TextSwipe
    {
        public static Rectangle OnPhoto(Bitmap rendered,Rectangle visible,Edit stroke,float scale)
        {
            var from=new Point(stroke.X-visible.X,stroke.Y-visible.Y);
            var to=new Point(stroke.X2-visible.X,stroke.Y2-visible.Y);
            var fitted=Select(rendered,from,to,scale,PickMode.Text).Bounds;
            fitted.Offset(visible.Location);
            return fitted;
        }
        public static CaptureSelection Select(Bitmap frame,Point from,Point to,float scale,PickMode mode)
        {
            var rect=RegionPicker.Selection(from,to,frame.Size);
            scale=Math.Max(1f,Math.Min(4f,scale));
            bool line=mode!=PickMode.Image && rect.Width>=Math.Max(9,10*scale) &&
                rect.Height<=Math.Min((mode==PickMode.Text?14:10)*scale,3*scale+rect.Width/22.0);
            if(!line)return new CaptureSelection(rect,mode==PickMode.Text,false);
            int center=rect.Top+rect.Height/2;
            var fitted=FitRow(frame,rect,center,scale);
            if(!fitted.IsEmpty)return new CaptureSelection(fitted,true,true);
            if(mode==PickMode.Smart)return new CaptureSelection(rect,false,false);
            int half=(int)Math.Round(16*scale);
            return new CaptureSelection(Rectangle.FromLTRB(rect.Left,Math.Max(0,center-half),
                rect.Right,Math.Min(frame.Height,center+half)),true,true);
        }

        // Estimate the line while dragging without invoking OCR on the desktop.
        // Count contrasts along rows to work on both light and dark backgrounds.
        static Rectangle FitRow(Bitmap frame,Rectangle span,int center,float scale)
        {
            int margin=(int)Math.Round(72*scale);
            int top=Math.Max(0,center-margin),bottom=Math.Min(frame.Height,center+margin+1);
            var area=Rectangle.FromLTRB(span.Left,top,span.Right,bottom);
            if(area.Width<3 || area.Height<4)return Rectangle.Empty;
            int[] edges=new int[area.Height];
            int[] row=new int[area.Width];
            int peak=0;
            PixelFormat format=Image.GetPixelFormatSize(frame.PixelFormat)==32?frame.PixelFormat:PixelFormat.Format32bppArgb;
            var bits=frame.LockBits(area,ImageLockMode.ReadOnly,format);
            try
            {
                for(int y=0;y<area.Height;y++)
                {
                    Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),row,0,row.Length);
                    int count=0;
                    for(int x=1;x<row.Length;x++)
                    {
                        int a=row[x-1],b=row[x];
                        if(a!=b && (Math.Abs((a&255)-(b&255))>=32 ||
                            Math.Abs(((a>>8)&255)-((b>>8)&255))>=32 ||
                            Math.Abs(((a>>16)&255)-((b>>16)&255))>=32))count++;
                    }
                    edges[y]=count;
                    peak=Math.Max(peak,count);
                }
            }
            finally{frame.UnlockBits(bits);}
            if(peak<3)return Rectangle.Empty;
            int threshold=Math.Max(2,Math.Min(7,peak/32));
            int gap=(int)Math.Ceiling(scale),middle=center-top;
            int bestStart=-1,bestEnd=-1,bestDistance=(int)Math.Round(7*scale)+1;
            for(int i=0;i<edges.Length;)
            {
                if(edges[i]<threshold){i++;continue;}
                int first=i,last=i++;
                while(i<edges.Length && i-last<=gap+1)
                {
                    if(edges[i]>=threshold)last=i;
                    i++;
                }
                if(last-first<4 || last-first>margin)continue;
                int distance=Math.Max(0,Math.Max(first-middle,middle-last));
                if(distance>=bestDistance)continue;
                bestDistance=distance;bestStart=first;bestEnd=last;
            }
            if(bestStart<0)return Rectangle.Empty;
            int pad=Math.Max(2,(bestEnd-bestStart+5)/8);
            for(int n=0;n<pad && bestStart>0 && edges[bestStart-1]<threshold;n++)bestStart--;
            for(int n=0;n<pad && bestEnd+1<edges.Length && edges[bestEnd+1]<threshold;n++)bestEnd++;
            var rowArea=Rectangle.FromLTRB(span.Left,top+bestStart,span.Right,top+bestEnd+1);
            return Rectangle.FromLTRB(EndOfGlyph(frame,rowArea,true,format),rowArea.Top,
                EndOfGlyph(frame,rowArea,false,format),rowArea.Bottom);
        }

        // A pointer usually starts inside the first character and ends inside the last.
        // Extend only to the first quiet column. Never jump a gap to include another word.
        static int EndOfGlyph(Bitmap frame,Rectangle line,bool left,PixelFormat format)
        {
            int edge=left?line.Left:line.Right;
            int limit=Math.Min((int)Math.Ceiling(line.Height*0.72),left?line.Left:frame.Width-line.Right);
            if(limit==0)return edge;
            int width=limit+1;
            var rect=new Rectangle(left?edge-limit:edge-1,line.Y,width,line.Height);
            var active=new bool[width];
            int[] previous=new int[width],current=new int[width];
            var data=frame.LockBits(rect,ImageLockMode.ReadOnly,format);
            try
            {
                Marshal.Copy(data.Scan0,previous,0,width);
                for(int y=1;y<rect.Height;y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),current,0,width);
                    for(int x=0;x<width;x++)
                    {
                        if(active[x])continue;
                        int a=current[x],b=previous[x];
                        active[x]=Math.Abs((a&255)-(b&255))>=30 || Math.Abs(((a>>8)&255)-((b>>8)&255))>=30 ||
                            Math.Abs(((a>>16)&255)-((b>>16)&255))>=30;
                    }
                    var temp=previous;previous=current;current=temp;
                }
            }
            finally{frame.UnlockBits(data);}
            for(int n=0;n<=limit;n++)
            {
                if(active[left?limit-n:n])continue;
                return edge+(left?-n:n);
            }
            return edge;
        }
    }
}
