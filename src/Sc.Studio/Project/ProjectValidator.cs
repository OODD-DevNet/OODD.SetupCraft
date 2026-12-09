using System;
using System.Collections.Generic;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;

namespace SetupCraft.Studio.Project
{
    /// <summary>一条校验诊断（Error 会阻断出包语义，Warning 仅提示）。</summary>
    public sealed class ValidationIssue
    {
        public string Severity { get; set; }
        public string Location { get; set; }
        public string Message { get; set; }

        public ValidationIssue(string severity, string location, string message)
        {
            Severity = severity; Location = location; Message = message;
        }

        public override string ToString() { return Severity + " [" + Location + "] " + Message; }
    }

    /// <summary>
    /// Studio 工程校验器（零 UI 依赖）：在"构建出包 / sc validate"之前把配置错误变成可执行诊断。
    /// 覆盖：工程身份、页面/元素 Id 与类型、设计坐标、动作类型与参数、组件引用、
    /// 生命周期钩子时机、载荷源存在性、变量占位符拼写。
    /// </summary>
    public static class ProjectValidator
    {
        private static readonly string[] KnownVariables =
        {
            "InstallDir", "InstallPath", "AppName", "AppVersion", "Publisher",
            "Desktop", "StartMenu", "PayloadDir", "WorkDir"
        };

        public static string[] KnownVariableNames() { return (string[])KnownVariables.Clone(); }

        public static List<ValidationIssue> Validate(StudioProject p)
        {
            List<ValidationIssue> issues = new List<ValidationIssue>();
            if (p == null)
            {
                issues.Add(new ValidationIssue("Error", "工程", "工程为空，无法校验"));
                return issues;
            }

            if (string.IsNullOrWhiteSpace(p.AppName)) issues.Add(new ValidationIssue("Error", "工程", "应用名称为空"));
            if (string.IsNullOrWhiteSpace(p.AppVersion)) issues.Add(new ValidationIssue("Error", "工程", "应用版本为空"));
            if (string.IsNullOrWhiteSpace(p.Publisher)) issues.Add(new ValidationIssue("Warning", "工程", "发布者为空"));

            HashSet<string> pageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (p.Pages == null || p.Pages.Count == 0)
                issues.Add(new ValidationIssue("Error", "页面", "工程没有任何页面，向导将无法启动"));
            else
                foreach (PageModel page in p.Pages)
                {
                    string loc = "页面 " + (page == null ? "?" : page.Title);
                    if (page == null) { issues.Add(new ValidationIssue("Error", loc, "页面对象为空")); continue; }
                    if (page.Id == null || !pageIds.Add(page.Id))
                        issues.Add(new ValidationIssue("Error", loc, "页面 Id 为空或重复：" + page.Id));
                    if (!(page.DesignWidth > 0) || !(page.DesignHeight > 0))
                        issues.Add(new ValidationIssue("Error", loc, "设计尺寸必须为正数"));
                    HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (PageElement e in page.Elements)
                    {
                        string eloc = loc + " / " + (e == null ? "?" : e.Id);
                        if (e == null) { issues.Add(new ValidationIssue("Error", eloc, "元素对象为空")); continue; }
                        if (string.IsNullOrEmpty(e.Id) || !ids.Add(e.Id))
                            issues.Add(new ValidationIssue("Error", eloc, "元素 Id 为空或同页重复：" + e.Id));
                        if (!ElementTypes.IsAllowed(e.Type))
                            issues.Add(new ValidationIssue("Error", eloc, "未知元素类型：" + e.Type));
                        if (!Finite(e.X) || !Finite(e.Y) || !Finite(e.Width) || !Finite(e.Height))
                            issues.Add(new ValidationIssue("Error", eloc, "坐标/尺寸不是有限数值"));
                        else if (e.X < -1 || e.Y < -1 || e.X + e.Width > page.DesignWidth + 1 ||
                                 e.Y + e.Height > page.DesignHeight + 1)
                            issues.Add(new ValidationIssue("Warning", eloc, "元素超出设计页边界，安装器上可能被裁切"));
                    }
                    CheckButtonOverlaps(loc, page, issues);
                    foreach (PageHook h in page.Hooks)
                    {
                        if (h == null || string.IsNullOrEmpty(h.Point))
                            issues.Add(new ValidationIssue("Error", loc, "页面钩子时机为空"));
                    }
                }

            HashSet<string> featureIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FeatureModel f in p.Features)
            {
                if (f == null || string.IsNullOrEmpty(f.Id))
                    issues.Add(new ValidationIssue("Error", "组件", "组件 Id 为空"));
                else if (!featureIds.Add(f.Id))
                    issues.Add(new ValidationIssue("Error", "组件", "组件 Id 重复：" + f.Id));
            }

