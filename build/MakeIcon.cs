using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;

class MakeIcon
{
    static GraphicsPath Round(float l, float t, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = 2 * r;
        p.AddArc(l,t,d,d,180,90); p.AddArc(l+w-d,t,d,d,270,90);
        p.AddArc(l+w-d,t+h-d,d,d,0,90); p.AddArc(l,t+h-d,d,d,90,90);
        p.CloseFigure();
        return p;
    }
    static byte[] Draw(int size)
    {
        using (var b = new Bitmap(size,size,PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(b))
        using (var stream = new MemoryStream())
        using (var body = Round(2,2,60,60,15))
        using (var green = new LinearGradientBrush(new Rectangle(0,0,64,64),Color.FromArgb(10,164,143),Color.FromArgb(0,95,88),65))
        using (var light = new SolidBrush(Color.FromArgb(154,241,207)))
        using (var amber = new SolidBrush(Color.FromArgb(255,214,102)))
        using (var border = new Pen(Color.White,size<=24 ? 5 : 4) { StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round })
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size/64f,size/64f);
            g.FillPath(green,body);
            g.DrawLines(border,new[]{new Point(14,26),new Point(14,16),new Point(25,16)});
            g.DrawLines(border,new[]{new Point(39,16),new Point(50,16),new Point(50,26)});
            g.DrawLines(border,new[]{new Point(50,38),new Point(50,48),new Point(39,48)});
            g.DrawLines(border,new[]{new Point(25,48),new Point(14,48),new Point(14,38)});
            g.FillPolygon(light,new[]{new Point(19,41),new Point(29,26),new Point(40,41)});
            g.FillPolygon(Brushes.White,new[]{new Point(29,41),new Point(38,31),new Point(46,41)});
            g.FillEllipse(amber,35,21,8,8);
            b.Save(stream,ImageFormat.Png);
            return stream.ToArray();
        }
    }
    static void Main(string[] args)
    {
        int[] sizes = {16,20,24,32,40,48,64,96,128,256};
        var blobs = new List<byte[]>();
        using(var output = new BinaryWriter(File.Create(args[0])))
        {
            output.Write((short)0); output.Write((short)1); output.Write((short)sizes.Length);
            int offset = 6 + sizes.Length*16;
            foreach(int s in sizes)
            {
                var bytes = Draw(s);
                output.Write((byte)s); output.Write((byte)s); output.Write((short)0);
                output.Write((short)1); output.Write((short)32);
                output.Write(bytes.Length); output.Write(offset);
                offset += bytes.Length; blobs.Add(bytes);
            }
            foreach(var bytes in blobs) output.Write(bytes);
        }
    }
}
