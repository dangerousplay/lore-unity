#nullable enable
using System.IO;
using Lore.Unity;
using Xunit;

namespace Lore.Unity.Tests
{
    public sealed class LoreCoreUnitTests
    {
        [Theory]
        [InlineData(@"Assets\Avatars\Neko.prefab", "Assets/Avatars/Neko.prefab")]
        [InlineData(@"./Assets\Materials\Hair.mat", "Assets/Materials/Hair.mat")]
        [InlineData("/Assets/Textures/Base.png", "Assets/Textures/Base.png")]
        [InlineData("  ././Assets/Anim.anim  ", "Assets/Anim.anim")]
        public void NormalizeRepoRelativePath_ProducesCanonicalForwardSlashPath(string input, string expected)
        {
            Assert.Equal(expected, LorePathUtils.NormalizeRepoRelativePath(input));
        }

        [Fact]
        public void TryMakeRelative_RespectsCaseSensitivityOption()
        {
            var okWin = LorePathUtils.TryMakeRelative(
                @"H:\Projects\Avatar",
                @"h:\projects\avatar\Assets\Body.prefab",
                out var relWin,
                ignoreCase: true);
            Assert.True(okWin);
            Assert.Equal("Assets/Body.prefab", relWin);

            var okLinuxMismatch = LorePathUtils.TryMakeRelative(
                "/home/artist/Avatar",
                "/home/artist/avatar/Assets/Body.prefab",
                out _,
                ignoreCase: false);
            Assert.False(okLinuxMismatch);

            var okLinux = LorePathUtils.TryMakeRelative(
                "/home/artist/Avatar",
                "/home/artist/Avatar/Assets/Body.prefab",
                out var relLinux,
                ignoreCase: false);
            Assert.True(okLinux);
            Assert.Equal("Assets/Body.prefab", relLinux);
        }

        [Fact]
        public void FindRepositoryRoot_WalksUpToLoreDirectory()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "lore_path_test_" + System.Guid.NewGuid().ToString("N"));
            var nested = Path.Combine(tempRoot, "Assets", "Avatars", "Sub");
            try
            {
                Directory.CreateDirectory(Path.Combine(tempRoot, ".lore"));
                Directory.CreateDirectory(nested);

                var found = LorePathUtils.FindRepositoryRoot(nested);
                Assert.Equal(LorePathUtils.NormalizeSeparators(tempRoot).TrimEnd('/'), found);
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        [Theory]
        [InlineData("Assets/Tex/Face.png", true)]
        [InlineData("Assets/Mesh/Body.fbx", true)]
        [InlineData("Assets/Package.unitypackage", true)]
        [InlineData("Assets/Mat/Hair.mat", false)]
        [InlineData("Assets/Scripts/Toggle.cs", false)]
        public void IsLikelyBinaryExtension_MatchesUnityAssetTypes(string path, bool expectedBinary)
        {
            Assert.Equal(expectedBinary, LorePathUtils.IsLikelyBinaryExtension(path));
        }

        [Fact]
        public void ContainsNullBytes_DetectsBinaryPayloads()
        {
            Assert.False(LorePathUtils.ContainsNullBytes(new byte[] { 65, 66, 67, 10 }));
            Assert.True(LorePathUtils.ContainsNullBytes(new byte[] { 65, 0, 67 }));
        }

        [Fact]
        public void ParseUnifiedDiff_ParsesHunksAndLineNumbersAccurately()
        {
            const string raw =
                "--- a/Assets/Mat/Hair.mat\n" +
                "+++ b/Assets/Mat/Hair.mat\n" +
                "@@ -10,4 +10,5 @@\n" +
                " color: white\n" +
                "-shininess: 0.2\n" +
                "+shininess: 0.8\n" +
                "+rimLight: true\n" +
                " culling: back\n";

            var result = LoreDiffParser.ParseUnifiedDiff("Assets/Mat/Hair.mat", raw, "revA", "revB");
            Assert.True(result.Success);
            Assert.False(result.IsBinary);
            Assert.False(result.IsTruncated);
            Assert.Equal(2, result.AddedLineCount);
            Assert.Equal(1, result.RemovedLineCount);
            Assert.Single(result.Hunks);

            var hunk = result.Hunks[0];
            Assert.Equal(10, hunk.OldStart);
            Assert.Equal(10, hunk.NewStart);
            Assert.Equal(5, hunk.Lines.Count);
            Assert.Equal(LoreDiffLineKind.Context, hunk.Lines[0].Kind);
            Assert.Equal(10, hunk.Lines[0].OldLineNumber);
            Assert.Equal(10, hunk.Lines[0].NewLineNumber);
            Assert.Equal(LoreDiffLineKind.Removed, hunk.Lines[1].Kind);
            Assert.Equal(11, hunk.Lines[1].OldLineNumber);
            Assert.Null(hunk.Lines[1].NewLineNumber);
            Assert.Equal(LoreDiffLineKind.Added, hunk.Lines[2].Kind);
            Assert.Null(hunk.Lines[2].OldLineNumber);
            Assert.Equal(11, hunk.Lines[2].NewLineNumber);
        }

        [Fact]
        public void ParseUnifiedDiff_MarksBinaryAndTruncatesOversizedDiff()
        {
            var bin = LoreDiffParser.ParseUnifiedDiff("Assets/Face.png", "anything");
            Assert.True(bin.IsBinary);
            Assert.Empty(bin.Hunks);

            var big = "@@ -1,10 +1,10 @@\n" + string.Join("\n", new[] { "+a", "+b", "+c", "+d", "+e" });
            var trunc = LoreDiffParser.ParseUnifiedDiff("Assets/Big.mat", big, maxLines: 3);
            Assert.True(trunc.IsTruncated);
        }

        [Theory]
        [InlineData("Assets/Tex/Face.png", true)]
        [InlineData("Assets/Tex/Eye.tga", true)]
        [InlineData("Assets/Tex/Hair.psd", true)]
        [InlineData("Assets/Mesh/Body.fbx", false)]
        [InlineData("Assets/Mat/Hair.mat", false)]
        public void IsImageExtension_IdentifiesPreviewableImageFormats(string path, bool expected)
        {
            Assert.Equal(expected, LorePathUtils.IsImageExtension(path));
        }

        [Fact]
        public void CommitGraphLayout_HandlesEmptyLinearAndBranchedHistories()
        {
            var empty = LoreCommitGraphLayout.Build(System.Array.Empty<LoreRevisionInfo>());
            Assert.Empty(empty.Nodes);
            Assert.Empty(empty.Edges);

            var branched = new[]
            {
                new LoreRevisionInfo { Signature = "rev-b", ParentSignature = "rev-base", Branch = "winter-look", Message = "Winter hair" },
                new LoreRevisionInfo { Signature = "rev-a", ParentSignature = "rev-base", Branch = "main", Message = "Main outfit" },
                new LoreRevisionInfo { Signature = "rev-base", ParentSignature = null, Branch = "main", Message = "Base avatar" }
            };

            var graph = LoreCommitGraphLayout.Build(branched);
            Assert.Equal(3, graph.Nodes.Count);
            Assert.Equal(2, graph.Edges.Count);
            Assert.True(graph.MaxLaneCount >= 2);
            // Both child commits connect to row 2 (rev-base)
            Assert.All(graph.Edges, e => Assert.Equal(2, e.ToRow));
            Assert.Contains(graph.Edges, e => e.IsBranchOrMerge);
        }
    }
}
