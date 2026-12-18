using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CommandLine;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenSubtitlesDownloader.Services;
using Serilog;

namespace OpenSubtitlesDownloader;

public class Program
{
    public class Options
    {
        [Option('f', "file", Required = true, HelpText = "Path to the video file or directory.")]
        public string FilePath { get; set; } = string.Empty;

        [Option('l', "lang", Required = false, HelpText = "Language code (e.g., pt-BR). If not specified, takes from appsettings.json.")]
        public string? Language { get; set; }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console()
            .WriteTo.File(Path.Combine(AppContext.BaseDirectory, "logs", "opensubtitles.log"), rollingInterval: RollingInterval.Day)
            .CreateLogger();

        try
        {
            ApplicationConfiguration.Initialize();

            // Config and logs live next to the exe, whatever the working directory of the shortcut or caller.
            var host = Host.CreateDefaultBuilder(args)
                .UseContentRoot(AppContext.BaseDirectory)
                .UseSerilog()
                .ConfigureAppConfiguration((context, config) =>
                {
                    var exeName = System.Reflection.Assembly.GetExecutingAssembly().GetName().Name;
                    var configFileName = $"{exeName}.json";
                    config.SetBasePath(AppContext.BaseDirectory);
                    config.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);
                    config.AddJsonFile(configFileName, optional: true, reloadOnChange: true);
                    config.AddCommandLine(args);
                })
                .ConfigureServices((context, services) =>
                {
                    services.AddTransient<OpenSubtitlesService>();
                    services.AddTransient<SubDlService>();
                    services.AddTransient<SubtitleDownloaderService>();
                    services.AddTransient<MainForm>();
                })
                .Build();

            if (args.Length == 0)
            {
                var mainForm = host.Services.GetRequiredService<MainForm>();
                Application.Run(mainForm);
            }
            else
            {
                RunCliAsync(args, host).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Application start-up failed");
            MessageBox.Show($"Application start-up failed:\n\n{ex}", "Fatal Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static async Task RunCliAsync(string[] args, IHost host)
    {
        var parserResult = Parser.Default.ParseArguments<Options>(args);

        await parserResult.WithParsedAsync(async options =>
        {
            var config = host.Services.GetRequiredService<IConfiguration>();
            var downloader = host.Services.GetRequiredService<SubtitleDownloaderService>();
            
            string lang = options.Language ?? config["OpenSubtitles:Language"] ?? "pt-BR";

            var path = options.FilePath;
            if (path == ".")
            {
                path = Directory.GetCurrentDirectory();
            }

            var logger = host.Services.GetRequiredService<ILogger<Program>>();

            if (Directory.Exists(path))
            {
                var files = MediaLibrary.FindVideos(path, out int skippedExtras);

                logger.LogInformation("Found {Count} video files in directory {Path} ({Skipped} extras skipped)", files.Count, path, skippedExtras);

                foreach (var file in files)
                {
                    logger.LogInformation("--- Processing: {File} ---", Path.GetFileName(file));
                    await downloader.RunAsync(file, lang);
                }
            }
            else if (File.Exists(path))
            {
                await downloader.RunAsync(path, lang);
            }
            else
            {
                logger.LogError("The specified path does not exist: {Path}", path);
            }
        });
    }
}
