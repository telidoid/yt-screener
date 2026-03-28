using System.Diagnostics;
using Cocona;
using YoutubeExplode;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

CoconaApp.Run(async (
    [Argument(Description = "YouTube video URL")] string url,
    [Argument(Description = "Timestamp (e.g. 1:23:45, 5:30, or 90)")] string timestamp,
    [Option('o', Description = "Output file path")] string? output
) =>
{
    var time = ParseTimestamp(timestamp);

    var youtube = new YoutubeClient();
    var videoId = VideoId.Parse(url);

    Console.WriteLine($"Fetching stream info for {videoId}...");
    var manifest = await youtube.Videos.Streams.GetManifestAsync(videoId);
    var streamInfo = manifest
        .GetVideoOnlyStreams()
        .Where(s => s.Container == Container.Mp4)
        .GetWithHighestVideoQuality();

    var tempFile = Path.GetTempFileName() + ".mp4";
    var outputPath = output ?? $"frame_{videoId}_{time.TotalSeconds:F0}s.png";
    try
    {
        Console.WriteLine($"Downloading stream ({streamInfo.VideoQuality}, {streamInfo.Container})...");
        await youtube.Videos.Streams.DownloadAsync(streamInfo, tempFile);

        Console.WriteLine($"Extracting frame at {time}...");
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = "ffmpeg",
            ArgumentList = { "-ss", time.ToString(), "-i", tempFile, "-frames:v", "1", "-y", outputPath },
            RedirectStandardError = true,
            UseShellExecute = false
        })!;

        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
        {
            var error = await process.StandardError.ReadToEndAsync();
            throw new InvalidOperationException($"ffmpeg failed (exit {process.ExitCode}): {error}");
        }

        Console.WriteLine($"Saved frame to {outputPath}");
    }
    finally
    {
        File.Delete(tempFile);
    }
});

static TimeSpan ParseTimestamp(string input)
{
    if (TimeSpan.TryParseExact(input, @"h\:mm\:ss", null, out var ts1)) return ts1;
    if (TimeSpan.TryParseExact(input, @"m\:ss", null, out var ts2)) return ts2;
    if (TimeSpan.TryParseExact(input, @"mm\:ss", null, out var ts3)) return ts3;
    if (double.TryParse(input, out var seconds)) return TimeSpan.FromSeconds(seconds);
    throw new ArgumentException($"Invalid timestamp format: '{input}'. Use HH:MM:SS, MM:SS, or seconds.");
}
