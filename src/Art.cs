using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Forma
{
    internal static class Art
    {
        public static Color ColorOf(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        public static SolidColorBrush Ink(string hex) { return new SolidColorBrush(ColorOf(hex)); }
        static LinearGradientBrush Blend(string a, string b, double angle)
        {
            return new LinearGradientBrush(ColorOf(a),ColorOf(b),angle);
        }

        public static DrawingImage Logo()
        {
            var group = new DrawingGroup();
            using (var d = group.Open())
            {
                d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,64,64));
                d.DrawGeometry(Blend("#C8AAFF","#8056F3",65),null,
                    Geometry.Parse("M5,13 C5,5 12,1 19,5 L54,24 C62,28 62,36 54,40 L43,46 43,32 5,53 Z"));
                d.DrawGeometry(Blend("#7B5BFF","#5434D1",110),null,
                    Geometry.Parse("M5,13 C5,10 6,8 8,6 C6,11 13,14 17,16 L46,32 36,39 5,54 Z"));
                d.DrawGeometry(Blend("#54EDDA","#8181FF",35),null,
                    Geometry.Parse("M5,51 C5,45 9,42 14,39 L35,27 46,33 55,39 18,59 C11,63 5,59 5,51 Z"));
                d.DrawGeometry(Brushes.White,null,Geometry.Parse("M20,23 Q20,21 22,22 L38,31 Q40,32 38,33 L22,42 Q20,43 20,41 Z"));
            }
            group.Freeze();
            return new DrawingImage(group);
        }

        static double Bell(double t, double center, double width)
        {
            double x = (t-center)/width;
            return Math.Exp(-x*x);
        }

        public static DrawingImage Wave()
        {
            var group = new DrawingGroup();
            using (var d = group.Open())
            {
                d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,500,130));
                var glow = new RadialGradientBrush(ColorOf("#355839E1"),Colors.Transparent);
                d.DrawEllipse(glow,null,new Point(252,67),235,61);
                var random = new Random(231);
                for (int i=0; i<122; i++)
                {
                    double x = random.NextDouble();
                    double y = 65 + (random.NextDouble()-.5)*111*(0.6+0.4*Bell(x,.56,.27));
                    double s = random.NextDouble()*.96;
                    d.DrawEllipse(Ink(i%2==0 ? "#70CC96FF" : "#7C9287FF"),null,new Point(500*x,y),s,s);
                }
                // A family of smoothly offset curves creates the translucent sound ribbon.
                for (int layer=0; layer<2; ++layer)
                {
                    int count = layer==0 ? 17 : 32;
                    var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute,
                        StartPoint=new Point(0,65),EndPoint=new Point(500,65) };
                    brush.GradientStops.Add(new GradientStop(ColorOf("#007A8FFF"),0));
                    brush.GradientStops.Add(new GradientStop(ColorOf("#799AABFF"),.15));
                    brush.GradientStops.Add(new GradientStop(ColorOf(layer==0 ? "#8F67CCFF" : "#DC7372FF"),.32));
                    brush.GradientStops.Add(new GradientStop(ColorOf(layer==0 ? "#996DB8FF" : "#EDB080FF"),.58));
                    brush.GradientStops.Add(new GradientStop(ColorOf(layer==0 ? "#7C8BA9FF" : "#DDDC87FF"),.70));
                    brush.GradientStops.Add(new GradientStop(ColorOf("#AC9071FA"),.83));
                    brush.GradientStops.Add(new GradientStop(ColorOf("#008080FF"),1));
                    for (int j=0; j<count; j++)
                    {
                        double u = (double)j/(count-1);
                        var geo = new StreamGeometry();
                        using (var c = geo.Open())
                        {
                            for (int k=0; k<=250; k++)
                            {
                                double t=k/250.0;
                                double envelope= 7*Bell(t,.20,.14)+19*Bell(t,.35,.10)
                                    +51*Bell(t,.564,.153)+14*Bell(t,.755,.119)+1.2;
                                double line = Math.Sin(t*24.4 + u*2.7 + 1.94 + Math.Sin(t*7.9+u*1.1));
                                double offset = layer==0 ?
                                    envelope * .52 * Math.Sin(t*19.7 - u*2.26 + 2.4) :
                                    envelope * (line * (1.01-.44*u) - .22*(u-.5));
                                var point = new Point(t*500,65+offset);
                                if (k==0) c.BeginFigure(point,false,false);
                                else c.LineTo(point,true,false);
                            }
                        }
                        d.PushOpacity(layer==0 ? .42 : (.42+.52*Math.Pow(1-u,4)));
                        d.DrawGeometry(null,new Pen(brush,(j==0 || j==count-1) ? 1.6 : .88),geo);
                        d.Pop();
                    }
                }
            }
            group.Freeze();
            return new DrawingImage(group);
        }

#if ICON
        [STAThread]
        public static void Main(string[] args)
        {
            int[] sizes = {16,24,32,48,64,128,256};
            using (var writer = new BinaryWriter(File.Create(args[0])))
            {
                writer.Write((ushort)0);
                writer.Write((ushort)1);
                writer.Write((ushort)sizes.Length);
                int offset = 6+16*sizes.Length;
                foreach (int side in sizes)
                {
                    var item = new DrawingVisual();
                    using (var context = item.RenderOpen()) context.DrawImage(Logo(),new Rect(0,0,side,side));
                    var image = new RenderTargetBitmap(side,side,96,96,PixelFormats.Pbgra32);
                    image.Render(item);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    var memory = new MemoryStream();
                    png.Save(memory);
                    byte[] data = memory.ToArray();
                    writer.Write((byte)side);
                    writer.Write((byte)side);
                    writer.Write((ushort)0);
                    writer.Write((ushort)1);
                    writer.Write((ushort)32);
                    writer.Write(data.Length);
                    writer.Write(offset);
                    long pos = writer.BaseStream.Position;
                    writer.BaseStream.Position=offset;
                    writer.Write(data);
                    offset+=data.Length;
                    writer.BaseStream.Position=pos;
                }
            }
        }
#endif
    }
}
