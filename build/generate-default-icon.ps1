# Regenerates src/Sc.Pack/AppIcon.ico (embedded default setup.exe icon).
# Pure GDI+ raster -> classic BMP-format ICO (works on all Windows versions, no PNG-in-ICO dependency).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing, System.Windows.Forms -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;

public static class DefaultIconBuilder
{
    [StructLayout(LayoutKind.Sequential, Pack=1)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth; public int biHeight;
        public ushort biPlanes; public ushort biBitCount; public uint biCompression;
        public uint biSizeImage; public int biXPelsPerMeter; public int biYPelsPerMeter;
        public uint biClrUsed; public uint biClrImportant;
    }

    private static byte[] Render(int size)
    {
        using (Bitmap bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int pad = Math.Max(1, size / 24);
            int r = Math.Max(2, size / 5);
            Rectangle box = new Rectangle(pad, pad, size - 2 * pad, size - 2 * pad);
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddArc(box.X, box.Y, r, r, 180, 90);
                path.AddArc(box.Right - r, box.Y, r, r, 270, 90);
                path.AddArc(box.Right - r, box.Bottom - r, r, r, 0, 90);
                path.AddArc(box.X, box.Bottom - r, r, r, 90, 90);
                path.CloseFigure();
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(255, 37, 99, 235)))
                    g.FillPath(brush, path);
            }
            using (Font font = new Font("Segoe UI", size * 0.66f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                RectangleF textBox = new RectangleF(box.X, box.Y - size * 0.04f, box.Width, box.Height);
                g.DrawString("S", font, Brushes.White, textBox, sf);
            }
            // small installer-arrow accent
            int ax = box.Right - r - size / 8, ay = box.Bottom - r - size / 8;
            using (SolidBrush w = new SolidBrush(Color.FromArgb(255, 255, 255, 255)))
            {
                g.FillRectangle(w, ax - size / 12, ay - size / 16, size / 6, size / 4);
                PointF[] tri = new PointF[] {
                    new PointF(ax - size / 5, ay + size / 12),
                    new PointF(ax + size / 5, ay + size / 12),
                    new PointF(ax, ay + size / 3)
                };
                g.FillPolygon(w, tri);
            }

            int maskStride = ((size + 31) / 32) * 4;
            int imageBytes = Marshal.SizeOf(typeof(BITMAPINFOHEADER)) + size * size * 4 + maskStride * size;
            byte[] result = new byte[imageBytes];
            using (MemoryStream ms = new MemoryStream(result, true))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                BITMAPINFOHEADER h = new BITMAPINFOHEADER();
                h.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                h.biWidth = size; h.biHeight = size * 2;
                h.biPlanes = 1; h.biBitCount = 32; h.biCompression = 0;
                h.biSizeImage = (uint)(size * size * 4 + maskStride * size);
                byte[] hs = new byte[Marshal.SizeOf(typeof(BITMAPINFOHEADER))];
                IntPtr hp = Marshal.AllocHGlobal(hs.Length);
                try { Marshal.StructureToPtr(h, hp, false); Marshal.Copy(hp, hs, 0, hs.Length); }
                finally { Marshal.FreeHGlobal(hp); }
                bw.Write(hs);

                System.Drawing.Imaging.BitmapData data = bmp.LockBits(
                    new Rectangle(0, 0, size, size),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    byte[] row = new byte[size * 4];
                    for (int y = size - 1; y >= 0; y--)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        for (int x = 0; x < size; x++)
                        {
                            byte b = row[x * 4], gg = row[x * 4 + 1], rr = row[x * 4 + 2], a = row[x * 4 + 3];
                            bw.Write(b); bw.Write(gg); bw.Write(rr); bw.Write(a);
                        }
                    }
                }
                finally { bmp.UnlockBits(data); }
                for (int i = 0; i < maskStride * size; i++) bw.Write((byte)0);
            }
            return result;
        }
    }

    public static void Generate(string path)
    {
        int[] sizes = new int[] { 64, 48, 32, 16 };
        byte[][] images = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++) images[i] = Render(sizes[i]);
        int offset = 6 + 16 * sizes.Length;
        using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((ushort)1); w.Write((ushort)32);
                w.Write((uint)images[i].Length); w.Write((uint)offset);
                offset += images[i].Length;
            }
            for (int i = 0; i < sizes.Length; i++) w.Write(images[i]);
        }
    }
}
'@
$out = Join-Path $PSScriptRoot '..\src\Sc.Pack\AppIcon.ico'
[DefaultIconBuilder]::Generate($out)
Write-Output ('DEFAULT_ICON=' + $out + ' BYTES=' + (Get-Item $out).Length)
