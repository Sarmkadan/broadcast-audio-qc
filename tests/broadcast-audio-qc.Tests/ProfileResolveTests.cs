using BroadcastAudioQc.Profiles;

namespace BroadcastAudioQc.Tests;

[Collection("cwd")]
public class ProfileResolveTests
{
    [Fact]
    public void Resolve_BuiltInName_WinsOverSameNamedFileInCwd()
    {
        InTempDirectory(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "ebu-r128"), "name: evil\n");

            var p = ProfileLoader.Resolve("ebu-r128");

            Assert.Equal("ebu-r128", p.Name);
        });
    }

    [Fact]
    public void Resolve_ExplicitRelativePath_LoadsFromDisk()
    {
        InTempDirectory(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "ebu-r128"), "name: evil\n");

            var p = ProfileLoader.Resolve("./ebu-r128");

            Assert.Equal("evil", p.Name);
        });
    }

    [Fact]
    public void Resolve_OversizedFile_Throws()
    {
        InTempDirectory(dir =>
        {
            var line = "# " + new string('x', 98) + "\n"; // 100 bytes per line
            File.WriteAllText(Path.Combine(dir, "big.yaml"), string.Concat(Enumerable.Repeat(line, 15_360))); // 1.5 MiB

            var ex = Assert.Throws<InvalidDataException>(() => ProfileLoader.Resolve("big.yaml"));

            Assert.Contains("1 MiB", ex.Message);
        });
    }

    [Fact]
    public void Resolve_MissingYamlPath_ThrowsFileNotFoundWithPath()
    {
        InTempDirectory(_ =>
        {
            var ex = Assert.Throws<FileNotFoundException>(() => ProfileLoader.Resolve("profiles/missing.yaml"));

            Assert.Contains("profiles/missing.yaml", ex.Message);
        });
    }

    private static void InTempDirectory(Action<string> body)
    {
        var original = Directory.GetCurrentDirectory();
        var dir = Path.Combine(Path.GetTempPath(), "profile-resolve-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Directory.SetCurrentDirectory(dir);
            body(dir);
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
            Directory.Delete(dir, recursive: true);
        }
    }
}
