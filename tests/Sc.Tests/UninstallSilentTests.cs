using System;
using System.Reflection;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v1.1 真机可信：卸载器 /S 静默模式与退出码（S05 卸载场景自动化前提）。
    /// Program 是 internal 静态类，方法为 private static，用反射白盒调用纯参数解析逻辑。
    /// </summary>
    public class UninstallSilentTests
    {
        private static Type ProgramType()
        {
            Assembly asm = Assembly.Load("uninstall");
            return asm.GetType("SetupCraft.Uninstaller.Program", true);
        }

        private static object Invoke(string method, object[] args)
        {
            MethodInfo m = ProgramType().GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(m);
            return m.Invoke(null, args);
        }

        [Fact]
        public void ContainsSilent_识别各写法的S开关()
        {
            Assert.True((bool)Invoke("ContainsSilent", new object[] { new string[] { "/S" } }));
            Assert.True((bool)Invoke("ContainsSilent", new object[] { new string[] { "-s" } }));
            Assert.True((bool)Invoke("ContainsSilent", new object[] { new string[] { @"C:\app", "/S" } }));
            Assert.False((bool)Invoke("ContainsSilent", new object[] { new string[] { @"C:\app" } }));
            Assert.False((bool)Invoke("ContainsSilent", new object[] { new string[0] }));
            Assert.False((bool)Invoke("ContainsSilent", new object[] { null }));
        }

        [Fact]
        public void ResolveDir_跳过开关取第一个非开关参数()
        {
            string dir = (string)Invoke("ResolveDir", new object[] { new string[] { "/S", @"C:\Program Files\App" } });
            Assert.Equal(@"C:\Program Files\App", dir);

            dir = (string)Invoke("ResolveDir", new object[] { new string[] { @"D:\App", "/S" } });
            Assert.Equal(@"D:\App", dir);

            // 无参数时回退 exe 目录（非空字符串即可，不依赖具体路径）
            dir = (string)Invoke("ResolveDir", new object[] { new string[0] });
            Assert.False(string.IsNullOrEmpty(dir));
        }

        [Fact]
        public void Main_返回int_而非void()
        {
            MethodInfo m = ProgramType().GetMethod("Main", BindingFlags.Static | BindingFlags.Public);
            Assert.NotNull(m);
            Assert.Equal(typeof(int), m.ReturnType);
        }

        [Fact]
        public void FailureLine_写细分错误码_1201与1202()
        {
            // v1.1.5：卸载失败行走统一 [时间][级别][步骤Id][错误码] 格式，细分码可检索。
            object line1201 = Invoke("FailureLine", new object[] { "卸载清单为空", 1201 });
            object line1202 = Invoke("FailureLine", new object[] { "卸载前钩子失败", 1202 });
            string s1 = (string)line1201;
            string s2 = (string)line1202;
            Assert.Contains("[ERROR][uninstall][1201]", s1);
            Assert.StartsWith("[", s1); // 统一格式以 [时间] 开头
            Assert.Contains("[卸载清单为空]", s1); // Describe 文案作为结构尾段
            Assert.Contains("[ERROR][uninstall][1202]", s2);
            Assert.Contains("卸载前钩子失败", s2);
        }
    }
}
