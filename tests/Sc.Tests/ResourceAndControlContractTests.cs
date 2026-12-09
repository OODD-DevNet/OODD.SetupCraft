using System;
using System.Collections.Generic;
using System.Reflection;
using SetupCraft.Core.Model;
using SetupCraft.Launcher.Wpf;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using Xunit;

namespace SetupCraft.Tests
{
    public class ResourceAndControlContractTests
    {
        private const string TinyPngBase64 =
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9WlE0AAAAABJRU5ErkJggg==";

        [Fact]
        public void ControlCatalog_Image_OnlyShowsImageProps()
        {
            string[] keys = ControlPropertyCatalog.PropKeysFor(ElementTypes.Image);
            Assert.Contains("Source", keys);
            Assert.Contains("Stretch", keys);
            Assert.Contains("StretchDirection", keys);
            Assert.DoesNotContain("FontFamily", keys);
            Assert.DoesNotContain("TextAlignment", keys);
            Assert.DoesNotContain("IsReadOnly", keys);
            Assert.False(ControlPropertyCatalog.ShowText(ElementTypes.Image));
            Assert.False(ControlPropertyCatalog.ShowStyle(ElementTypes.Image));
            Assert.True(ControlPropertyCatalog.ShowText(ElementTypes.TextBox));
            Assert.True(ControlPropertyCatalog.ShowStyle(ElementTypes.TextBox));
        }

        [Fact]
        public void ResourceLibrary_SerializeAndBuild_ResolvesReferenceToDataUri()
        {
            StudioProject p = BuiltinTemplates.Create("minimal");
            p.Resources.Add(new ResourceEntry
            {
                Key = "logo",
                Name = "logo.png",
                Mime = "image/png",
                DataBase64 = TinyPngBase64
            });
            PageElement img = new PageElement
            {
                Id = "img1",
                Type = ElementTypes.Image,
                X = 10,
                Y = 10,
                Width = 64,
                Height = 64
            };
            img.SetProp("Source", "res:logo");
            p.Pages[0].Elements.Add(img);

            string json = ProjectSerializer.Serialize(p);
            StudioProject restored = ProjectSerializer.Deserialize(json);
            Assert.Single(restored.Resources);
            Assert.Equal("logo", restored.Resources[0].Key);

            string pages = StudioBuildService.PagesJsonForTest(restored);
            Assert.Contains("data:image/png;base64,", pages);
            Assert.DoesNotContain("res:logo", pages);
            // 出包副本改写，工程模型保持 res:key（深拷贝，不能污染设计态）。
            Assert.Equal("res:logo", img.GetProp("Source"));
            Assert.Equal("res:logo", restored.Pages[0].Elements[restored.Pages[0].Elements.Count - 1].GetProp("Source"));
        }

        [Fact]
        public void ScBuilder_Image_DataUri_LoadsBitmap()
        {
            Sta.Run(delegate
            {
                SetupCraft.Studio.Shell.StudioViewModel vm = new SetupCraft.Studio.Shell.StudioViewModel();
                PageModel page = new PageModel();
                PageElement img = new PageElement
                {
                    Id = "img1",
                    Type = ElementTypes.Image,
                    X = 0,
                    Y = 0,
                    Width = 32,
                    Height = 32
                };
                img.SetProp("Source", "data:image/png;base64," + TinyPngBase64);
                img.SetProp("Stretch", "Fill");
                page.Elements.Add(img);

                ScBuilder builder = new ScBuilder(vm.Context, BuiltInThemes.Light());
                System.Windows.Controls.Canvas canvas = builder.Build(page);
                System.Windows.Controls.Image built = null;
                foreach (object child in canvas.Children)
                {
                    built = child as System.Windows.Controls.Image;
                    if (built != null) break;
                }
                Assert.NotNull(built);
                Assert.NotNull(built.Source);
                Assert.Equal(System.Windows.Media.Stretch.Fill, built.Stretch);
            });
        }

        [Fact]
        public void WindowIconLoader_UsesPackageOrFallback_WithoutThrowing()
        {
            Sta.Run(delegate
            {
                Assert.NotNull(WindowIconLoader.LoadEmbeddedFallback(typeof(WindowIconLoader).Assembly));
                Assert.NotNull(WindowIconLoader.TryLoadFromFile(typeof(WindowIconLoader).Assembly.Location));
                Assert.Null(WindowIconLoader.TryLoadFromFile(null));
            });
        }
    }
}
