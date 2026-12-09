using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 给 bootstrap stub（PE）写入图标资源，解决"打出来的 setup.exe 没有图标"。
    ///
    /// 背景：setup.exe = stub(PE) + SCPK overlay；Windows 资源管理器只读 stub 的 PE 资源，
    /// 因此图标必须在 stub 上写，而不是在 overlay 上追加任何东西。
    /// Studio 工程的 applicationIcon（.ico）此前只做 JSON 往返，出包阶段从未消费——本类补上这一环。
    ///
    /// 设计约束：
    /// - net40、零第三方依赖；纯函数 ParseIcon + Win32 UpdateResource patch（仅 Windows）。
    /// - 只作用于调用方给的临时副本（出包链路在签名前 patch，绝不污染用户原始 stub）。
    /// - 任何异常/非 Windows 平台都安全降级：返回 false，调用方继续用原 stub（只是没图标）。
    /// </summary>
    public static class PeIconWriter
    {
        private const ushort ResourceTypeIcon = 3;
        private const ushort ResourceTypeGroupIcon = 14;
        private const ushort ResourceLanguageNeutral = 0;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr BeginUpdateResource(string fileName, bool deleteExistingResources);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateResource(IntPtr hUpdate, ushort resourceType, ushort resourceName,
            ushort language, byte[] data, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EndUpdateResource(IntPtr hUpdate, bool discard);

        /// <summary>单个 ICO 帧解析结果。</summary>
        public sealed class IconImage
        {
            public byte[] Data;
            public byte Width;
            public byte Height;
            public uint BytesInRes;
            public ushort Planes;
            public ushort BitCount;
        }

        /// <summary>ICO 解析结果：逐帧原字节 + 可直接写入 RT_GROUP_ICON 的 GRPICONDIR。</summary>
        public sealed class IconData
        {
            public IconImage[] Images;
            public byte[] GroupBytes;
        }

        /// <summary>
        /// 纯函数：把 .ico 文件字节解析成图标帧 + 组图标资源。
        /// 格式不对（空、非 ICO、帧越界）返回 null，绝不抛——出包链路不能因为图标坏掉而失败。
        /// </summary>
        public static IconData ParseIcon(byte[] ico)
        {
            if (ico == null || ico.Length < 6) return null;
            if (ReadU16(ico, 0) != 0 || ReadU16(ico, 2) != 1) return null; // reserved=0 / type=1(icon)
            int count = ReadU16(ico, 4);
            if (count <= 0 || count > 256 || ico.Length < 6 + count * 16) return null;

            IconImage[] images = new IconImage[count];
            byte[] group = new byte[6 + count * 14];
            WriteU16(group, 0, 0);
            WriteU16(group, 2, 1);
            WriteU16(group, 4, (ushort)count);

            for (int i = 0; i < count; i++)
            {
                int p = 6 + i * 16;
                uint bytesInRes = ReadU32(ico, p + 8);
                uint offset = ReadU32(ico, p + 12);
                if (bytesInRes == 0 || offset > int.MaxValue || bytesInRes > int.MaxValue) return null;
                long end = (long)offset + bytesInRes;
                if (end > ico.Length) return null;

                IconImage img = new IconImage();
                img.Width = ico[p];
                img.Height = ico[p + 1];
                img.Planes = ReadU16(ico, p + 4);
                img.BitCount = ReadU16(ico, p + 6);
                img.BytesInRes = bytesInRes;
                img.Data = new byte[(int)bytesInRes];
                Buffer.BlockCopy(ico, (int)offset, img.Data, 0, (int)bytesInRes);
                images[i] = img;

                int g = 6 + i * 14;
                group[g] = img.Width;
                group[g + 1] = img.Height;
                group[g + 2] = ico[p + 2]; // colorCount
                group[g + 3] = ico[p + 3]; // reserved
                WriteU16(group, g + 4, img.Planes);
                WriteU16(group, g + 6, img.BitCount);
                WriteU32(group, g + 8, bytesInRes);
                WriteU16(group, g + 12, (ushort)(i + 1)); // nID = RT_ICON 资源号
            }

            IconData result = new IconData();
            result.Images = images;
            result.GroupBytes = group;
            return result;
        }

        /// <summary>
        /// 把 .ico 的图标资源写进指定 PE 文件（原地修改）。返回 true=成功。
        /// 只应在临时副本上调用。非 Windows / 失败均返回 false，不抛异常。
        /// </summary>
        public static bool Apply(string pePath, string icoPath)
        {
            if (string.IsNullOrEmpty(icoPath) || !File.Exists(icoPath)) return false;
            return ApplyBytes(pePath, File.ReadAllBytes(icoPath));
        }

        /// <summary>直接以 ICO 字节写入 PE（默认图标走此路，避免外部文件部署）。</summary>
        public static bool ApplyBytes(string pePath, byte[] icoBytes)
        {
            if (string.IsNullOrEmpty(pePath) || !File.Exists(pePath)) return false;
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return false;
            try
            {
                IconData icon = ParseIcon(icoBytes);
                if (icon == null) return false;
                IntPtr h = BeginUpdateResource(pePath, false);
                if (h == IntPtr.Zero) return false;
                bool ok = true;
                for (int i = 0; i < icon.Images.Length; i++)
                {
                    IconImage img = icon.Images[i];
                    if (!UpdateResource(h, ResourceTypeIcon, (ushort)(i + 1),
                        ResourceLanguageNeutral, img.Data, (uint)img.Data.Length))
                    { ok = false; break; }
                }
                if (ok)
                    ok = UpdateResource(h, ResourceTypeGroupIcon, 1,
                        ResourceLanguageNeutral, icon.GroupBytes, (uint)icon.GroupBytes.Length);
                EndUpdateResource(h, !ok);
                return ok;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>从工程图标路径创建已打图标的临时 stub 副本；失败返回 null（调用方保留原 stub）。</summary>
        public static string PrepareIconStub(string stubPath, string iconPath)
        {
            if (string.IsNullOrEmpty(stubPath) || !File.Exists(stubPath)) return null;
            if (string.IsNullOrEmpty(iconPath)) return null;
            try
            {
                string ext = Path.GetExtension(stubPath);
                if (string.IsNullOrEmpty(ext)) ext = ".exe";
                string tmp = Path.Combine(Path.GetTempPath(),
                    "sc-icon-stub-" + Guid.NewGuid().ToString("N") + ext);
                File.Copy(stubPath, tmp, true);
                if (!Apply(tmp, iconPath))
                {
                    try { File.Delete(tmp); } catch { }
                    return null;
                }
                return tmp;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>内置默认图标字节（AppIcon.ico 嵌入资源）；缺失返回 null，调用方安全降级。</summary>
        public static byte[] GetDefaultIcon()
        {
            try
            {
                using (Stream s = typeof(PeIconWriter).Assembly.GetManifestResourceStream("SetupCraft.Pack.AppIcon.ico"))
                {
                    if (s == null) return null;
                    byte[] buf = new byte[s.Length];
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int n = s.Read(buf, read, buf.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read != buf.Length) return null;
                    return buf;
                }
            }
            catch { return null; }
        }

        /// <summary>工程未配置 applicationIcon 时使用内置默认图标打 stub；失败返回 null（原 stub 零改动）。</summary>
        public static string PrepareDefaultIconStub(string stubPath)
        {
            byte[] ico = GetDefaultIcon();
            if (ico == null) return null;
            return PrepareIconStubBytes(stubPath, ico);
        }

        /// <summary>以 ICO 字节写入 PE 临时副本；失败返回 null（调用方保留原 stub）。供品牌图标统一入口使用。</summary>
        public static string PrepareIconStubBytes(string stubPath, byte[] ico)
        {
            if (string.IsNullOrEmpty(stubPath) || !File.Exists(stubPath)) return null;
            try
            {
                string ext = Path.GetExtension(stubPath);
                if (string.IsNullOrEmpty(ext)) ext = ".exe";
                string tmp = Path.Combine(Path.GetTempPath(),
                    "sc-icon-stub-" + Guid.NewGuid().ToString("N") + ext);
                File.Copy(stubPath, tmp, true);
                if (!ApplyBytes(tmp, ico))
                {
                    try { File.Delete(tmp); } catch { }
                    return null;
                }
                return tmp;
            }
            catch { return null; }
        }

        private static ushort ReadU16(byte[] b, int p)
        {
            return (ushort)(b[p] | (b[p + 1] << 8));
        }

        private static uint ReadU32(byte[] b, int p)
        {
            return (uint)(b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24));
        }

        private static void WriteU16(byte[] b, int p, ushort v)
        {
            b[p] = (byte)v;
            b[p + 1] = (byte)(v >> 8);
        }

        private static void WriteU32(byte[] b, int p, uint v)
        {
            b[p] = (byte)v;
            b[p + 1] = (byte)(v >> 8);
            b[p + 2] = (byte)(v >> 16);
            b[p + 3] = (byte)(v >> 24);
        }
    }
}