            HashSet<string> actionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (p.Actions == null || p.Actions.Count == 0)
                issues.Add(new ValidationIssue("Warning", "动作", "没有任何安装动作，产物只是空壳安装包"));
            else
                foreach (InstallAction a in p.Actions)
                {
                    string loc = "动作 " + (a == null ? "?" : a.Id);
                    if (a == null) { issues.Add(new ValidationIssue("Error", loc, "动作对象为空")); continue; }
                    if (string.IsNullOrEmpty(a.Id) || !actionIds.Add(a.Id))
                        issues.Add(new ValidationIssue("Error", loc, "动作 Id 为空或重复：" + a.Id));
                    if (!ActionKinds.IsAllowed(a.Kind))
                        issues.Add(new ValidationIssue("Error", loc, "未知动作类型：" + a.Kind));
                    else
                    {
                        ActionParamField[] fields = ActionParamSchema.FieldsFor(a.Kind);
                        foreach (ActionParamField f in fields)
                        {
                            string v;
                            bool hasValue = a.Params.TryGetValue(f.Key, out v) && !string.IsNullOrEmpty(v);
                            if (!hasValue && !f.Optional)
                                issues.Add(new ValidationIssue("Warning", loc, "参数 " + f.Key + "（" + f.Label + "）为空"));
                            else if (hasValue)
                                CheckVariables(loc, v, p, issues);
                        }
                    }
                    if (!string.IsNullOrEmpty(a.Feature) && !featureIds.Contains(a.Feature))
                        issues.Add(new ValidationIssue("Error", loc, "引用了不存在的组件 Id：" + a.Feature));
                }

            HashSet<string> hookIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (HookDef h in p.Hooks)
            {
                string loc = "钩子 " + (h == null ? "?" : h.Id);
                if (h == null) { issues.Add(new ValidationIssue("Error", loc, "钩子对象为空")); continue; }
                if (!HookPoints.IsValid(h.Point))
                    issues.Add(new ValidationIssue("Error", loc, "无效钩子时机：" + h.Point));
                if (string.IsNullOrEmpty(h.Command))
                    issues.Add(new ValidationIssue("Error", loc, "钩子命令为空"));
                else CheckVariables(loc, h.Command, p, issues);
                if (!string.IsNullOrEmpty(h.Id) && !hookIds.Add(h.Id))
                    issues.Add(new ValidationIssue("Warning", loc, "钩子 Id 重复：" + h.Id));
            }

            if (p.PayloadSources == null || p.PayloadSources.Count == 0)
                issues.Add(new ValidationIssue("Warning", "载荷", "未配置任何待打包文件，安装后目标目录为空"));
            else
                foreach (string src in p.PayloadSources)
                {
                    if (string.IsNullOrWhiteSpace(src)) continue;
                    if (!PathIsAbsolute(src))
                        issues.Add(new ValidationIssue("Warning", "载荷", "相对路径在不同机器上含义不稳定：" + src));
                    if (!System.IO.File.Exists(src) && !System.IO.Directory.Exists(src))
                        issues.Add(new ValidationIssue("Error", "载荷", "源不存在：" + src));
                }

