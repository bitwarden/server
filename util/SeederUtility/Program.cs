using Bit.SeederUtility.Commands;
using Bit.SeederUtility.Configuration;
using CommandDotNet;

namespace Bit.SeederUtility;

public class Program
{
    private static async Task<int> Main(string[] args)
    {
        PrintBanner();

        return await new AppRunner<Program>()
            .RunAsync(args);
    }

    private static void PrintBanner()
    {
        var brightGreen = "\x1b[92m";
        var green = "\x1b[32m";
        var brown = "\x1b[38;2;128;60;30m";
        var cyan = "\x1b[36m";
        var bold = "\x1b[1m";
        var reset = "\x1b[0m";

        // Art sections: leaves (bright green), stem (green), seed (brown)
        (string Color, string Art)[] sections =
        [
            (brightGreen, """
                                       ..-----=====+-.
                                     ..----======+=-.
                                     .--==+=======-.
                                    .-===========...
                .------:::...      ..=+=======-...
                .-=====-----:.    .:=:.........
                 .-+=======----...:=..
                  .-=======+==--..=:....
                   ..===========:=-.....
                     .:========+=+:..
                      ....:----:-=:..
                """),
            (green, """
                           ..:=:.
                           .:=:....
                           ..=:.
                             --.
                """),
            (brown, """
                     ...-======:..:-...=#####*-..
                  ..:====--=======-=+##*******###-.
                  .==------=======**************###:
                 .==----=======+***************#####.
                .:+========++*****************######-
                ..##************************########.
                  :*###*****************###########:.
                  ..-#########***################=..
                     .:*######################*-..
                        ..-=+*###########*=-.....
                           .................
                """),
        ];

        var allLines = sections
            .SelectMany(s => s.Art.Split('\n'))
            .Where(l => !string.IsNullOrWhiteSpace(l));
        var minIndent = allLines.Min(l => l.Length - l.TrimStart().Length);

        foreach (var (color, art) in sections)
        {
            foreach (var line in art.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                Console.Error.WriteLine($"{color}{line[minIndent..]}{reset}");
            }
        }

        Console.Error.WriteLine($"  {bold}{cyan}╔══════════════════════════════════════════╗{reset}");
        Console.Error.WriteLine($"  {bold}{cyan}║            SEEDER    UTILITY             ║{reset}");
        Console.Error.WriteLine($"  {bold}{cyan}╚══════════════════════════════════════════╝{reset}");
    }

    /// <summary>
    /// Top-level interceptor: runs before any subcommand, so the flag applies to all of them.
    /// </summary>
    public Task<int> Intercept(
        InterceptorExecutionDelegate next,
        [Option("self-host", Description = "Use the dev:selfHostOverride:globalSettings:* secrets in place of the matching globalSettings:* values (e.g. the self-hosted database). Automatically set if the AppHost is in self-host mode via SelfHost=true user secret.")]
        bool selfHost,
        [Option("cloud", Description = "Use the globalSettings:* secrets regardless of the AppHost self-host mode setting.")]
        bool cloud)
    {
        if (selfHost && cloud)
        {
            Console.Error.WriteLine("Error: --self-host and --cloud are mutually exclusive.");
            return Task.FromResult(1);
        }

        GlobalSettingsFactory.Mode = selfHost ? SeederMode.SelfHost : cloud ? SeederMode.Cloud : null;
        return next();
    }

    [Subcommand]
    public OrganizationCommand Organization { get; set; } = null!;

    [Subcommand]
    public PresetCommand Preset { get; set; } = null!;

    [Subcommand]
    public IndividualCommand Individual { get; set; } = null!;
}
