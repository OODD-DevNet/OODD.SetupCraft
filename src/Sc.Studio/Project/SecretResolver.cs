using System;
using System.IO;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 签名密码安全引用（Issue #35）：工程文件里的 signPassword 支持三种写法——
    ///   %ENV_VAR%       从环境变量读取
    ///   @keyfile        从独立密钥文件读取（首行，密钥文件可加入 .gitignore）
    ///   其它/空          原样作为明文（兼容旧工程，零回归）
    /// 解析出的真实密码只在构建期内存使用，绝不回写工程。net40 / C#5。
    /// </summary>
    public static class SecretResolver
    {
        /// <summary>解析密码引用。找不到环境变量/密钥文件时抛清晰异常（不用空密码静默签名）。</summary>
        public static string Resolve(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return string.Empty;
            string s = spec.Trim();
            if (s.Length >= 3 && s.StartsWith("%", StringComparison.Ordinal) && s.EndsWith("%", StringComparison.Ordinal))
            {
                string var = s.Substring(1, s.Length - 2);
                string val = Environment.GetEnvironmentVariable(var);
                if (val == null)
                    throw new InvalidOperationException("签名密码引用了环境变量 %" + var + "%，但该环境变量未设置。");
                return val;
            }
            if (s.StartsWith("@", StringComparison.Ordinal) && s.Length > 1)
            {
                string path = s.Substring(1);
                if (!File.Exists(path))
                    throw new InvalidOperationException("签名密码引用了密钥文件 @" + path + "，但文件不存在。");
                string text = File.ReadAllText(path).TrimEnd('\r', '\n');
                return text;
            }
            return spec; // 明文（旧行为）
        }

        /// <summary>判断是否为引用语法（供设置面板决定用 PasswordBox / 提示）。</summary>
        public static bool IsReference(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return false;
            string s = spec.Trim();
            return (s.Length >= 3 && s.StartsWith("%", StringComparison.Ordinal) && s.EndsWith("%", StringComparison.Ordinal))
                || (s.StartsWith("@", StringComparison.Ordinal) && s.Length > 1);
        }
    }
}
