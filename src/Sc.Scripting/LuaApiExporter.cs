using System;
using System.Collections.Generic;
using System.Text;

namespace SetupCraft.Scripting
{
    /// <summary>
    /// U5：从 LuaApiRegistry 单一真源生成 Markdown API 手册（仿 ActionParamsExporter 范式）。
    /// 确定性输出，供 sc lua.api 与随包文档使用，代码/文档零漂移。
    /// </summary>
    public static class LuaApiExporter
    {
        public static string Build()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# SetupCraft Lua API 速查（自动生成，勿手工编辑）");
            sb.AppendLine();
            sb.AppendLine("> 来源：`LuaApiRegistry` 单一真源；命令：`sc lua.api`。");
            sb.AppendLine("> 全部 API 运行在 MoonSharp 软沙箱（io/os/package/debug 已裁剪），带超时/内存护栏，异常一律吞回安全默认值。");
            sb.AppendLine();
            string lastCat = null;
            foreach (LuaApiDescriptor d in LuaApiRegistry.All())
            {
                if (!string.Equals(lastCat, d.Category, StringComparison.Ordinal))
                {
                    lastCat = d.Category;
                    sb.AppendLine("## " + d.Category);
                    sb.AppendLine();
                    sb.AppendLine("| API | 签名 | 说明 | 副作用 |");
                    sb.AppendLine("|---|---|---|---|");
                }
                sb.AppendLine("| " + d.Name + " | `" + d.Signature + "` | " + d.Description + " | " + d.SideEffect + " |");
            }
            sb.AppendLine();
            sb.AppendLine("## 示例");
            sb.AppendLine();
            foreach (LuaApiDescriptor d in LuaApiRegistry.All())
                if (!string.IsNullOrEmpty(d.Example))
                    sb.AppendLine("- `" + d.Example + "`");
            sb.AppendLine();
            sb.AppendLine("共 " + LuaApiRegistry.Count + " 项 API。新增 API 请在 `LuaApiRegistry` 注册，本文档自动同步。");
            return sb.ToString();
        }
    }
}
