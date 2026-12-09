using System.Collections.Generic;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 内置默认卸载向导页面（v2.1）。"默认写死"的那一套导引页：
    /// 确认 → 卸载选项（保留用户数据）→ 开始卸载，进度/完成三态由卸载器宿主提供。
    /// 页面与安装 PAGES 区段同构（PageModel），因此 Studio 的页面编辑器可直接编辑/另存，
    /// 用户自定义页面（工程 uninstallPages）非空时完全取代本默认集合。
    /// </summary>
    public static class DefaultUninstallPages
    {
        /// <summary>默认"保留用户数据"提示（工程未配置 UninstallKeepDataText 时使用）。</summary>
        public const string DefaultKeepDataText = "保留用户数据（配置文件、日志等卸载后不删除）";

        /// <summary>生成默认卸载页集合（PageModel 实例，便于 Studio 载入编辑器）。</summary>
        public static List<PageModel> Create(string appName, string appVersion, string keepDataText)
        {
            string name = string.IsNullOrEmpty(appName) ? "此程序" : appName;
            string ver = string.IsNullOrEmpty(appVersion) ? string.Empty : " " + appVersion;
            string keep = string.IsNullOrEmpty(keepDataText) ? DefaultKeepDataText : keepDataText;

            List<PageModel> pages = new List<PageModel>();
            pages.Add(BuildPage("uninstall-confirm", "卸载 " + name,
                "即将卸载 " + name + ver + "。",
                "卸载后无法撤销。若确认继续，请点击“下一步”；取消不会删除任何文件。",
                "下一步", "next", true, null));
            pages.Add(BuildPage("uninstall-options", "卸载选项",
                "请选择卸载方式。",
                keep,
                "下一步", "next", true, keep));
            pages.Add(BuildPage("uninstall-start", "开始卸载",
                "一切准备就绪。",
                "点击“卸载”后将按逆序撤销安装动作；过程中请勿关闭窗口。",
                "卸载", "finish", false, null));
            return pages;
        }

        /// <summary>生成与安装 PAGES 区段同构的 JSON（{"pages":[...]}），供卸载器直接反序列化。</summary>
        public static string CreateJson(string appName, string appVersion, string keepDataText)
        {
            List<PageModel> pages = Create(appName, appVersion, keepDataText);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("{\"pages\":[");
            for (int i = 0; i < pages.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(PageModelSerializer.Serialize(pages[i]));
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static PageModel BuildPage(string id, string title, string headline, string detail,
                                           string nextText, string nextVariant, bool withBack, string keepText)
        {
            PageModel page = new PageModel();
            page.Id = id;
            page.Title = title;
            page.DesignWidth = 640;
            page.DesignHeight = 440;

            page.Elements.Add(Card("card", 24, 24, 592, 392));
            page.Elements.Add(Text("headline", ElementTypes.Label, title, "title", 56, 56, 528, 44));
            page.Elements.Add(Text("lead", ElementTypes.TextBlock, headline, "", 56, 116, 528, 36));
            page.Elements.Add(Text("detail", ElementTypes.TextBlock, detail, "", 56, 164, 528, 120));

            if (keepText != null)
            {
                PageElement cb = new PageElement();
                cb.Id = "keepData";
                cb.Type = ElementTypes.CheckBox;
                cb.Text = keepText;
                cb.Binding = "keepData";
                cb.WriteVar = "keepData";
                cb.X = 60; cb.Y = 292; cb.Width = 500; cb.Height = 32;
                page.Elements.Add(cb);
            }

            if (withBack)
            {
                PageElement back = Button("backBtn", "上一步", "back", 396, 348);
                page.Elements.Add(back);
            }
            page.Elements.Add(Button("nextBtn", nextText, nextVariant, 508, 348));
            return page;
        }

        private static PageElement Card(string id, double x, double y, double w, double h)
        {
            PageElement e = new PageElement();
            e.Id = id; e.Type = ElementTypes.Card;
            e.X = x; e.Y = y; e.Width = w; e.Height = h;
            return e;
        }

        private static PageElement Text(string id, string type, string text, string variant,
                                        double x, double y, double w, double h)
        {
            PageElement e = new PageElement();
            e.Id = id; e.Type = type; e.Text = text; e.Variant = variant;
            e.X = x; e.Y = y; e.Width = w; e.Height = h;
            return e;
        }

        private static PageElement Button(string id, string text, string variant, double x, double y)
        {
            PageElement e = new PageElement();
            e.Id = id; e.Type = ElementTypes.Button; e.Text = text; e.Variant = variant;
            e.X = x; e.Y = y; e.Width = 96; e.Height = 40;
            return e;
        }
    }
}
