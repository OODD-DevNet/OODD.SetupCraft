using System;
using System.Collections.Generic;

namespace SetupCraft.Studio.Project
{
    /// <summary>属性面板变量下拉的统一候选集：内建变量 + 工程变量 + 许可文本。</summary>
    public static class VariableCatalog
    {
        public static string[] Names(StudioProject project)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string builtin in ProjectValidator.KnownVariableNames()) names.Add(builtin);
            names.Add("LicenseText");
            if (project != null && project.Variables != null)
                foreach (string key in project.Variables.Keys)
                    if (!string.IsNullOrWhiteSpace(key)) names.Add(key);

            List<string> result = new List<string>(names);
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result.ToArray();
        }
    }
}
