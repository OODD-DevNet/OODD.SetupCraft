// 统一入口分派器。
//
// net40 没有「一个 exe 多个入口」的做法，所以用子命令分派：
//     sc-inspect inspect <setup.exe>
//     sc-inspect extract <setup.exe> <SECTION> <out-file>
//
// 保留无子命令的旧行为（直接 inspect），方便手工使用。

using System;

namespace SetupCraft.Tools
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine("用法：sc-inspect inspect <setup.exe>");
                Console.Error.WriteLine("      sc-inspect extract <setup.exe> <SECTION_NAME> <output-file>");
                return 2;
            }

            string cmd = args[0];
            string[] rest = new string[args.Length - 1];
            Array.Copy(args, 1, rest, 0, rest.Length);

            switch (cmd)
            {
                case "inspect":
                    return InspectProgram.Main(rest);
                case "extract":
                    return ExtractProgram.Main(rest);
                default:
                    // 兼容：直接给文件路径
                    return InspectProgram.Main(args);
            }
        }
    }
}
