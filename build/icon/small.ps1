# 生成小尺寸图标 PNG（16–48），用 GDI+ 直画简化键盘轮廓：
# 小尺寸下键位减少、线条加粗，避免从 1024 缩放后糊成一团
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public class SmallMark
{
    public static void Write(int s, string path)
    {
        int pad = (int)Math.Round(s * 0.02);
        int tile = s - pad * 2;
        float radius = tile * 0.302f;
        float lift = tile * 0.0765f;

        using (Bitmap bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            RectangleF tileRect = new RectangleF(pad, pad, tile, tile);
            using (GraphicsPath tilePath = Round(tileRect, radius))
            using (SolidBrush baseBrush = new SolidBrush(Color.FromArgb(0x6B, 0x4B, 0xD4)))
            using (SolidBrush liftBrush = new SolidBrush(Color.FromArgb(0x54, 0x34, 0xB9)))
            {
                // 底部那条深色高光：先铺深色，再把主体整体上移 lift 画一遍
                g.FillPath(liftBrush, tilePath);
                GraphicsState st = g.Save();
                g.SetClip(tilePath);
                g.TranslateTransform(0, -lift);
                g.FillPath(baseBrush, tilePath);
                g.Restore(st);
            }

            // 键盘图形（24 单位坐标系）
            float glyph = tile * (s <= 20 ? 0.74f : 0.66f);
            float scale = glyph / 24f;
            float ox = pad + (tile - glyph) / 2f;
            float oy = pad + (tile - glyph) / 2f;
            float strokePx = Math.Max(1.1f, tile * 0.05f);
            float unit = strokePx / scale;   // 线宽换算成 24 单位
            float dotR = Math.Max(0.95f, tile * 0.030f);

            GraphicsState gs = g.Save();
            g.TranslateTransform(ox, oy);
            g.ScaleTransform(scale, scale);

            using (Pen pen = new Pen(Color.White, unit))
            using (SolidBrush dotBrush = new SolidBrush(Color.White))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                using (GraphicsPath body = Round(new RectangleF(2, 5, 20, 14), 3f))
                    g.DrawPath(pen, body);

                // 键点：24 只放三个点，再小（16/20）就糊了，只留空格键
                if (s >= 24)
                {
                    float r = dotR / scale;
                    float[] xs = s >= 32 ? new float[] { 6.3f, 10.1f, 13.9f, 17.7f } : new float[] { 7.2f, 12f, 16.8f };
                    foreach (float cx in xs)
                        g.FillEllipse(dotBrush, cx - r, 9.0f - r, r * 2, r * 2);
                }

                // 空格键
                g.DrawLine(pen, s >= 24 ? 9f : 7.5f, 14.2f, s >= 24 ? 15f : 16.5f, 14.2f);
            }
            g.Restore(gs);

            bmp.Save(path, ImageFormat.Png);
        }
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing

$dir = Join-Path (Get-Location) 'build\icon\small'
New-Item -ItemType Directory -Force $dir | Out-Null
foreach ($s in 16, 20, 24, 32, 40, 48) {
  $p = Join-Path $dir ("mark_{0}.png" -f $s)
  [SmallMark]::Write($s, $p)
  "wrote $p"
}
