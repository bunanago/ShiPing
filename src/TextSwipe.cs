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

        // Combined perceptual luminance and max-channel contrast for both neutral low-contrast and colored UI text.
        static int PixelDiff(int a,int b)
        {
            if(a==b) return 0;
            int dr=Math.Abs(((a>>16)&255)-((b>>16)&255));
            int dg=Math.Abs(((a>>8)&255)-((b>>8)&255));
            int db=Math.Abs((a&255)-(b&255));
            int max=dr>dg?(dr>db?dr:db):(dg>db?dg:db);
            int luma=(77*dr+150*dg+29*db)>>8;
            int boosted=(luma*5)>>2;
            return max>boosted?max:boosted;
        }

        // Estimate the line while dragging without invoking OCR on the desktop.
        // Uses adaptive luminance/RGB contrast across 1..2px steps to handle low-contrast and antialiased UI text.
        static Rectangle FitRow(Bitmap frame,Rectangle span,int center,float scale)
        {
            int margin=(int)Math.Round(72*scale);
            int top=Math.Max(0,center-margin),bottom=Math.Min(frame.Height,center+margin+1);
            var area=Rectangle.FromLTRB(span.Left,top,span.Right,bottom);
            if(area.Width<3 || area.Height<4)return Rectangle.Empty;

            int[] pixels=new int[area.Width*area.Height];
            PixelFormat format=Image.GetPixelFormatSize(frame.PixelFormat)==32?frame.PixelFormat:PixelFormat.Format32bppArgb;
            var bits=frame.LockBits(area,ImageLockMode.ReadOnly,format);
            try
            {
                for(int y=0;y<area.Height;y++)
                    Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),pixels,y*area.Width,area.Width);
            }
            finally{frame.UnlockBits(bits);}

            int middle=center-top;
            int localRange=(int)Math.Round(24*scale);
            int localTop=Math.Max(0,middle-localRange),localBot=Math.Min(area.Height-1,middle+localRange);
            int maxLocalDiff=0;
            for(int y=localTop;y<=localBot;y++)
            {
                int row=y*area.Width;
                for(int x=1;x<area.Width;x++)
                {
                    int d=PixelDiff(pixels[row+x],pixels[row+x-1]);
                    if(x>=2)
                    {
                        int d2=PixelDiff(pixels[row+x],pixels[row+x-2]);
                        if(d2>d) d=d2;
                    }
                    if(d>maxLocalDiff) maxLocalDiff=d;
                }
            }
            if(maxLocalDiff<16) return Rectangle.Empty;

            // Dynamic contrast threshold: stays strict (~32) on crisp high-contrast UI and adapts down to ~15 on muted gray text.
            int contrast=Math.Max(15,Math.Min(32,(int)(maxLocalDiff*0.30)));
            int[] edges=new int[area.Height];
            int peak=0;
            for(int y=0;y<area.Height;y++)
            {
                int row=y*area.Width;
                int count=0;
                for(int x=1;x<area.Width;x++)
                {
                    int d=PixelDiff(pixels[row+x],pixels[row+x-1]);
                    if(d<contrast && x>=2) d=PixelDiff(pixels[row+x],pixels[row+x-2]);
                    if(d>=contrast) count++;
                }
                edges[y]=count;
                if(count>peak) peak=count;
            }
            if(peak<3)return Rectangle.Empty;

            int threshold=Math.Max(2,Math.Min(7,peak/32));
            int gap=(int)Math.Ceiling(scale);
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

            // Safe top/bottom breathing padding: include ascenders/descenders/dots without crossing halfway into a neighboring row.
            int rowH=bestEnd-bestStart+1;
            int wantPad=Math.Max(3,Math.Min(8,(rowH+3)/5));
            int quietAbove=0;
            while(bestStart-1-quietAbove>=0 && edges[bestStart-1-quietAbove]<threshold) quietAbove++;
            bool hasAbove=(bestStart-1-quietAbove)>=0;
            int padTop=hasAbove ? Math.Min(wantPad,quietAbove/2) : Math.Min(wantPad,quietAbove);
            bestStart-=padTop;

            int quietBelow=0;
            while(bestEnd+1+quietBelow<edges.Length && edges[bestEnd+1+quietBelow]<threshold) quietBelow++;
            bool hasBelow=(bestEnd+1+quietBelow)<edges.Length;
            int padBottom=hasBelow ? Math.Min(wantPad,quietBelow/2) : Math.Min(wantPad,quietBelow);
            bestEnd+=padBottom;

            var rowArea=Rectangle.FromLTRB(span.Left,top+bestStart,span.Right,top+bestEnd+1);
            int glyphContrast=Math.Max(14,contrast-2);
            return Rectangle.FromLTRB(EndOfGlyph(frame,rowArea,true,format,glyphContrast),rowArea.Top,
                EndOfGlyph(frame,rowArea,false,format,glyphContrast),rowArea.Bottom);
        }

        // A pointer usually starts inside the first character and ends inside the last.
        // Extend to the end of the glyph plus a small safe breathing margin without jumping into another word.
        static int EndOfGlyph(Bitmap frame,Rectangle line,bool left,PixelFormat format,int contrast)
        {
            int edge=left?line.Left:line.Right;
            int limit=Math.Min((int)Math.Ceiling(line.Height*0.80),left?line.Left:frame.Width-line.Right);
            if(limit==0)return edge;
            int width=limit+1;
            var rect=new Rectangle(left?edge-limit:edge-1,line.Y,width,line.Height);
            int[] dataPixels=new int[width*rect.Height];
            var data=frame.LockBits(rect,ImageLockMode.ReadOnly,format);
            try
            {
                for(int y=0;y<rect.Height;y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),dataPixels,y*width,width);
            }
            finally{frame.UnlockBits(data);}

            // Check vertical contrast (dy=1..2) AND contrast against the quiet top/bottom border of the same column
            // so straight vertical stems (like '1', 'I', '|') and low-contrast glyphs are never clipped.
            var active=new bool[width];
            int lastRow=(rect.Height-1)*width;
            for(int x=0;x<width;x++)
            {
                int topPx=dataPixels[x],botPx=dataPixels[lastRow+x];
                bool bgMatch=PixelDiff(topPx,botPx)<contrast;
                for(int y=1;y<rect.Height;y++)
                {
                    int cur=dataPixels[y*width+x];
                    int prev=dataPixels[(y-1)*width+x];
                    if(PixelDiff(cur,prev)>=contrast) { active[x]=true; break; }
                    if(y>=2 && PixelDiff(cur,dataPixels[(y-2)*width+x])>=contrast) { active[x]=true; break; }
                    if(bgMatch && PixelDiff(cur,topPx)>=contrast) { active[x]=true; break; }
                }
            }

            int quietAt=-1;
            for(int n=0;n<=limit;n++)
            {
                if(active[left?limit-n:n]) continue;
                quietAt=n;
                break;
            }
            if(quietAt<0) return edge;

            // If we hit a 1px internal gap inside a left-right CJK character (e.g. 亻+氏, 讠+人, 石+角)
            // and immediately beyond it sits only a narrow radical followed by a real word space/margin, include that radical.
            int quietRun=0;
            for(int n=quietAt;n<=limit && !active[left?limit-n:n];n++) quietRun++;
            if(quietAt>0 && quietRun==1)
            {
                int radicalStart=quietAt+quietRun;
                int radicalLen=0;
                int maxRadical=Math.Max(4,line.Height/3);
                for(int n=radicalStart;n<=limit && active[left?limit-n:n] && radicalLen<=maxRadical+1;n++) radicalLen++;
                if(radicalLen>=1 && radicalLen<=maxRadical)
                {
                    int afterRadical=radicalStart+radicalLen;
                    int afterQuiet=0;
                    for(int n=afterRadical;n<=limit && !active[left?limit-n:n];n++) afterQuiet++;
                    int needMargin=Math.Max(3,line.Height/4);
                    if(afterQuiet>=needMargin || afterRadical+afterQuiet>limit)
                    {
                        quietAt=afterRadical;
                        quietRun=afterQuiet;
                    }
                }
            }

            // Add 1..3px of quiet horizontal breathing room without stepping close to a neighboring word.
            int wantMargin=Math.Max(2,Math.Min(4,(line.Height+4)/7));
            bool hasNeighbor=(quietAt+quietRun)<=limit;
            int extra=hasNeighbor ? Math.Min(wantMargin,Math.Max(0,(quietRun-1)/2)) : Math.Min(wantMargin,Math.Max(0,quietRun-1));
            int finalN=quietAt+extra;
            return edge+(left?-finalN:finalN);
        }
    }
}
