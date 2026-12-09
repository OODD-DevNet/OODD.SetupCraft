using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 给 bootstrap stub（PE）写 VERSIONINFO 资源，解决 UAC 弹窗显示
    /// "SetupCraft.Bootstrap" 而不是产品中文名的问题。
    ///
    /// 与 PeIconWriter 同一条出包链：只作用于临时副本，签名前完成；
    /// 非 Windows / 任何异常都安全降级（返回 false），绝不阻断出包。
    /// net40、零第三方依赖；BuildVersionResource 为纯函数便于单测。
    /// </summary>
    public static class PeVersionWriter
    {
        private const ushort ResourceTypeVersion = 16;
        private const ushort ResourceLanguageNeutral = 0;
        private const uint FixedSignature = 0xFEEF04BD;
        private const uint FixedStructVersion = 0x00010000;
        private const uint FileOsWin32Nt = 0x00040004;
        private const uint FileTypeApp = 0x00000001;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr BeginUpdateResource(string fileName, bool deleteExistingResources);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateResource(IntPtr hUpdate, ushort resourceType, ushort resourceName,
            ushort language, byte[] data, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EndUpdateResource(IntPtr hUpdate, bool discard);

        /// <summary>仅复制 stub 到临时文件（图标/版本两个 patch 共用一份副本）。</summary>
        public static string PrepareTempStub(string stubPath)
        {
            if (string.IsNullOrEmpty(stubPath) || !File.Exists(stubPath)) return null;
            try
            {
                string ext = Path.GetExtension(stubPath);
                if (string.IsNullOrEmpty(ext)) ext = ".exe";
                string tmp = Path.Combine(Path.GetTempPath(),
                    "sc-ver-stub-" + Guid.NewGuid().ToString("N") + ext);
                File.Copy(stubPath, tmp, true);
                return tmp;
            }
            catch { return null; }
        }

        /// <summary>把 VERSIONINFO 写进 PE（原地修改），返回 true=成功。</summary>
        public static bool Apply(string pePath, string company, string description,
                                 string productName, string version)
        {
            if (string.IsNullOrEmpty(pePath) || !File.Exists(pePath)) return false;
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return false;
            try
            {
                byte[] res = BuildVersionResource(company, description, productName, version);
                IntPtr h = BeginUpdateResource(pePath, false);
                if (h == IntPtr.Zero) return false;
                bool ok = UpdateResource(h, ResourceTypeVersion, 1, ResourceLanguageNeutral,
                    res, (uint)res.Length);
                EndUpdateResource(h, !ok);
                return ok;
            }
            catch { return false; }
        }

        /// <summary>
        /// 纯函数：构造 VS_VERSIONINFO（VS_FIXEDFILEINFO + StringFileInfo/040904B0）。
        /// 所有块长度与 4 字节对齐由 Block() 统一回填，避免手写偏移错位。
        /// </summary>
        public static byte[] BuildVersionResource(string company, string description,
                                                  string productName, string version)
        {
            int ma, mi, bu, rv;
            ParseVersion(version, out ma, out mi, out bu, out rv);
            uint ms = (uint)((ma & 0xFFFF) << 16 | (mi & 0xFFFF));
            uint ls = (uint)((bu & 0xFFFF) << 16 | (rv & 0xFFFF));

            byte[] fixedInfo = new byte[52];
            using (MemoryStream msFixed = new MemoryStream(fixedInfo, true))
            using (BinaryWriter w = new BinaryWriter(msFixed))
            {
                w.Write(FixedSignature);
                w.Write(FixedStructVersion);
                w.Write(ms); w.Write(ls);   // FileVersion
                w.Write(ms); w.Write(ls);   // ProductVersion
                w.Write(0x3Fu);             // dwFileFlagsMask
                w.Write(0u);                // dwFileFlags
                w.Write(FileOsWin32Nt);
                w.Write(FileTypeApp);
                w.Write(0u);                // dwFileSubtype
                w.Write(0u);                // dwFileDateMS
                w.Write(0u);                // dwFileDateLS
            }

            byte[] table = Block(1, 0, "040904B0", new byte[0],
                StringBlock("CompanyName", company),
                StringBlock("FileDescription", description),
                StringBlock("FileVersion", version),
                StringBlock("InternalName", "setup"),
                StringBlock("LegalCopyright", "Copyright (C) " + (company ?? string.Empty)),
                StringBlock("OriginalFilename", "setup.exe"),
                StringBlock("ProductName", productName),
                StringBlock("ProductVersion", version));
            byte[] stringFileInfo = Block(1, 0, "StringFileInfo", new byte[0], table);
            return Block(0, (ushort)fixedInfo.Length, "VS_VERSION_INFO", fixedInfo, stringFileInfo);
        }

        private static byte[] StringBlock(string key, string value)
        {
            string v = value ?? string.Empty;
            byte[] text = Encoding.Unicode.GetBytes(v + "\0");
            return Block(1, (ushort)text.Length, key, text);
        }

        /// <summary>按 4 字节对齐构造一个 VERSIONINFO 块，并回填 wLength。</summary>
        private static byte[] Block(ushort type, ushort valueLength, string key, byte[] value,
                                    params byte[][] children)
        {
            byte[] keyBytes = Encoding.Unicode.GetBytes((key ?? string.Empty) + "\0");
            int header = 6;
            int keyPad = (4 - ((header + keyBytes.Length) % 4)) % 4;
            int valuePad = (value.Length % 4 == 0) ? 0 : 4 - (value.Length % 4);
            int total = header + keyBytes.Length + keyPad + value.Length + valuePad;
            for (int i = 0; i < children.Length; i++) total += children[i].Length;

            byte[] result = new byte[total];
            WriteU16(result, 0, (ushort)total);
            WriteU16(result, 2, valueLength);
            WriteU16(result, 4, type);
            Buffer.BlockCopy(keyBytes, 0, result, 6, keyBytes.Length);
            int p = 6 + keyBytes.Length + keyPad;
            Buffer.BlockCopy(value, 0, result, p, value.Length);
            p += value.Length + valuePad;
            for (int i = 0; i < children.Length; i++)
            {
                Buffer.BlockCopy(children[i], 0, result, p, children[i].Length);
                p += children[i].Length;
            }
            return result;
        }

        private static void ParseVersion(string version, out int ma, out int mi, out int bu, out int rv)
        {
            ma = mi = bu = rv = 0;
            if (string.IsNullOrEmpty(version)) return;
            string[] parts = version.Split('.');
            int[] vals = new int[4];
            for (int i = 0; i < parts.Length && i < 4; i++)
            {
                int v;
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 0) v = 0;
                vals[i] = v > 0xFFFF ? 0xFFFF : v;
            }
            ma = vals[0]; mi = vals[1]; bu = vals[2]; rv = vals[3];
        }

        private static void WriteU16(byte[] b, int p, ushort v)
        {
            b[p] = (byte)v;
            b[p + 1] = (byte)(v >> 8);
        }
    }
}
