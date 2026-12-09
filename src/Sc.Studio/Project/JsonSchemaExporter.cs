using System;
using System.Text;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// setupcraft.json 的 draft-07 JSON Schema 导出（Issue #36）。供 IDE 自动补全/校验与 AI 生成工程。
    /// 用 Core 的确定性输出（键顺序固定），生成标准 JSON Schema 文本。net40 / C#5。
    /// </summary>
    public static class JsonSchemaExporter
    {
        public const string SchemaVersion = "http://json-schema.org/draft-07/schema#";

        public static string Build()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"$schema\": \"" + SchemaVersion + "\",\n");
            sb.Append("  \"$id\": \"https://oodd.local/setupcraft.schema.json\",\n");
            sb.Append("  \"title\": \"SetupCraft Project\",\n");
            sb.Append("  \"type\": \"object\",\n");
            sb.Append("  \"required\": [\"schemaVersion\", \"project\", \"pages\", \"actions\"],\n");
            sb.Append("  \"properties\": {\n");

            sb.Append("    \"schemaVersion\": { \"type\": \"integer\", \"default\": 1, \"minimum\": 1 },\n");
            AppendProject(sb);
            AppendTheme(sb);
            AppendStringMap(sb, "variables", "工程变量默认值");
            AppendStringMap(sb, "i18n", "多语言整句表（语种 → 原文 → 译文）");
            AppendArray(sb, "pages", "视觉页面（PAGES）", "object");
            AppendArray(sb, "actions", "安装动作（MANIFEST）", "object");
            AppendArray(sb, "features", "组件定义", "object");
            AppendArray(sb, "hooks", "生命周期钩子", "object");
            AppendStringArray(sb, "payloadSources", "待打包文件/目录绝对路径");
            AppendStringArray(sb, "payloadInclude", "载荷 include glob 规则（Issue #33）");
            AppendStringArray(sb, "payloadExclude", "载荷 exclude glob 规则（Issue #33）");
            AppendArray(sb, "scripts", "Lua 脚本文档", "object");
            AppendArray(sb, "resources", "工程资源库（图片等静态资源，data URI 自包含）", "object");
            // 最后一项无尾逗号
            sb.Length = sb.Length - 2;
            sb.Append("\n  }\n}\n");
            return sb.ToString();
        }

        private static void AppendProject(StringBuilder sb)
        {
            sb.Append("    \"project\": {\n      \"type\": \"object\",\n      \"required\": [\"appName\", \"appVersion\"],\n      \"properties\": {\n");
            sb.Append("        \"appName\": { \"type\": \"string\" },\n");
            sb.Append("        \"appVersion\": { \"type\": \"string\" },\n");
            sb.Append("        \"publisher\": { \"type\": \"string\" },\n");
            sb.Append("        \"installDirHint\": { \"type\": \"string\" },\n");
            sb.Append("        \"appendDirNameOnBrowse\": { \"type\": \"boolean\", \"default\": true, \"description\": \"选择父目录后是否自动追加默认目录名(installDirHint)作为最终安装目录；关闭后选到的目录原样使用\" },\n");
            sb.Append("        \"createShortcut\": { \"type\": \"boolean\", \"default\": true },\n");
            sb.Append("        \"createUninstaller\": { \"type\": \"boolean\", \"default\": true },\n");
            sb.Append("        \"upgradePolicy\": { \"type\": \"string\", \"enum\": [\"upgrade\", \"force\", \"coexist\", \"block\"], \"default\": \"upgrade\", \"description\": \"v1.3.1 升级策略：升级允许/降级阻止/同版本repair/共存/阻止\" },\n");
            sb.Append("        \"elevationMode\": { \"type\": \"string\", \"enum\": [\"asInvoker\", \"highestAvailable\", \"requireAdministrator\"], \"default\": \"requireAdministrator\" },\n");
            sb.Append("        \"signCertPath\": { \"type\": \"string\" },\n");
            sb.Append("        \"signPassword\": { \"type\": \"string\", \"description\": \"明文或 %ENV_VAR% / @keyfile 引用\" },\n");
            sb.Append("        \"signTimestampUrl\": { \"type\": \"string\" },\n");
            sb.Append("        \"signDualSign\": { \"type\": \"boolean\", \"default\": false, \"description\": \"v1.2.5 双签名：SHA1 主签 + SHA256 /as 追加兼容旧系统\" },\n");
            sb.Append("        \"signVerifyAfter\": { \"type\": \"boolean\", \"default\": true, \"description\": \"v1.2.5 签名后 verify /pa 完整性自检，失败即构建失败\" },\n");
            sb.Append("        \"outputFileName\": { \"type\": \"string\", \"description\": \"产物名模板，可含 {AppName}/{AppVersion}\" }\n");
            sb.Append("      }\n    },\n");
        }

        private static void AppendTheme(StringBuilder sb)
        {
            sb.Append("    \"theme\": {\n      \"type\": \"object\",\n      \"properties\": {\n");
            sb.Append("        \"preset\": { \"type\": \"string\", \"default\": \"Light\" }\n");
            sb.Append("      }\n    },\n");
        }

        private static void AppendStringMap(StringBuilder sb, string name, string desc)
        {
            sb.Append("    \"" + name + "\": { \"type\": \"object\", \"description\": \"" + desc + "\", \"additionalProperties\": { \"type\": \"string\" } },\n");
        }

        private static void AppendStringArray(StringBuilder sb, string name, string desc)
        {
            sb.Append("    \"" + name + "\": { \"type\": \"array\", \"description\": \"" + desc + "\", \"items\": { \"type\": \"string\" } },\n");
        }

        private static void AppendArray(StringBuilder sb, string name, string desc, string itemType)
        {
            sb.Append("    \"" + name + "\": { \"type\": \"array\", \"description\": \"" + desc + "\", \"items\": { \"type\": \"" + itemType + "\" } },\n");
        }
    }
}
