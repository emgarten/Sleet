using System;
using System.Globalization;
using McMaster.Extensions.CommandLineUtils;
using NuGet.Common;

namespace Sleet
{
    internal static class UnlockAppCommand
    {
        public static void Register(CommandLineApplication cmdApp, ILogger log)
        {
            cmdApp.Command("unlock", cmd => Run(cmd, log));
        }

        private static void Run(CommandLineApplication cmd, ILogger log)
        {
            cmd.Description = "Show the feed lock and forcibly remove it. Only remove a lock if the client holding it has stopped.";

            var optionConfigFile = cmd.Option(Constants.ConfigOption, Constants.ConfigDesc,
                CommandOptionType.SingleValue);

            var sourceName = cmd.Option(Constants.SourceOption, Constants.SourceDesc,
                CommandOptionType.SingleValue);

            var lockId = cmd.Option("--lock-id", "Only remove the lock if it has this id.",
                CommandOptionType.SingleValue);

            var olderThan = cmd.Option("--older-than", "Only remove the lock if it was created more than this many minutes ago.",
                CommandOptionType.SingleValue);

            var verbose = cmd.Option(Constants.VerboseOption, Constants.VerboseDesc, CommandOptionType.NoValue);
            verbose.ShowInHelpText = false;
            var verbosity = cmd.Option(Constants.VerbosityOption, Constants.VerbosityDesc, CommandOptionType.SingleValue);
            var propertyOptions = cmd.Option(Constants.PropertyOption, Constants.PropertyDescription, CommandOptionType.MultipleValue);

            cmd.HelpOption(Constants.HelpOption);

            cmd.OnExecuteAsync(async _ =>
            {
                // Init logger
                Util.SetVerbosity(log, verbose.HasValue(), verbosity.Value());

                TimeSpan? olderThanValue = null;

                if (olderThan.HasValue())
                {
                    var minutes = int.Parse(olderThan.Value()!, CultureInfo.InvariantCulture);

                    if (minutes < 0)
                    {
                        throw new ArgumentException("--older-than must be 0 or greater.");
                    }

                    olderThanValue = TimeSpan.FromMinutes(minutes);
                }

                // Create a temporary folder for caching files during the operation.
                using (var cache = new LocalCache())
                {
                    // Load settings and file system.
                    var settings = LocalSettings.Load(optionConfigFile.Value(), SettingsUtility.GetPropertyMappings(CmdUtils.FilterNullValues(propertyOptions.Values)));
                    var fileSystem = await Util.CreateFileSystemOrThrow(settings, sourceName.Value(), cache, log);

                    var success = await UnlockCommand.RunAsync(fileSystem, lockId.Value(), olderThanValue, log);

                    return success ? 0 : 1;
                }
            });
        }
    }
}
