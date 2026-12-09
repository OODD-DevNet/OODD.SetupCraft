using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SetupCraft.Launcher.Wpf
{
    /// <summary>
    /// 任务栏/Alt-Tab 图标加载：优先用 setup.exe 的 PE 图标（工程配置的品牌图标），
    /// 失败才回退启动器内嵌默认图标。绝不让默认蓝色 S 覆盖用户配置。
    /// </summary>
    public static class WindowIconLoader
    {
        public static ImageSource Load(Assembly fallbackAssembly, string packagePath)
        {
            ImageSource custom = TryLoadFromFile(packagePath);
            if (custom != null) return custom;
            return LoadEmbeddedFallback(fallbackAssembly);
        }

        public static ImageSource TryLoadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            try
            {
                using (Icon icon = Icon.ExtractAssociatedIcon(Path.GetFullPath(path)))
                {
                    if (icon == null) return null;
                    using (Bitmap bitmap = icon.ToBitmap())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        bitmap.Save(ms, ImageFormat.Png);
                        ms.Position = 0;
                        BitmapImage image = new BitmapImage();
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.StreamSource = ms;
                        image.EndInit();
                        if (image.CanFreeze) image.Freeze();
                        return image;
                    }
                }
            }
            catch { return null; }
        }

        public static ImageSource LoadEmbeddedFallback(Assembly assembly)
        {
            if (assembly == null) return null;
            try
            {
                string resName = null;
                foreach (string name in assembly.GetManifestResourceNames())
                    if (name.EndsWith("AppIcon.ico", StringComparison.OrdinalIgnoreCase)) { resName = name; break; }
                if (resName == null) return null;
                using (Stream stream = assembly.GetManifestResourceStream(resName))
                {
                    if (stream == null) return null;
                    BitmapImage image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    if (image.CanFreeze) image.Freeze();
                    return image;
                }
            }
            catch { return null; }
        }
    }
}