            HashSet<string> resourceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (p.Resources != null)
                foreach (ResourceEntry r in p.Resources)
                {
                    if (r == null || string.IsNullOrWhiteSpace(r.Key)) continue;
                    if (!resourceKeys.Add(r.Key))
                        issues.Add(new ValidationIssue("Error", "资源库", "资源 Key 重复：" + r.Key));
                    if (string.IsNullOrEmpty(r.DataBase64))
                        issues.Add(new ValidationIssue("Error", "资源库", "资源没有内容：" + r.Key));
                }
            foreach (PageModel page in p.Pages)
                if (page != null && page.Elements != null)
                    foreach (PageElement el in page.Elements)
                    {
                        if (el == null || el.Props == null) continue;
                        string source;
                        if (!el.Props.TryGetValue("Source", out source) || !ResourceLibrary.IsReference(source)) continue;
                        string key = source.Substring(ResourceLibrary.Prefix.Length).Trim();
                        if (!resourceKeys.Contains(key))
                            issues.Add(new ValidationIssue("Error", "资源库", "元素 " + el.Id + " 引用了不存在的资源：" + key));
                    }

            return issues;
        }

        private static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        /// <summary>
        /// 可见 Button 互相覆盖会让后画的按钮吞掉前者的命中测试（用户截图：上一步/立即安装叠在一起）。
        /// Cards/Labels 允许叠底纹，按钮不参与这种设计，故只检查 Button。
        /// </summary>
        private static void CheckButtonOverlaps(string loc, PageModel page, List<ValidationIssue> issues)
        {
            List<PageElement> buttons = new List<PageElement>();
            foreach (PageElement e in page.Elements)
                if (e != null && e.IsVisible && e.IsEnabled &&
                    string.Equals(e.Type, ElementTypes.Button, StringComparison.Ordinal))
                    buttons.Add(e);
            for (int i = 0; i < buttons.Count; i++)
                for (int j = i + 1; j < buttons.Count; j++)
                {
                    PageElement a = buttons[i], b = buttons[j];
                    if (!Finite(a.X) || !Finite(a.Y) || !Finite(a.Width) || !Finite(a.Height) ||
                        !Finite(b.X) || !Finite(b.Y) || !Finite(b.Width) || !Finite(b.Height)) continue;
                    double left = Math.Max(a.X, b.X);
                    double right = Math.Min(a.X + a.Width, b.X + b.Width);
                    double top = Math.Max(a.Y, b.Y);
                    double bottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
                    if (right - left > 1 && bottom - top > 1)
                        issues.Add(new ValidationIssue("Error", loc,
                            "按钮区域重叠：" + a.Id + " 与 " + b.Id + "（后绘制者会吞掉前者的点击）"));
                }
        }

        private static bool PathIsAbsolute(string path)
        {
            try { return System.IO.Path.IsPathRooted(path); }
            catch (Exception) { return false; }
        }

        private static void CheckVariables(string loc, string text, StudioProject p, List<ValidationIssue> issues)
        {
            if (string.IsNullOrEmpty(text)) return;
            int i = 0;
            while ((i = text.IndexOf('{', i)) >= 0)
            {
                int end = text.IndexOf('}', i + 1);
                if (end < 0) break;
                string name = text.Substring(i + 1, end - i - 1);
                i = end + 1;
                if (name.Length == 0) continue;
                if (p.Variables.ContainsKey(name)) continue;
                bool known = false;
                foreach (string k in KnownVariables)
                    if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
                if (!known)
                    issues.Add(new ValidationIssue("Warning", loc, "变量 {" + name + "} 未在工程变量表中定义"));
            }
        }

        public static int ErrorCount(List<ValidationIssue> issues)
        {
            int n = 0;
            foreach (ValidationIssue i in issues) if (i.Severity == "Error") n++;
            return n;
        }
    }
}
