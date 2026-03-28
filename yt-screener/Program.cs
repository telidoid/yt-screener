using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Cocona;
using YoutubeExplode;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

var app = CoconaApp.Create();
app.AddCommands<Commands>();
app.Run();

class Commands
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    private static readonly string[] TimestampFormats =
    [
        @"h\:mm\:ss\.FFF", @"h\:mm\:ss\,FFF", @"h\:mm\:ss",
        @"m\:ss\.FFF", @"m\:ss\,FFF", @"m\:ss",
        @"mm\:ss\.FFF", @"mm\:ss\,FFF", @"mm\:ss"
    ];

    [Command("screenshot", Description = "Capture a frame from a YouTube video")]
    public async Task Screenshot(
        [Argument(Description = "YouTube video URL")] string url,
        [Argument(Description = "Timestamp (e.g. 1:23:45, 5:30, or 90)")] string timestamp,
        [Option('o', Description = "Output file path")] string? output)
    {
        var framePath = await ExtractFrameAsync(url, timestamp, output);
        Console.WriteLine($"Saved frame to {framePath}");
    }

    [Command("transcribe", Description = "Capture a frame from a YouTube video and transcribe code using Ollama")]
    public async Task Transcribe(
        [Argument(Description = "YouTube video URL")] string url,
        [Argument(Description = "Timestamp (e.g. 1:23:45, 5:30, or 90)")] string timestamp,
        [Option('m', Description = "Ollama vision model name")] string model = "qwen2.5vl",
        [Option('o', Description = "Output file for transcribed text (defaults to stdout)")] string? output = null,
        [Option('t', Description = "Show elapsed time")] bool time = false)
    {
        var framePath = await ExtractFrameAsync(url, timestamp);
        try
        {
            Console.WriteLine($"Sending frame to Ollama ({model})...");
            var sw = Stopwatch.StartNew();

            var imageBytes = await File.ReadAllBytesAsync(framePath);
            var base64Image = Convert.ToBase64String(imageBytes);

            var request = new
            {
                model,
                messages = new[]
                {
                    new
                    {
                        role = "user",
                        content = "Respond in this exact format:\n" +
                            "SCREEN: <what is shown on screen — max 20 words>\n" +
                            "CODE:\n<transcribe code exactly, or NONE if no code is visible>\n\n" +
                            "Rules:\n" +
                            "- Only transcribe code you can literally read character by character in the image\n" +
                            "- If the main content area shows a UI, dashboard, app, or webpage instead of code, write NONE\n" +
                            "- File names in tabs or sidebars are NOT code\n" +
                            "- NEVER generate or guess code that you cannot see written out in the editor area",
                        images = new[] { base64Image }
                    }
                },
                stream = false
            };

            var response = await Http.PostAsJsonAsync("http://localhost:11434/api/chat", request);
            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();
                throw new InvalidOperationException($"Ollama error ({response.StatusCode}): {errorBody}");
            }
            var result = await response.Content.ReadFromJsonAsync<OllamaChatResponse>();
            var transcription = result?.Message?.Content ?? "";

            sw.Stop();
            if (time)
                await Console.Error.WriteLineAsync($"Transcription took {sw.Elapsed.TotalSeconds:F1}s");

            if (output is not null)
            {
                await File.WriteAllTextAsync(output, transcription);
                Console.WriteLine($"Saved transcription to {output}");
            }
            else
            {
                Console.WriteLine(transcription);
            }
        }
        finally
        {
            File.Delete(framePath);
        }
    }

    private static async Task<string> ExtractFrameAsync(string url, string timestamp, string? outputPath = null)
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

        var framePath = outputPath ?? Path.Combine(Path.GetTempPath(), $"frame_{videoId}_{time.TotalSeconds:F0}s.png");

        var timeStr = time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss\.fff") : time.ToString(@"m\:ss\.fff");
        Console.WriteLine($"Extracting frame at {timeStr} ({streamInfo.VideoQuality}, {streamInfo.Container})...");
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = "ffmpeg",
            ArgumentList = { "-ss", time.ToString(), "-i", streamInfo.Url, "-frames:v", "1", "-y", framePath },
            RedirectStandardError = true,
            UseShellExecute = false
        })!;

        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg failed (exit {process.ExitCode}): {stderr}");

        return framePath;
    }

    private static TimeSpan ParseTimestamp(string input)
    {
        if (TimeSpan.TryParseExact(input, TimestampFormats, null, out var ts)) return ts;
        if (double.TryParse(input, out var seconds)) return TimeSpan.FromSeconds(seconds);
        throw new ArgumentException($"Invalid timestamp format: '{input}'. Use HH:MM:SS[.ms], MM:SS[.ms], or seconds.");
    }
}

record OllamaChatResponse([property: JsonPropertyName("message")] OllamaChatMessage? Message);
record OllamaChatMessage([property: JsonPropertyName("content")] string? Content);
