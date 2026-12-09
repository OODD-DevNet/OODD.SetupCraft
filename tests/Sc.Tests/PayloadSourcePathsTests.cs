using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    public class PayloadSourcePathsTests
    {
        [Fact]
        public void AddDistinct_MixedFilesAndFolders_NormalizesAndDeduplicates()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-payload-paths-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string dirA = Path.Combine(root, "AppA");
                string dirB = Path.Combine(root, "AppB");
                string fileA = Path.Combine(root, "readme.txt");
                string fileB = Path.Combine(root, "license.txt");
                Directory.CreateDirectory(dirA);
                Directory.CreateDirectory(dirB);
                File.WriteAllText(fileA, "readme");
                File.WriteAllText(fileB, "license");

                List<string> target = new List<string>();
                int added = PayloadSourcePaths.AddDistinct(target, new string[]
                {
                    dirA, dirB, fileA, fileB,
                    dirA, dirA + Path.DirectorySeparatorChar,
                    Path.Combine(root, "not-exists.txt")
                });

                Assert.Equal(4, added);
                Assert.Equal(4, target.Count);
                Assert.Contains(PayloadSourcePaths.Normalize(dirA), target);
                Assert.Contains(PayloadSourcePaths.Normalize(dirB), target);
                Assert.Contains(PayloadSourcePaths.Normalize(fileA), target);
                Assert.Contains(PayloadSourcePaths.Normalize(fileB), target);

                int again = PayloadSourcePaths.AddDistinct(target, new string[] { dirA, fileA });
                Assert.Equal(0, again);
                Assert.Equal(4, target.Count);
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }
}
