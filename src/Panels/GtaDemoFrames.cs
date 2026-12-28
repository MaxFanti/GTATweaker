using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Option = GTAOptimazer.Services.GtaProfile.Option;

namespace GTAOptimazer.Panels;

// Одна камера и набор объектов на пару кадров. Меняется только демонстрируемый эффект.
internal static class GtaDemoFrames
{
    private const int Width = 512;
    private const int Height = 288;

    internal static BitmapSource Render(Option option, int level) => option.Key switch
    {
        "FXAA_Enabled" => Snapshot(scene => Fence(scene, 2, 0), level == 0 ? 144 : 288, aliased: level == 0),
        "MSAA" => Snapshot(scene => Fence(scene, 2, 0), 144 * (level + 1), aliased: level == 0),
        "TXAA_Enabled" => Snapshot(scene => Fence(scene, 2, 0), level == 0 ? 210 : 416, aliased: level == 0),
        "ReflectionMSAA" => Snapshot(scene => Harbour(scene, 3, 10 - level * 3)),
        "ReflectionQuality" => Snapshot(scene => Harbour(scene, level, 1)),
        "GrassQuality" => Snapshot(scene => Meadow(scene, level)),
        "ShadowQuality" => Snapshot(scene => Fence(scene, level, 0)),
        "UltraShadows_Enabled" => Snapshot(scene => Fence(scene, 2, 0, level == 0 ? 10 : 1)),
        "Shadow_LongShadows" => Snapshot(scene => Fence(scene, 2, level)),
        "TextureQuality" => Snapshot(scene => Workshop(scene, level, 1)),
        "WaterQuality" => Snapshot(scene => Harbour(scene, 2, 1, ripples: level * 43)),
        "PostFX" => Snapshot(scene => Harbour(scene, 2, 1, glow: level)),
        "Shadow_SoftShadows" => Snapshot(scene => Fence(scene, 2, 1, softness: level)),
        "SSAO" => Snapshot(scene => Workshop(scene, 1, 1, level)),
        "AnisotropicFiltering" => Snapshot(scene => Road(scene, level)),
        "Tessellation" => Snapshot(scene => Trees(scene, level)),
        "ShaderQuality" => Snapshot(scene => Workshop(scene, 2, level)),
        "ParticleQuality" => Snapshot(scene => Steam(scene, level)),
        "LodScale" => Snapshot(scene => District(scene, level, 0, false)),
        "MaxLodScale" => Snapshot(scene => District(scene, 85, level, false)),
        "HdStreamingInFlight" => Snapshot(scene => District(scene, 20 + 80 * level, 20 + 60 * level, true)),
        "DoF" => Snapshot(scene => Focus(scene, level > 0)),
        "MotionBlurStrength" => Snapshot(scene => Moving(scene, level)),
        _ => throw new ArgumentOutOfRangeException(nameof(option))
    };

