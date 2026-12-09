using System;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 工程资源库条目：图片等静态资源直接以 data URI 随 setupcraft.json 往返。
    /// 控件用 Props["Source"]="res:&lt;key&gt;" 引用；出包时展开为 data:image/...;base64。
    /// </summary>
    public sealed class ResourceEntry
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Mime { get; set; }
        public string DataBase64 { get; set; }

        public ResourceEntry()
        {
            Key = string.Empty;
            Name = string.Empty;
            Mime = string.Empty;
            DataBase64 = string.Empty;
        }

        public string ToDataUri()
        {
            if (string.IsNullOrEmpty(DataBase64)) return string.Empty;
            return "data:" + (string.IsNullOrEmpty(Mime) ? "application/octet-stream" : Mime) + ";base64," + DataBase64;
        }

        public static string MimeOf(string path)
        {
            string ext = string.IsNullOrEmpty(path) ? string.Empty : System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".png") return "image/png";
            if (ext == ".jpg" || ext == ".jpeg") return "image/jpeg";
            if (ext == ".gif") return "image/gif";
            if (ext == ".bmp") return "image/bmp";
            if (ext == ".ico") return "image/x-icon";
            // U27-5：常见文本/静态资源
            if (ext == ".txt" || ext == ".md" || ext == ".json" || ext == ".xml" || ext == ".csv" || ext == ".lic" || ext == ".ini")
                return "text/plain; charset=utf-8";
            if (ext == ".html" || ext == ".htm") return "text/html; charset=utf-8";
            return "application/octet-stream";
        }

        public static bool IsSupportedImage(string path)
        {
            string mime = MimeOf(path);
            return mime.StartsWith("image/", StringComparison.Ordinal);
        }

        /// <summary>是否为文本类资源（许可协议 txt、Markdown、JSON 等）。</summary>
        public bool IsText
        {
            get
            {
                string mime = Mime ?? string.Empty;
                return mime.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
                       mime.StartsWith("application/json", StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>把 Base64 内容按 UTF-8 解码为文本，供资源库预览。</summary>
        public string ReadText()
        {
            if (string.IsNullOrEmpty(DataBase64)) return string.Empty;
            try { return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(DataBase64)); }
            catch { return string.Empty; }
        }
    }
}
