using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Ui;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>U27 本轮 UX 精修的回归锁：混合选择、色块、枚举下拉、文本资源、缩放手柄。</summary>
    public class U27UiPolishTests
    {
        private static PageElement Card(string id)
        {
            return new PageElement { Id = id, Type = ElementTypes.Card, X = 0, Y = 0, Width = 200, Height = 100 };
        }

        [Fact]
        public void PropertySchema_EnumDefs_HaveChoicesAndEditors()
        {
            Dictionary<string, PropDef> byKey = new Dictionary<string, PropDef>();
            foreach (PropDef d in PropertySchema.All()) byKey[d.Key] = d;

            Assert.Equal(FieldKind.Combo, byKey["Stretch"].EditorKind);
            Assert.Contains("Uniform", byKey["Stretch"].Choices);
            Assert.Equal(FieldKind.Combo, byKey["HorizontalAlignment"].EditorKind);
            Assert.Contains("Stretch", byKey["HorizontalAlignment"].Choices);
            Assert.Equal(FieldKind.Bool, byKey["IsReadOnly"].EditorKind);
            Assert.Equal(FieldKind.Bool, byKey["IsChecked"].EditorKind);
        }

        [Fact]
        public void ResourceEntry_TextResource_DetectsAndDecodes()
        {
            ResourceEntry r = new ResourceEntry
            {
                Key = "license",
                Mime = ResourceEntry.MimeOf("license.txt"),
                DataBase64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("许可协议正文"))
            };
            Assert.True(r.IsText);
            Assert.Equal("许可协议正文", r.ReadText());
            Assert.StartsWith("data:text/plain", r.ToDataUri());

            ResourceEntry img = new ResourceEntry { Key = "logo", Mime = "image/png", DataBase64 = "AAAA" };
            Assert.False(img.IsText);
        }

        [Fact]
        public void ResourceLibrary_ResolvesTextReferenceToDataUri()
        {
            StudioProject p = new StudioProject();
            p.Resources.Add(new ResourceEntry
            {
                Key = "license", Mime = "text/plain; charset=utf-8",
                DataBase64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("EULA"))
            });
            string uri = ResourceLibrary.ResolveValue(p, "res:license");
            Assert.StartsWith("data:text/plain", uri);
            Assert.EndsWith(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("EULA")), uri);
        }

        [Fact]
        public void ResizeHandle_CornerOutsideElement_StillDetected()
        {
            PageElement card = Card("card");
            SelectionAdorner.Handle h;
            // 右下角手柄中心在 (200,100)，容差区一部分在元素外；点 (204,104) 仍应判为右下角
            Assert.True(StudioCanvas.TryPrimaryResizeHandle(card, new Point(204, 104), 6, out h));
            Assert.Equal(SelectionAdorner.Handle.BottomRight, h);
            // 包围盒内部仍判为 Move（被 TryPrimaryResizeHandle 排除）→ 内部子元素可点
            Assert.False(StudioCanvas.TryPrimaryResizeHandle(card, new Point(100, 50), 6, out h));
        }

        [Fact]
        public void ResizeHandle_OldGate_RejectsForeignPicked_ButNewGateIgnoresIt()
        {
            PageElement card = Card("card");
            PageElement child = Card("child");
            SelectionAdorner.Handle h;
            Assert.False(StudioCanvas.TryResizeHandle(card, child, new Point(200, 100), 6, out h));
            Assert.True(StudioCanvas.TryPrimaryResizeHandle(card, new Point(200, 100), 6, out h));
        }

        [Fact]
        public void ColorEditor_SwatchShowsColorAndDefaultPlaceholder()
        {
            Sta.Run(delegate
            {
                TextBox input = new TextBox { Text = "#FF0000" };
                Grid grid = StudioFieldEditors.Color(input);
                Border chip = FindFirst<Border>(grid);
                Assert.NotNull(chip);
                SolidColorBrush fill = chip.Background as SolidColorBrush;
                Assert.NotNull(fill);
                Assert.Equal(255, fill.Color.R);
                Assert.Equal(0, fill.Color.G);

                input.Text = string.Empty; // 触发 TextChanged → 空值占位
                Assert.NotNull(chip.Child); // “默认”占位可见，不再透明
            });
        }

        private static T FindFirst<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            if (root is T) return (T)root;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject d = child as DependencyObject;
                if (d == null) continue;
                T found = FindFirst<T>(d);
                if (found != null) return found;
            }
            return null;
        }
    }
}
