using System.Xml.Linq;
using BroadcastAudioQc.Audio;
using BroadcastAudioQc.Profiles;

namespace BroadcastAudioQc.Tests;

public sealed class CheckFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("audioqc-checkfile-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string MakeFile(string folder, string name, double seconds = 3)
    {
        var directory = Path.Combine(_dir, folder);
        Directory.CreateDirectory(directory);
        return Signals.WriteTemp(directory, name, Signals.Sine(1000, -23, seconds));
    }

    private static QcChecker Checker() => new(ProfileLoader.LoadBuiltIn("ebu-r128"));

    [Fact]
    public void CheckFile_ReportsPathAsGiven()
    {
        var a = MakeFile("ep01", "mix.wav");
        var b = MakeFile("ep02", "mix.wav");

        var reportA = Checker().CheckFile(a);
        var reportB = Checker().CheckFile(b);

        Assert.Equal(a, reportA.File);
        Assert.Equal(b, reportB.File);
        Assert.NotEqual(reportA.File, reportB.File);
    }

    [Fact]
    public void CheckFile_RelativePath_IsKeptRelative()
    {
        var full = MakeFile("ep01", "mix.wav");
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, full);

        var report = Checker().CheckFile(relative);

        Assert.Equal(relative, report.File);
    }

    [Fact]
    public void Cli_SameFileNameInTwoDirectories_ProducesDistinctSuites()
    {
        var a = MakeFile("ep01", "mix.wav");
        var b = MakeFile("ep02", "mix.wav");
        var xml = Path.Combine(_dir, "report.xml");
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        Cli.Run(["check", a, b, "--format", "junit", "--output", xml], stdout, stderr);

        var suites = XDocument.Load(xml).Descendants("testsuite").ToList();
        Assert.Equal(2, suites.Count);
        var names = suites.Select(s => s.Attribute("name")!.Value).ToList();
        Assert.NotEqual(names[0], names[1]);
        Assert.Contains("ep01", names[0]);
        Assert.Contains("ep02", names[1]);
    }

    [Fact]
    public void CheckFile_PreCancelledToken_ThrowsAndReleasesFile()
    {
        var path = MakeFile("ep01", "mix.wav");

        Assert.Throws<OperationCanceledException>(() => Checker().CheckFile(path, cancellationToken: new CancellationToken(canceled: true)));

        using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.NotNull(stream);
    }

    [Fact]
    public void CheckFile_BlankPath_Throws()
    {
        Assert.Throws<ArgumentException>(() => Checker().CheckFile("   "));
    }

    [Fact]
    public void Check_Stream_StillUsesSourceName()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 1));

        var report = Checker().Check(source);

        Assert.Equal("test.wav", report.File);
    }
}
