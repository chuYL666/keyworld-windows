# 生成网页 favicon 用的 PNG（给 Edge 应用窗口/任务栏挑合适尺寸，避免小图拉伸变糊）
# 16/20/24/32 用简化键位的原图，40 以上用 1024 主图缩放
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public class Favicons
{
    public static void Build(string masterPath, string smallDir, string outDir)
    {
        Directory.CreateDirectory(outDir);
        using (Bitmap master = new Bitmap(masterPath))
        {
            int[] natives = new int[] { 16, 20, 24, 32 };
            foreach (int s in natives)
            {
                string p = Path.Combine(smallDir, "mark_" + s + ".png");
                if (File.Exists(p)) File.Copy(p, Path.Combine(outDir, "favicon-" + s + ".png"), true);
                else Save(Resize(master, s), Path.Combine(outDir, "favicon-" + s + ".png"));
            }
            foreach (int s in new int[] { 40, 48, 64, 96, 128, 192, 256 })
                Save(Resize(master, s), Path.Combine(outDir, "favicon-" + s + ".png"));
        }
    }

    static void Save(Bitmap b, string path)
    {
        using (b) b.Save(path, ImageFormat.Png);
    }

    static Bitmap Resize(Bitmap master, int size)
    {
        Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(master, new Rectangle(0, 0, size, size));
        }
        return b;
    }
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out = Join-Path $root 'app\icons'
[Favicons]::Build((Join-Path $root 'build\icon\mark1024.png'), (Join-Path $root 'build\icon\small'), $out)
Get-ChildItem $out | Select-Object Name, Length
