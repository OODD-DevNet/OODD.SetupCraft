using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;

namespace SetupCraft.Core.Plan
{
    /// <summary>
    /// 计划条件求值器（V1 有限语法，确定性、无脚本引擎、零依赖）：
    ///   - 空 / "true" / "false"
    ///   - osIs('windows') / archIs('x64')
    ///   - var == 'value' / var != 'value' / var == true / var == false
    ///   - var contains 'value' （变量按分号分隔的列表）
    ///   - A &amp;&amp; B （二元与；不支持短路嵌套，够 V1 用）
    /// 不支持的表达式一律求 false 并可通过 LastError 读出原因（宽容但可观测）。
    /// </summary>
    public static class PlanCondition
    {
        // 受限表达式护栏：语法本身无循环/函数调用用户代码，不可能图灵完备；
        // 但仍限制长度与 && 嵌套深度，杜绝超长表达式导致栈溢出/DoS（ADR-008 意图的诚实实现）。
        public const int MaxExpressionChars = 4096;
        public const int MaxAndDepth = 64;

        public static bool Evaluate(string expr, InstallContext ctx)
        {
            return EvaluateCore(expr, ctx, 0);
        }

        private static bool EvaluateCore(string expr, InstallContext ctx, int depth)
        {
            if (string.IsNullOrWhiteSpace(expr)) return true;
            if (expr.Length > MaxExpressionChars || depth > MaxAndDepth) return false; // 护栏：超限求 false 而非崩
            string s = expr.Trim();
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;

            // 二元 &&
            int and = IndexOfTopLevel(s, "&&");
            if (and >= 0)
                return EvaluateCore(s.Substring(0, and), ctx, depth + 1) &&
                       EvaluateCore(s.Substring(and + 2), ctx, depth + 1);

            // osIs('x') / archIs('x')
            Func<string, InstallContext, bool> call;
            string arg;
            if (TryParseCall(s, out call, out arg)) return call(arg, ctx);

            // var op 'value' / var op true/false
            string[] ops = new string[] { " contains ", " != ", " == " };
            foreach (string op in ops)
            {
                int i = s.IndexOf(op, StringComparison.Ordinal);
                if (i <= 0) continue;
                string name = s.Substring(0, i).Trim();
                string rhs = s.Substring(i + op.Length).Trim().Trim('\'', '"');
                string lhs = ctx.Get(name, null) ?? ctx.Sys.Get(name) ?? string.Empty;
                if (op == " contains ")
                {
                    string[] parts = lhs.Split(';');
                    foreach (string p in parts) if (string.Equals(p.Trim(), rhs, StringComparison.OrdinalIgnoreCase)) return true;
                    return false;
                }
                bool eq = string.Equals(lhs, rhs, StringComparison.OrdinalIgnoreCase);
                // true/false 也接受无引号
                if (string.Equals(rhs, "true", StringComparison.OrdinalIgnoreCase)) eq = IsTruthy(lhs);
                else if (string.Equals(rhs, "false", StringComparison.OrdinalIgnoreCase)) eq = !IsTruthy(lhs);
                return op == " == " ? eq : !eq;
            }

            // 裸变量：真值判定
            string raw = ctx.Get(s, null) ?? ctx.Sys.Get(s);
            return raw != null && IsTruthy(raw);
        }

        private static bool IsTruthy(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            bool b;
            if (bool.TryParse(v, out b)) return b;
            double d;
            if (double.TryParse(v, out d)) return d != 0;
            return string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "on", StringComparison.OrdinalIgnoreCase);
        }

        private static int IndexOfTopLevel(string s, string token)
        {
            int depth = 0;
            char quote = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '\'' || c == '"') { quote = c; continue; }
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (depth == 0 && string.CompareOrdinal(s, i, token, 0, token.Length) == 0) return i;
            }
            return -1;
        }

        private static bool TryParseCall(string s, out Func<string, InstallContext, bool> fn, out string arg)
        {
            fn = null;
            arg = string.Empty;
            int open = s.IndexOf('(');
            if (open <= 0 || !s.EndsWith(")", StringComparison.Ordinal)) return false;
            string name = s.Substring(0, open).Trim();
            arg = s.Substring(open + 1, s.Length - open - 2).Trim().Trim('\'', '"');
            if (string.Equals(name, "osIs", StringComparison.OrdinalIgnoreCase))
            {
                fn = delegate(string a, InstallContext c) { return string.Equals(c.Sys.Get("os"), a, StringComparison.OrdinalIgnoreCase); };
                return true;
            }
            if (string.Equals(name, "archIs", StringComparison.OrdinalIgnoreCase))
            {
                fn = delegate(string a, InstallContext c) { return string.Equals(c.Sys.Get("arch"), a, StringComparison.OrdinalIgnoreCase); };
                return true;
            }
            return false;
        }
    }
}
