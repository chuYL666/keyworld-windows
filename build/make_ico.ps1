# 生成多尺寸 app.ico
#   16–48：用 build\icon\small\mark_<size>.png（按原生像素渲染，笔画更粗，小尺寸不糊）
#   64–128：从 1024 主图缩放，写 32 位 DIB
#   256：PNG 压缩条目，资源管理器大图标用
param(
  [string]$Source = 'build\icon\mark1024.png',
  [string]$SmallDir = 'build\icon\small',
  [string]$Out = 'app.ico'
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public class IcoMaker
{
    public static void Build(string srcPath, string smallDir, string outPath, int[] sizes, int pngSize)
    {
        List<byte[]> blobs = new List<byte[]>();
        List<int> dims = new List<int>();

        using (Bitmap master = new Bitmap(srcPath))
        {
            foreach (int s in sizes)
            {
                string native = Path.Combine(smallDir, "mark_" + s + ".png");
                Bitmap b = File.Exists(native) ? new Bitmap(native) : Resize(master, s);
                using (b) { blobs.Add(ToDib(b)); dims.Add(s); }
            }
            using (Bitmap big = Resize(master, pngSize))
            using (MemoryStream ms = new MemoryStream())
            {
                big.Save(ms, ImageFormat.Png);
                blobs.Add(ms.ToArray());
                dims.Add(pngSize);
            }
        }

        using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)dims.Count);
            int offset = 6 + 16 * dims.Count;
            for (int i = 0; i < dims.Count; i++)
            {
                int s = dims[i];
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((ushort)1);
                w.Write((ushort)32);
                w.Write((uint)blobs[i].Length);
                w.Write((uint)offset);
                offset += blobs[i].Length;
            }
            for (int i = 0; i < blobs.Count; i++) w.Write(blobs[i]);
        }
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

    static byte[] ToDib(Bitmap b)
    {
        int w = b.Width, h = b.Height;
        int maskStride = ((w + 31) / 32) * 4;
        int imgSize = w * h * 4;
        int maskSize = maskStride * h;
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter bw = new BinaryWriter(ms))
        {
            bw.Write(40);
            bw.Write(w);
            bw.Write(h * 2);
            bw.Write((ushort)1);
            bw.Write((ushort)32);
            bw.Write(0);
            bw.Write(imgSize + maskSize);
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);

            BitmapData d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = d.Stride;
                byte[] row = new byte[stride];
                for (int y = h - 1; y >= 0; y--)
                {
                    IntPtr p = new IntPtr(d.Scan0.ToInt64() + (long)y * stride);
                    System.Runtime.InteropServices.Marshal.Copy(p, row, 0, stride);
                    bw.Write(row, 0, w * 4);
                }
            }
            finally { b.UnlockBits(d); }

            bw.Write(new byte[maskSize]);
            bw.Flush();
            return ms.ToArray();
        }
    }
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing

[IcoMaker]::Build((Resolve-Path $Source).Path, (Resolve-Path $SmallDir).Path,
  (Join-Path (Get-Location) $Out), [int[]]@(16, 20, 24, 32, 40, 48, 64, 96, 128), 256)
Get-Item $Out | Select-Object Name, Length
