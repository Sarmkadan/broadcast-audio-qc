using BroadcastAudioQc;
using BroadcastAudioQc.Audio;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

return Cli.Run(args, Console.Out, Console.Error);

namespace BroadcastAudioQc
{
    /// <summary>Command-line entry point. Exit codes: 0 pass, 1 QC failure, 2 usage or input error.</summary>
    public static class Cli
    {
        /// <summary>Exit code when all files pass.</summary>
        public const int ExitPass = 0;

        /// <summary>Exit code when at least one file fails QC.</summary>
        public const int ExitFail = 1;

        /// <summary>Exit code for usage or I/O errors.</summary>
        public const int ExitError = 2;

        private const string Usage = """
            Usage:
              audioqc check <file>... [--profile <name|file.yaml>] [--format text|json|junit] [--output <file>] [--ffmpeg <path>]
              audioqc profiles
              audioqc --help

            Built-in profiles: ebu-r128 (default), atsc-a85, spotify-podcast, apple-podcast.
            Exit codes: 0 = pass, 1 = QC failure, 2 = usage or input error.
            """;

        /// <summary>Runs the CLI with the given arguments.</summary>
        public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
        {
            ArgumentNullException.ThrowIfNull(args);
            ArgumentNullException.ThrowIfNull(stdout);
            ArgumentNullException.ThrowIfNull(stderr);
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                stdout.WriteLine(Usage);
                return args.Length == 0 ? ExitError : ExitPass;
            }

            try
            {
                return args[0] switch
                {
                    "check" => Check(args[1..], stdout, stderr),
                    "profiles" => ListProfiles(stdout),
                    _ => UsageError(stderr, $"Unknown command '{args[0]}'."),
                };
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or KeyNotFoundException or ArgumentException or UnauthorizedAccessException or InvalidOperationException)
            {
                stderr.WriteLine($"error: {ex.Message}");
                return ExitError;
            }
        }

        private static int ListProfiles(TextWriter stdout)
        {
            foreach (var name in ProfileLoader.BuiltInNames)
            {
                var p = ProfileLoader.LoadBuiltIn(name);
                stdout.WriteLine($"{name,-18} {p.Description}");
            }

            return ExitPass;
        }

        private static int Check(string[] args, TextWriter stdout, TextWriter stderr)
        {
            var files = new List<string>();
            var profileName = "ebu-r128";
            var format = ReportFormat.Text;
            string? output = null;
            string? ffmpegPath = null;
            for (var i = 0; i < args.Length; i++)
            {
                var a = args[i];
                if (a.StartsWith("--", StringComparison.Ordinal))
                {
                    if (i + 1 >= args.Length)
                    {
                        return UsageError(stderr, $"Option '{a}' requires a value.");
                    }

                    var value = args[++i];
                    switch (a)
                    {
                        case "--profile":
                            profileName = value;
                            break;
                        case "--format":
                            format = ReportFormatter.ParseFormat(value);
                            break;
                        case "--output":
                            output = value;
                            break;
                        case "--ffmpeg":
                            ffmpegPath = value;
                            break;
                        default:
                            return UsageError(stderr, $"Unknown option '{a}'.");
                    }
                }
                else
                {
                    files.Add(a);
                }
            }

            if (files.Count == 0)
            {
                return UsageError(stderr, "No input files given.");
            }

            var profile = ProfileLoader.Resolve(profileName);
            var checker = new QcChecker(profile);
            var ffmpeg = new FfmpegDecoder(ffmpegPath);
            var reports = new List<QcReport>();
            foreach (var file in files)
            {
                if (!File.Exists(file))
                {
                    throw new FileNotFoundException($"File not found: {file}");
                }

                reports.Add(checker.CheckFile(file, ffmpeg));
            }

            var rendered = ReportFormatter.Render(reports, format);
            if (output is null)
            {
                stdout.Write(rendered);
            }
            else
            {
                File.WriteAllText(output, rendered);
            }

            return reports.All(r => r.Passed) ? ExitPass : ExitFail;
        }

        private static int UsageError(TextWriter stderr, string message)
        {
            stderr.WriteLine($"error: {message}");
            stderr.WriteLine(Usage);
            return ExitError;
        }
    }
}
