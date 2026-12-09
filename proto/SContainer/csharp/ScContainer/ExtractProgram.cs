// sc-extract —— 把容器里的某个区段解出来写到文件，用于跨实现互操作验证。
//
// 用法：sc-extract <setup.exe> <SECTION_NAME> <output-file>
//
// 存在意义：Python 用 zlib（wbits=-15）压缩的区段，必须能被 net40 的
// `DeflateStream` 解开；反过来也一样。这是 net40 压缩选型（docs/07 §7.4）
// 的真实互操作验证——两端的 deflate 变体（裸 DEFLATE vs zlib 包装）
// 差一个字节头就会失败。

using System;
using System.IO;
using System.Text;
using SetupCraft.Sc;

namespace SetupCraft.Tools
{
    public static class ExtractProgram
    {
        public static int Main(string[] args)
        {
            if (args.Length < 3)
            {
                Console.Error.WriteLine("用法：sc-extract <setup.exe> <SECTION_NAME> <output-file>");
                return 2;
            }

            try
            {
                var container = Container.Open(args[0]);
                byte[] data = container.ReadSection(args[1], true);
                File.WriteAllBytes(args[2], data);
                Console.Out.Write(data.Length.ToString());
                return 0;
            }
            catch (ContainerException e)
            {
                Console.Error.WriteLine("容器错误：" + e.Message);
                return 1;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("错误：" + e.Message);
                return 1;
            }
        }
    }
}
