using System;
using System.Collections.Generic;
using System.Threading;
using McMaster.Extensions.CommandLineUtils;
using NuGet.Common;

namespace Sleet
{
    internal static class InitAppCommand
    {
        public static void Register(CommandLineApplication cmdApp, ILogger log)
        {
            cmdApp.Command("init", cmd => Run(cmd, log));
        }

        private static void Run(CommandLineApplication cmd, ILogger log)
        {
            cmd.Description = "Initialize a new sleet feed.";

            var optionConfigFile = cmd.Option(Constants.ConfigOption, Constants.ConfigDesc,
                CommandOptionType.SingleValue);

            var sourceName = cmd.Option(Constants.SourceOption, Constants.SourceDesc,
                CommandOptionType.SingleValue);

            var verbose = cmd.Option(Constants.VerboseOption, Constants.VerboseDesc, CommandOptionType.NoValue);
            verbose.ShowInHelpText = false;
            var verbosity = cmd.Option(Constants.VerbosityOption, Constants.VerbosityDesc, CommandOptionType.SingleValue);

            cmd.HelpOption(Constants.HelpOption);

            var enableCatalogOption = cmd.Option(Constants.EnableCatalogOption, Constants.EnableCatalogDesc, CommandOptionType.NoValue);
            var setSetting = cmd.Option("--set", "Set a feed setting on the new feed. Value must be in the form {key}:{value}. May be specified multiple times.", CommandOptionType.MultipleValue);
            var propertyOptions = cmd.Option(Constants.PropertyOption, Constants.PropertyDescription, CommandOptionType.MultipleValue);

            var required = new List<CommandOption>();

            cmd.OnExecuteAsync(async _ =>
            {
                // Validate parameters
                CmdUtils.VerifyRequiredOptions(required.ToArray());

                // Init logger
                Util.SetVerbosity(log, verbose.HasValue(), verbosity.Value());

                // Create a temporary folder for caching files during the operation.
                using (var cache = new LocalCache())
                {
                    // Load settings and file system.
                    var settings = LocalSettings.Load(optionConfigFile.Value(), SettingsUtility.GetPropertyMappings(CmdUtils.FilterNullValues(propertyOptions.Values)));
                    var fileSystem = await Util.CreateFileSystemOrThrow(settings, sourceName.Value(), cache, log);

                    // Init prints a recreate command for an existing feed, it needs the options that select the feed.
                    // -p values are left out because they can hold secrets.
                    var feedArguments = new List<string>();

                    if (optionConfigFile.HasValue())
                    {
                        feedArguments.Add("-c");
                        feedArguments.Add(optionConfigFile.Value()!);
                    }

                    if (sourceName.HasValue())
                    {
                        feedArguments.Add("-s");
                        feedArguments.Add(sourceName.Value()!);
                    }

                    var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalogOption.HasValue(), CmdUtils.FilterNullValues(setSetting.Values), feedArguments, log, CancellationToken.None);

                    return success ? 0 : 1;
                }
            });
        }
    }
}