    private static BitmapSource Snapshot(Action<Scene> draw, int rasterWidth = Width, bool aliased = false)
    {
        var visual = new DrawingVisual();
        if (aliased) RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
        int rasterHeight = rasterWidth * Height / Width;
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(rasterWidth / (double)Width, rasterHeight / (double)Height));
            draw(new Scene(dc));
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(rasterWidth, rasterHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static Brush Ink(uint rgb) => new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    private static Brush Wash(uint top, uint bottom) => new LinearGradientBrush(((SolidColorBrush)Ink(top)).Color,
        ((SolidColorBrush)Ink(bottom)).Color, new Point(.5, 0), new Point(.5, 1));

    private sealed class Scene(DrawingContext dc)
    {
        public DrawingContext Context => dc;
        public void Rect(Brush brush, double x, double y, double w, double h) => dc.DrawRectangle(brush, null, new Rect(x, y, w, h));
        public void Oval(Brush brush, double x, double y, double w, double h) => dc.DrawEllipse(brush, null, new Point(x, y), w, h);
        public void Line(Pen pen, double x, double y, double endX, double endY) => dc.DrawLine(pen, new Point(x, y), new Point(endX, endY));
        public void Shape(Brush brush, params double[] coordinates)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(new Point(coordinates[0], coordinates[1]), true, true);
                for (int i = 2; i < coordinates.Length; i += 2)
                    path.LineTo(new Point(coordinates[i], coordinates[i + 1]), true, false);
            }
            dc.DrawGeometry(brush, null, geometry);
        }
    }

    private static void Sky(Scene frame)
    {
        frame.Rect(Wash(0x5B7397, 0xFFC085), 0, 0, Width, Height);
        frame.Oval(Ink(0xFFEAC3), 393, 61, 30, 30);
        frame.Shape(Ink(0x868696), 0, 109, 67, 82, 130, 105, 167, 87, 259, 136, 310, 114, 371, 132, 453, 93, 512, 114, 512, 178, 0, 178);
        frame.Shape(Ink(0x566C79), 0, 137, 83, 106, 140, 123, 194, 146, 269, 131, 346, 155, 415, 139, 512, 159, 512, 191, 0, 191);
    }

    private static void Fence(Scene frame, int shadowQuality, int longShadows, int shadowStep = 1, int softness = 0)
    {
        Sky(frame);
        frame.Rect(Wash(0xCEAC85, 0x756868), 0, 156, Width, 132);
        frame.Shape(Ink(0x65545E), 0, 108, 91, 62, 181, 108, 181, 194, 0, 222);
        frame.Shape(Wash(0xAD8973, 0x745960), 0, 97, 91, 54, 166, 103, 166, 192, 0, 213);
        frame.Shape(Ink(0x384858), 0, 93, 91, 47, 178, 104, 161, 111, 90, 62, 0, 109);
        frame.Shape(Wash(0x54798C, 0x233541), 40, 121, 76, 115, 76, 168, 40, 179);
        frame.Shape(Wash(0x647D8B, 0x293F4C), 103, 110, 142, 113, 142, 151, 103, 155);
        var railing = new Pen(Ink(0x22343D), 4);
        Brush shadow = Ink(0x65545B);
        if (softness > 0)
        {
            double edge = .08 * softness;
            shadow = new LinearGradientBrush
            {
                StartPoint = new Point(0, .5), EndPoint = new Point(1, .5),
                GradientStops = new GradientStopCollection
                {
                    new(Colors.Transparent, 0), new(Color.FromRgb(101,84,91), edge),
                    new(Color.FromRgb(101,84,91), 1 - edge), new(Colors.Transparent, 1)
                }
            };
        }
        int reach = longShadows == 1 ? 145 : 52;
        for (int i = 0; i < 10; i++)
        {
            int x = 181 + 36 * i, y = 201 - 5 * i;
            int projection = x - reach;
            if (shadowStep > 1) projection = projection / shadowStep * shadowStep;
            int width = shadowQuality == 0 ? 9 : shadowStep > 1 ? 7 : 4;
            if (softness == 0)
                frame.Shape(shadow, x, y, x + width, y, projection + width, y + reach * .44, projection, y + reach * .44);
            else
            {
                frame.Context.PushTransform(new MatrixTransform(1, 0, -1 / .44, 1, x, y));
                frame.Rect(shadow, -softness, 0, width + 2 * softness, reach * .44);
                frame.Context.Pop();
            }
            if (shadowQuality > 0)
                frame.Shape(shadow, x, y + reach * .43, x + 36, y + reach * .43 - 5, x + 34, y + reach * .43, x - 2, y + reach * .43 + 4);
        }
        if (shadowQuality == 2)
            frame.Shape(Ink(0x625465), 0, 113, 89, 69, 166, 118, 166, 125, 88, 79, 0, 120);
        frame.Line(railing, 173, 130, 515, 82);
        frame.Line(railing, 174, 178, 515, 124);
        for (int i = 0; i < 10; i++)
        {
            int x = 181 + 36 * i, y = 201 - 5 * i;
            frame.Line(railing, x, y, x, y - 79);
            frame.Line(new Pen(Ink(0x3E575E), 1), x + 3, y - 4, x + 3, y - 76);
        }
    }

    private static void Harbour(Scene frame, int detail, int step, int ripples = 58, int glow = 0)
    {
        Sky(frame);
        frame.Rect(Wash(0x678491, 0x1A3849), 0, 156, Width, 132);
        var pier = Ink(0x213744);
        frame.Shape(pier, 0, 153, 435, 139, 512, 147, 512, 157, 0, 172);
        frame.Shape(Wash(0x796B64, 0x384956), 37, 132, 91, 90, 203, 106, 233, 151, 39, 158);
        frame.Shape(Ink(0x25364B), 28, 132, 87, 79, 216, 99, 242, 120, 209, 113, 90, 92, 48, 135);
        for (int i = 0; i < 7; i++)
        {
            int x = 56 + 62 * i;
            int y = 159 - i * 2;
            frame.Rect(pier, x, y - 14, 8, 24);
            if (glow > 0)
            {
                var halo = new RadialGradientBrush(Color.FromArgb((byte)(80 + glow * 50), 255, 202, 111), Color.FromArgb(0, 255, 174, 76));
                frame.Oval(halo, x + 4, y - 17, 7 + glow * 9, 7 + glow * 7);
            }
            frame.Oval(Ink(0xFFE0A6), x + 4, y - 17, 4, 3);
            if (detail == 0) continue;

            int length = 19 + 10 * detail + (i % 3) * 5;
            var reflection = Wash(0x65828B, 0x294654);
            for (int dy = 0; dy < length; dy += step)
                frame.Rect(reflection, x - dy * .45, y + 22 + dy, 7 + detail, Math.Min(step, length - dy));
            if (detail > 1)
                frame.Shape(Wash(0xC49577, 0x5B646E), x + 5, y + 22, x + 17, y + 27, x - 13, y + 47, x - 18, y + 44);
        }
        if (detail >= 3)
            frame.Shape(Wash(0x776C6A, 0x3E5865), 46, 184, 217, 180, 193, 223, 81, 238, 29, 213);
        var random = new Random(17);
        var ripple = new Pen(Ink(0x8FA0A0), 1);
        frame.Context.PushOpacity(.26);
        for (int i = 0; i < ripples; i++)
        {
            int x = random.Next(Width), y = random.Next(177, Height);
            frame.Line(ripple, x, y, x + random.Next(8, 50), y);
        }
        frame.Context.Pop();
    }

    private static void Meadow(Scene frame, int detail)
    {
        Sky(frame);
        frame.Shape(Wash(0x6E8255, 0x233D35), 0, 150, 103, 115, 184, 125, 324, 164, 418, 148, 512, 175, 512, 288, 0, 288);
        frame.Shape(Wash(0xC99A6E, 0x806957), 197, 138, 202, 139, 254, 172, 312, 198, 379, 232, 482, 288, 335, 288, 298, 239, 265, 205, 223, 173);
        var dark = Ink(0x304F3B);
        var green = Ink(0x778858);
        var golden = Ink(0xBBAC6D);
        var random = new Random(323);
        int density = new[] { 105, 300, 490, 780 }[detail];
        for (int i = 0; i < density; i++)
        {
            int y = random.Next(153, 291);
            int x = random.Next(512);
            if (x > 215 + (y - 153) * .9 && x < 225 + (y - 153) * 1.8) continue;

            double size = (.3 + (y - 153) / 135d) * (3 + random.NextDouble() * 12);
            frame.Shape(i % 4 == 0 ? dark : i % 7 == 0 ? golden : green,
                x, y, x - size * .52, y - size, x + size * .2, y - size * .4, x + size * .91, y - size * .83, x + size * .38, y);
        }
    }

    private static void Road(Scene frame, int level)
    {
        Sky(frame);
        frame.Rect(Wash(0x7C845E, 0x384335), 0, 156, Width, 132);
        frame.Shape(Wash(0x969088, 0x343542), 232, 156, 280, 156, 520, Height, -8, Height);
        for (int i = 0; i < 16; i++)
        {
            double t = (i + 1) / 16d;
            double y = 156 + t * t * 132;
            bool sharp = i > 12 - level * 3;
            frame.Context.PushOpacity(sharp ? .97 : .28);
            frame.Rect(Ink(0xFFD787), 256 - t * 6, y, t * 12, Math.Max(1, 10 * t));
            double edge = 18 + t * t * 186;
            frame.Line(new Pen(Ink(0xD5D1C9), sharp ? 1 + t * 2 : 3), 256 - edge, y, 256 + edge, y);
            frame.Context.Pop();
        }
    }

    private static void Trees(Scene frame, int level)
    {
        Meadow(frame, 1);
        foreach (var (x, y) in new[] { (105, 263), (352, 201), (447, 239) })
        {
            frame.Shape(Wash(0x453533, 0x86614A), x - 27, 0, x + 18, 0, x + 30, y, x - 32, y);
            var grain = new Random(x);
            for (int i = 0; i < level * 9; i++)
            {
                int left = x + grain.Next(-26, 19), top = grain.Next(0, y - 55);
                frame.Shape(Wash(0xAE835F, 0x513E38), left, top, left + 6, top + 23, left - 1, top + 56);
            }
            for (int i = 0; i < level * 2; i++)
            {
                int root = x - 29 + i * 11;
                frame.Shape(Wash(0x5C4239, 0xA97E57), root, y - 41, root + 12, y, root + (root - x) * .85, y + 15);
            }
        }
    }

    private static void Workshop(Scene frame, int texture, int shader, int occlusion = 0)
    {
        frame.Rect(Wash(0x654E55, 0x302F38), 0, 0, Width, Height);
        var random = new Random(145);
        Brush[] tile = [Ink(0x7E5148), Ink(0x89584B), Ink(0x8F6052), Ink(0x754F49), Ink(0x976956)];
        var edge = Ink(0xC89973);
        var pits = Ink(0x563C3A);
        for (int row = 0; row < 7; row++)
        for (int col = -1; col < 8; col++)
        {
            int x = col * 74 + (row % 2) * 32, y = row * 37;
            frame.Rect(tile[random.Next(tile.Length)], x, y, 70, 32);
            if (shader > 0) frame.Rect(edge, x + 1, y + 1, 68, 1 + .6 * shader);
            var grain = new Random(100 + (row * 9 + col));
            for (int spot = 0; spot < texture * 10; spot++)
            {
                int px = x + grain.Next(3, 67), py = y + grain.Next(4, 28);
                double size = .5 + grain.NextDouble() * 1.7;
                frame.Oval(spot % 2 == 0 ? pits : edge, px, py, size * 2, size * .7);
            }
        }
        frame.Shape(Wash(0x5A5658, 0x222C38), 0, 243, 512, 212, 512, 288, 0, 288);
        if (shader > 0)
            frame.Shape(Wash(0xB67D64, 0x2F3947), 160, 243, 489, 226, 463, 248 + 12 * shader, 126, 276, 53, 273);
        if (occlusion > 0)
        {
            var shade = new SolidColorBrush(Color.FromArgb((byte)(80 * occlusion), 27, 21, 33));
            frame.Line(new Pen(shade, 9 * occlusion), 0, 243, 512, 212);
            frame.Rect(shade, 337 - occlusion * 6, 66 - occlusion * 4, 137 + occlusion * 12, 164 + occlusion * 8);
        }
        frame.Shape(Wash(0x32455A, 0x182732), 337, 66, 474, 62, 474, 224, 335, 233);
        frame.Rect(Ink(0x374C61), 350, 78, 111, 135);
        frame.Rect(Ink(0xE2B579), 432, 143, 13, 3);
    }

    private static void Steam(Scene frame, int level)
    {
        Workshop(frame, 1, 1);
        frame.Shape(Wash(0x4F6771, 0x1A2633), 81, 231, 138, 218, 227, 231, 224, 259, 82, 267);
        frame.Shape(Ink(0xDF9B61), 128, 216, 145, 207, 176, 214, 178, 227, 132, 229);
        var random = new Random(569);
        var steam = new RadialGradientBrush(Color.FromArgb(115, 232, 213, 196), Color.FromArgb(0, 232, 213, 196));
        for (int i = 0; i < 11 + 12 * level; i++)
        {
            double phase = random.NextDouble();
            frame.Oval(steam, 158 + 98 * phase + random.Next(-18, 19), 211 - 126 * phase,
                10 + 35 * phase, 10 + 23 * phase);
        }
        var sparks = new Pen(Ink(0xFFC080), 1);
        for (int i = 0; i < 3 + 9 * level; i++)
        {
            int x = random.Next(137, 232), y = random.Next(150, 222);
            frame.Line(sparks, x, y, x + 2, y - 3);
        }
    }

    private static void District(Scene frame, int middle, int far, bool aerial)
    {
        Sky(frame);
        frame.Rect(Wash(0x909491, 0x495C65), 0, 161, Width, 127);
        var random = new Random(177);
        var shade = Ink(0x4E6673);
        var light = Ink(0xB9AA98);
        var trim = Ink(0xB9A181);
        int top = aerial ? 106 : 121;
        for (int layer = 0; layer < 3; layer++)
        {
            int depth = top + layer * 55;
            int extent = 18 + layer * 11;
            for (int x = -18; x < Width; x += extent + 12)
            {
                int w = extent + random.Next(-7, 8), h = random.Next(24, 64) + 10 * layer;
                int threshold = random.Next(100);
                int y = depth + 48 - h;
                var plaster = layer == 0 ? Ink(0x778A8E) : layer == 1 ? Ink(0x87908B) : Ink(0x9E9A87);
                frame.Rect(plaster, x, y, w, h);
                frame.Shape(shade, x + w, y, x + w + 9, y + 8, x + w + 9, y + h, x + w, y + h);
                frame.Shape(trim, x, y, x + 8, y - 7, x + w + 9, y - 7, x + w, y);
                if (threshold >= (layer == 0 ? far : middle)) continue;

                frame.Rect(shade, x + w * .5, y - 11, 6, 8);
                for (int floor = y + 10; floor < y + h - 4; floor += 10)
                for (int window = x + 4; window < x + w - 4; window += 8)
                    frame.Rect((floor + window) % 4 == 0 ? light : shade, window, floor, 3 + layer, 3 + layer);
            }
        }
        frame.Shape(Wash(0x797A75, 0x415159), 277, 165, 286, 166, 315, 218, 406, 288, 301, 288, 273, 229);
        var lane = new Pen(Ink(0xC4AB83), 2);
        frame.Line(lane, 290, 224, 301, 246);
        frame.Line(lane, 310, 259, 329, 285);
        if (!aerial) frame.Shape(Ink(0x253D47), 0, 251, 133, 239, 211, 255, 231, 288, 0, 288);
    }

    private static void Focus(Scene frame, bool blur)
    {
        if (blur)
            frame.Context.DrawImage(Snapshot(bg => District(bg, 100, 100, false), 64), new Rect(0, 0, Width, Height));
        else District(frame, 100, 100, false);
        frame.Shape(Wash(0xCCA077, 0x504550), 81, 111, 102, 102, 111, 288, 76, 288);
        frame.Shape(Ink(0x354858), 52, 94, 127, 79, 133, 103, 57, 118);
        frame.Shape(Ink(0xE9BA76), 58, 97, 121, 86, 124, 99, 61, 111);
        frame.Shape(Ink(0x45535A), 73, 99, 100, 94, 99, 90, 116, 94, 101, 103, 101, 98, 73, 104);
    }

    private static void Moving(Scene frame, int strength)
    {
        District(frame, 75, 60, false);
        frame.Shape(Wash(0x5E6262, 0x242E39), 0, 205, 512, 205, 512, 288, 0, 288);
        var lane = new Pen(Ink(0xCDBD93), 3);
        for (int x = 7; x < Width; x += 78) frame.Line(lane, x, 259, x + 36, 259);
        int passes = strength == 0 ? 1 : 7;
        for (int pass = passes - 1; pass >= 0; pass--)
        {
            frame.Context.PushOpacity(pass == 0 ? 1 - strength / 260d : .19);
            frame.Context.PushTransform(new TranslateTransform(-pass * strength / 11d, 0));
            frame.Shape(Wash(0xFDB16E, 0xA75042), 202, 219, 211, 172, 312, 172, 346, 199, 361, 202, 361, 232, 198, 232);
            frame.Shape(Wash(0x668D9A, 0x253F4C), 286, 178, 310, 178, 335, 198, 285, 198);
            frame.Rect(Ink(0xFCC28A), 346, 210, 14, 6);
            frame.Oval(Ink(0x172531), 222, 231, 13, 13);
            frame.Oval(Ink(0x172531), 332, 231, 13, 13);
            frame.Context.Pop();
            frame.Context.Pop();
        }
    }
}
