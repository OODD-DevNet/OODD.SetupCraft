using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// v1.3.1：字符串版本号比较与升级策略判定（纯逻辑，net40，零依赖，可单测）。
    /// 三处私有版本比较（OverwritePolicy/SystemRequirementPolicy/MsiPackageBuilder）语义不一，
    /// 此处统一为公开函数，供版本门禁复用。
    /// </summary>
    public static class VersionComparator
    {
        /// <summary>
        /// 比较 a 与 b：a&gt;b 返回正数，a&lt;b 返回负数，相等返回 0；无法判定返回 null。
        /// 规则：按 '.' 拆最多 4 段数字（缺段补 0，非数字段按 0）；数字段比较后，
        /// 有预发布后缀（'-' 之后）的版本低于对应正式版；预发布标签按字符串序。
        /// </summary>
        public static int? Compare(string a, string b)
        {
            int[] va = Parse(a);
            int[] vb = Parse(b);
            if (va == null || vb == null) return null;
            for (int i = 0; i < 4; i++)
            {
                if (va[i] != vb[i]) return va[i] > vb[i] ? 1 : -1;
            }
            bool preA = HasPrerelease(a);
            bool preB = HasPrerelease(b);
            if (preA != preB) return preA ? -1 : 1; // 正式版 &gt; 预发布
            if (preA && preB)
                return ComparePrerelease(GetPrerelease(a), GetPrerelease(b));
            return 0;
        }

        /// <summary>供策略判定复用：解析已装版本为 4 段数字，无法识别返回 null。</summary>
        internal static int[] ParseForPolicy(string s)
        {
            return Parse(s);
        }

        /// <summary>解析为 4 段数字；全串无任何数字返回 null。</summary>
        private static int[] Parse(string s)
        {
            int[] r = new int[4];
            if (string.IsNullOrEmpty(s)) return null;
            string core = s;
            int dash = s.IndexOf('-');
            if (dash > 0) core = s.Substring(0, dash);
            string[] parts = core.Split('.');
            bool any = false;
            for (int i = 0; i < 4; i++)
            {
                int n = 0;
                if (i < parts.Length)
                {
                    int parsed;
                    if (int.TryParse(parts[i], out parsed)) { n = parsed; any = true; }
                }
                r[i] = n;
            }
            return any ? r : null;
        }

        private static bool HasPrerelease(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            int dash = s.IndexOf('-');
            return dash > 0 && dash < s.Length - 1;
        }

        private static string GetPrerelease(string s)
        {
            int dash = s.IndexOf('-');
            return dash > 0 && dash < s.Length - 1 ? s.Substring(dash + 1) : string.Empty;
        }

        /// <summary>预发布标签按 '.' 分段：数字段数值比较，非数字段字符串比较，短序列更小。</summary>
        private static int ComparePrerelease(string a, string b)
        {
            string[] pa = a.Split('.');
            string[] pb = b.Split('.');
            int n = pa.Length < pb.Length ? pa.Length : pb.Length;
            for (int i = 0; i < n; i++)
            {
                int na, nb;
                bool da = int.TryParse(pa[i], out na);
                bool db = int.TryParse(pb[i], out nb);
                int c;
                if (da && db) c = na.CompareTo(nb);
                else c = string.Compare(pa[i], pb[i], StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c > 0 ? 1 : -1;
            }
            if (pa.Length == pb.Length) return 0;
            return pa.Length < pb.Length ? -1 : 1;
        }
    }

    /// <summary>已装版本检测到的决策动作。</summary>
    public enum InstallVersionAction
    {
        Fresh,      // 未安装
        Upgrade,    // 允许升级（装新版本）
        Repair,     // 同版本（v1.3.1 标记为 repair 意图；真正的 repair 形态由 v1.3.3 实现）
        Downgrade,  // 允许降级（仅 force 策略）
        Coexist,    // 多版本共存（装到不同目录）
        Block       // 阻止安装
    }

    /// <summary>升级策略（工程字段 upgradePolicy 的取值，字符串小写）。</summary>
    public static class InstallVersionStrategies
    {
        public const string Upgrade = "upgrade";   // 默认：升级允许 / 同版本 repair / 降级阻止
        public const string Force = "force";       // 任何版本关系都允许覆盖（含降级）
        public const string Coexist = "coexist";   // 已装时建议共存
        public const string Block = "block";       // 已装即阻止

        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return Upgrade;
            if (string.Equals(s, Force, StringComparison.OrdinalIgnoreCase)) return Force;
            if (string.Equals(s, Coexist, StringComparison.OrdinalIgnoreCase)) return Coexist;
            if (string.Equals(s, Block, StringComparison.OrdinalIgnoreCase)) return Block;
            return Upgrade; // 未知值回退默认
        }
    }

    /// <summary>v1.3.1：升级策略判定（纯函数）。installed 为空/非法=未安装。</summary>
    public static class InstallVersionPolicy
    {
        public static InstallVersionAction Evaluate(string strategy, string installed, string incoming)
        {
            string s = InstallVersionStrategies.Normalize(strategy);
            int[] installedParts = VersionComparator.ParseForPolicy(installed);
            if (installedParts == null) return InstallVersionAction.Fresh; // 未装或无法识别已装版本

            if (s == InstallVersionStrategies.Block) return InstallVersionAction.Block;
            if (s == InstallVersionStrategies.Coexist) return InstallVersionAction.Coexist;

            int? cmp = VersionComparator.Compare(incoming, installed);
            if (cmp == null) return InstallVersionAction.Repair; // 已装但无法比较：保守按同版本处理，不误阻断
            if (cmp.Value > 0) return InstallVersionAction.Upgrade;
            if (cmp.Value == 0) return InstallVersionAction.Repair;
            return s == InstallVersionStrategies.Force ? InstallVersionAction.Downgrade : InstallVersionAction.Block;
        }

        /// <summary>决策是否允许继续安装（Block 以外都放行；repair/downgrade/coexist 由上层记意图）。</summary>
        public static bool AllowsInstall(InstallVersionAction action)
        {
            return action != InstallVersionAction.Block;
        }
    }

    /// <summary>已安装应用信息（从卸载清单或注册表 ARP 读到）。</summary>
    public sealed class InstalledAppInfo
    {
        public string Version;
        public string InstallDir;
        /// <summary>来源："uninstallManifest" / "registry" / "" 。</summary>
        public string Source;

        public InstalledAppInfo(string version, string installDir, string source)
        {
            Version = version ?? string.Empty;
            InstallDir = installDir ?? string.Empty;
            Source = source ?? string.Empty;
        }
    }

    /// <summary>
    /// v1.3.1：已装版本检测。优先读安装目录的 setupcraft-uninstall.json（AppVersion/InstallDir），
    /// 其次用注入的注册表查询委托读 ARP DisplayVersion/InstallLocation（测试不碰真实注册表）。
    /// 纯检测逻辑，无副作用，可单测。
    /// </summary>
    public static class InstalledVersionDetector
    {
        public const string UninstallFileName = "setupcraft-uninstall.json";

        /// <summary>
        /// 读取已装版本。registryLookup(key) 返回 "DisplayVersion|InstallLocation"，读不到返回 null。
        /// registryLookup 为 null 时跳过注册表源。
        /// </summary>
        public static InstalledAppInfo Detect(string installDir, Func<string, string> registryLookup, string arpKey)
        {
            // ① 卸载清单（权威：SetupCraft 自己写的）
            if (!string.IsNullOrEmpty(installDir))
            {
                string manifestPath = Path.Combine(installDir, UninstallFileName);
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        string json = File.ReadAllText(manifestPath);
                        UninstallManifest m = UninstallManifest.FromJson(json);
                        if (m != null && !string.IsNullOrEmpty(m.AppVersion))
                            return new InstalledAppInfo(m.AppVersion, string.IsNullOrEmpty(m.InstallDir) ? installDir : m.InstallDir, "uninstallManifest");
                    }
                    catch { /* 坏清单不阻断安装，回落注册表 */ }
                }
            }
            // ② 注册表 ARP（注入委托）
            if (registryLookup != null && !string.IsNullOrEmpty(arpKey))
            {
                try
                {
                    string raw = registryLookup(arpKey);
                    if (!string.IsNullOrEmpty(raw))
                    {
                        string[] parts = raw.Split('|');
                        string ver = parts.Length > 0 ? parts[0] : string.Empty;
                        string dir = parts.Length > 1 ? parts[1] : string.Empty;
                        if (!string.IsNullOrEmpty(ver))
                            return new InstalledAppInfo(ver, dir, "registry");
                    }
                }
                catch { /* 注册表读取失败不阻断安装 */ }
            }
            return null;
        }
    }
}
