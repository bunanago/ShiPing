using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Collections.Generic;
using System.Linq;

namespace ShiPing
{
    // Generated fixtures contain no user files, accounts, or desktop screenshots.
    internal static class Samples
    {
        static Color C(string color){return ColorTranslator.FromHtml(color);}
        static GraphicsPath Round(Rectangle rect,int radius)
        {
            int x=rect.X,y=rect.Y,w=rect.Width,h=rect.Height,d=radius*2;
            var path=new GraphicsPath();
            path.AddArc(x,y,d,d,180,90);path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);path.AddArc(x,y+h-d,d,d,90,90);path.CloseFigure();return path;
        }
        static void Card(Graphics g,string color,int x,int y,int w,int h,int radius)
        {
            using(var fill=new SolidBrush(C(color)))
            using(var path=Round(new Rectangle(x,y,w,h),radius)) g.FillPath(fill,path);
        }
        static void Txt(Graphics g,string label,int x,int y,float size,string color,bool bold=false)
        {
            using(var f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(var fill=new SolidBrush(C(color))) g.DrawString(label,f,fill,x,y);
        }
        static void Shape(Graphics g,string color,params int[] vertices)
        {
            var points=new List<Point>();
            for(int i=0;i<vertices.Length;i+=2)points.Add(new Point(vertices[i],vertices[i+1]));
            using(var fill=new SolidBrush(C(color)))g.FillPolygon(fill,points.ToArray());
        }
        static void Circle(Graphics g,string color,int cx,int cy,int radius)
        {
            using(var b=new SolidBrush(C(color)))g.FillEllipse(b,cx-radius,cy-radius,2*radius,2*radius);
        }
        static void Segment(Graphics g,string color,float w,int x,int y,int u,int v)
        {
            using(var p=new Pen(C(color),w))g.DrawLine(p,x,y,u,v);
        }
        public static Bitmap Travel()
        {
            var image=new Bitmap(1192,694,Pixels.Format);
            using(var g=Graphics.FromImage(image))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                g.Clear(C("#F6F7F4"));
                using(var sky=new LinearGradientBrush(new Rectangle(0,0,1192,441),C("#428AC1"),C("#B9EDE7"),90f))
                    g.FillRectangle(sky,0,0,1192,441);
                Circle(g,"#FFD584",915,134,76);
                Shape(g,"#8AC8D0",0,256,145,204,213,218,354,176,485,251,582,221,792,278,898,221,1033,183,1192,241,1192,363,0,363);
                Shape(g,"#67ACBA",300,266,536,230,603,193,644,212,679,197,765,223,805,259,903,280,969,336,256,334);
                Shape(g,"#3D869F",481,312,547,253,620,237,658,207,700,247,751,251,830,309,903,321,901,375,466,369);
                Shape(g,"#337E88",725,311,803,280,849,254,873,253,943,215,967,217,1029,189,1117,198,1193,133,1193,361,683,358);
                Shape(g,"#17556D",875,316,944,282,961,285,1006,257,1065,240,1090,246,1193,187,1193,352,848,347);
                Shape(g,"#123D54",986,325,1020,319,1050,289,1110,285,1152,248,1193,238,1193,371,975,365);
                using(var lake=new LinearGradientBrush(new Rectangle(0,304,1192,163),C("#63C1C4"),C("#1F6A88"),90f))
                    g.FillRectangle(lake,0,304,1192,144);
                var rnd=new Random(783);
                for(int i=0;i<68;i++)
                {
                    int w=rnd.Next(4,52),y=rnd.Next(307,440),x=rnd.Next(724,1083);
                    using(var p=new Pen(Color.FromArgb(40+rnd.Next(95),241,246,199),rnd.Next(1,4)))g.DrawLine(p,x,y,x+w,y);
                }
                Shape(g,"#0E536A",0,270,75,265,203,286,278,307,333,304,413,336,488,342,603,373,842,441,0,442);
                Shape(g,"#113E56",0,294,127,306,167,336,238,341,346,363,401,391,610,437,0,447);
                Shape(g,"#12384D",964,446,1066,395,1120,383,1192,334,1192,447);
                for(int i=0;i<26;i++)
                {
                    int x=rnd.Next(1096,1194),y=395-(x-1096)/2+rnd.Next(32),h=rnd.Next(23,99);
                    Shape(g,"#12384D",x,y-h,x-h/6,y,x+h/6,y);
                }
                Shape(g,"#F8F3D9",879,275,879,349,840,345);
                Shape(g,"#FFFFFF",885,301,913,348,885,348);
                Shape(g,"#203C50",832,351,920,351,904,359,844,359);
                using(var tint=new LinearGradientBrush(new Rectangle(0,0,712,448),C("#0D3448"),Color.FromArgb(0,12,53,72),0f))
                    g.FillRectangle(tint,0,0,711,448);
                Txt(g,"WEEKEND   /   山野计划",66,53,20,"#B7EBDE",true);
                Txt(g,"环湖骑行路线",58,130,62,"#FFFFFF",true);
                Txt(g,"周六  08:30    北岸码头集合",65,231,29,"#E6FBFA");
                Txt(g,"26 公里    ·    预计 3 小时    ·    休闲骑行",65,345,23,"#DDF7F5");
                Txt(g,"沿途停靠",61,481,28,"#1A3E47",true);
                string[] names={"北岸码头","水杉栈道","落日观景台"};
                string[] times={"08:30   集合出发","09:40   湖畔休息","11:30   合影返程"};
                for(int i=0;i<3;i++)
                {
                    int x=68+365*i;
                    Circle(g,"#087D77",x+9,566,10);Circle(g,"#F6F7F4",x+9,566,4);
                    if(i<2)Segment(g,"#AACFCA",2,x+28,566,x+348,566);
                    Txt(g,names[i],x-3,587,23,"#173C45",true);
                    Txt(g,times[i],x-3,627,19,"#557277");
                }
            }
            return image;
        }
        public static Bitmap Document()
        {
            var b=new Bitmap(1032,606,Pixels.Format);
            using(var g=Graphics.FromImage(b))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.White);
                Card(g,"#EDF8F6",53,41,151,42,10);Txt(g,"团队日程",77,47,22,"#007B71",true);
                Txt(g,"产品设计评审",50,110,46,"#172D3B",true);
                Txt(g,"会议时间  下午三点",55,200,32,"#233E4B");
                Txt(g,"会议地点  研发中心二楼",55,258,32,"#233E4B");
                Txt(g,"主题  Windows 11 截图工具",55,316,32,"#233E4B");
                Segment(g,"#DEE6EB",2,59,406,963,406);
                Txt(g,"评审内容",55,447,25,"#163947",true);
                Txt(g,"连续截图、画笔标注、文字提取和多图分享",55,493,26,"#495F6B");
            }
            return b;
        }
        public static Bitmap Chart()
        {
            var b=new Bitmap(940,508,Pixels.Format);
            using(var g=Graphics.FromImage(b))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                g.Clear(C("#F2F3FA"));Card(g,"#FFFFFF",21,19,897,468,22);
                Txt(g,"一周运动记录",65,52,28,"#202747",true);
                Txt(g,"52.8 公里",62,119,40,"#4E54C8",true);
                int[] bars={131,70,186,104,123,201,141};
                for(int i=0;i<7;i++)
                {
                    int x=99+i*111;
                    Card(g,i==5?"#6366DD":"#B1B7F3",x,416-bars[i],54,bars[i],11);
                    Txt(g,"周"+"一二三四五六日"[i],x+5,432,18,"#687287");
                }
            }
            return b;
        }
        public static Bitmap TestWords()
        {
            var b=new Bitmap(590,110,Pixels.Format);
            using(var g=Graphics.FromImage(b))
            using(var font=new Font("Microsoft YaHei UI",28,FontStyle.Regular,GraphicsUnit.Pixel))
            {
                g.Clear(Color.White);g.DrawString("会议时间 下午三点",font,Brushes.Black,14,6);
                g.DrawString("Windows 11  ABC  2026",font,Brushes.Black,14,50);
            }
            return b;
        }
        public static Edit Mark(Tool kind,int x,int y,int u,int v,int w,string color)
        {
            return new Edit{Kind=kind,X=x,Y=y,X2=u,Y2=v,Color=C(color).ToArgb(),Width=w};
        }
        public static void Seed(HistoryStore store)
        {
            Shot item;
            var first=DateTime.Today.AddHours(9).AddMinutes(18).AddSeconds(7).ToUniversalTime();
            using(var b=Chart())item=store.Create(b,first);
            using(var b=Document())item=store.Create(b,first.AddSeconds(55));
            var s=store.Load(item);
            s=s.Next(Mark(Tool.Box,46,193,358,249,4,"#FF475D"));
            using(var b=Pixels.Load(item.Original))using(var view=Painter.Flatten(b,s))store.Save(item,s,view);
            using(var b=Travel())item=store.Create(b,first.AddSeconds(218));
            s=store.Load(item);
            s=s.Next(Mark(Tool.Box,56,224,453,283,5,"#FFDF48"));
            s=s.Next(Mark(Tool.Arrow,602,137,467,238,7,"#FFDF48"));
            var marker=Mark(Tool.Number,406,556,406,556,45,"#FF4651");marker.Text="1";
            s=s.Next(marker);
            using(var b=Pixels.Load(item.Original))using(var view=Painter.Flatten(b,s))
            {
                store.Save(item,s,view);
                store.Rename(item,s,"环湖骑行计划",view);
            }
        }
    }
}
