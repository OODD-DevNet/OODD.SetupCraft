using System;
using System.Collections.Generic;
using SetupCraft.Core.Model;

namespace SetupCraft.Studio.Project
{
    /// <summary>资源引用解析：Props["Source"]="res:key" → 资源库条目的 data URI。</summary>
    public static class ResourceLibrary
    {
        public const string Prefix = "res:";

        public static bool IsReference(string value)
        {
            return !string.IsNullOrEmpty(value) && value.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public static string ResolveValue(StudioProject project, string value)
        {
            if (!IsReference(value) || project == null || project.Resources == null) return value ?? string.Empty;
            string key = value.Substring(Prefix.Length).Trim();
            foreach (ResourceEntry r in project.Resources)
            {
                if (r == null || !string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase)) continue;
                string uri = r.ToDataUri();
                return string.IsNullOrEmpty(uri) ? value : uri;
            }
            return value;
        }

        /// <summary>出包副本：深拷页面与元素，只改写 props 中的资源引用，绝不污染工程模型。</summary>
        public static List<PageModel> ResolvePages(IList<PageModel> pages, StudioProject project)
        {
            List<PageModel> result = new List<PageModel>();
            if (pages == null) return result;
            foreach (PageModel page in pages)
            {
                if (page == null) { result.Add(null); continue; }
                PageModel clone = new PageModel();
                clone.Id = page.Id;
                clone.Title = page.Title;
                clone.DesignWidth = page.DesignWidth;
                clone.DesignHeight = page.DesignHeight;
                clone.Hooks = page.Hooks;
                clone.Events = page.Events;
                foreach (PageElement e in page.Elements)
                {
                    if (e == null) { clone.Elements.Add(null); continue; }
                    PageElement ce = CloneElement(e);
                    if (ce.Props != null)
                    {
                        string source;
                        if (ce.Props.TryGetValue("Source", out source))
                            ce.Props["Source"] = ResolveValue(project, source);
                    }
                    clone.Elements.Add(ce);
                }
                result.Add(clone);
            }
            return result;
        }

        private static PageElement CloneElement(PageElement e)
        {
            PageElement c = new PageElement();
            c.Id = e.Id; c.Type = e.Type; c.X = e.X; c.Y = e.Y; c.Width = e.Width; c.Height = e.Height;
            c.Text = e.Text; c.Binding = e.Binding; c.WriteVar = e.WriteVar; c.Variant = e.Variant;
            c.ToolTip = e.ToolTip; c.IsEnabled = e.IsEnabled; c.IsVisible = e.IsVisible;
            c.CornerRadius = e.CornerRadius; c.FontSize = e.FontSize; c.FontWeight = e.FontWeight;
            c.Background = e.Background; c.Foreground = e.Foreground; c.BorderBrush = e.BorderBrush;
            c.BorderThickness = e.BorderThickness; c.Padding = e.Padding;
            c.Events = e.Events;
            if (e.Props != null)
                foreach (KeyValuePair<string, string> kv in e.Props) c.Props[kv.Key] = kv.Value;
            return c;
        }
    }
}
