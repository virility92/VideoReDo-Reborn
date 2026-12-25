using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using VideoReDoReborn.Models;

namespace VideoReDoReborn.Services;

public sealed class MediaProbeService
{
    public async Task<MediaInfo> ProbeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var ffprobe = ToolLocator.Find("ffprobe.exe") ?? ToolLocator.Find("ffprobe");
        if (ffprobe is null)
            throw new FileNotFoundException("FFprobe hittades inte. Lägg ffmpeg.exe och ffprobe.exe i tools\\ffmpeg\\bin eller installera FFmpeg och lägg det i PATH.");

        var start = new ProcessStartInfo(ffprobe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-v"); start.ArgumentList.Add("error");
        start.ArgumentList.Add("-show_format"); start.ArgumentList.Add("-show_streams");
        start.ArgumentList.Add("-of"); start.ArgumentList.Add("json"); start.ArgumentList.Add(filePath);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Kunde inte starta FFprobe.");
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var output = await outputTask;
        var error = await errorTask;
        if (process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "FFprobe kunde inte läsa filen." : error.Trim());

        using var json = JsonDocument.Parse(output);
        var root = json.RootElement;
        var format = root.TryGetProperty("format", out var f) ? f : default;
        var streams = root.TryGetProperty("streams", out var s) ? s.EnumerateArray().ToArray() : Array.Empty<JsonElement>();
        var video = streams.FirstOrDefault(x => GetString(x, "codec_type") == "video");
        var audios = streams.Where(x => GetString(x, "codec_type") == "audio").ToArray();
        var duration = ParseDouble(GetString(format, "duration"));
        if (duration <= 0)
            duration = streams.Select(x => ParseDouble(GetString(x, "duration"))).DefaultIfEmpty(0).Max();

        var audioText = audios.Length == 0 ? "No audio stream" : string.Join(" | ", audios.Select((a, i) =>
            $"#{i + 1} {GetString(a, "codec_name")} {GetString(a, "channels")} ch {GetString(a, "sample_rate")} Hz"));

        var width = GetString(video, "width");
        var height = GetString(video, "height");
        var fps = GetString(video, "avg_frame_rate");
        if (string.IsNullOrWhiteSpace(fps) || fps == "0/0") fps = GetString(video, "r_frame_rate");
        fps = FormatRate(fps);

        return new MediaInfo
        {
            FileName = Path.GetFileName(filePath),
            Format = GetString(format, "format_long_name") is { Length: > 0 } longName ? longName : GetString(format, "format_name"),
            VideoCodec = GetString(video, "codec_long_name") is { Length: > 0 } codec ? codec : GetString(video, "codec_name"),
            Resolution = string.IsNullOrEmpty(width) ? "—" : $"{width} × {height}",
            FrameRate = fps,
            VideoBitrate = FormatBitrate(GetString(video, "bit_rate")),
            AudioSummary = audioText,
            DurationSeconds = duration
        };
    }

    private static string GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) ? value.ToString() : "";
    private static double ParseDouble(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : 0;
    private static string FormatRate(string value)
    {
        var parts = value.Split('/');
        if (parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b != 0)
            return $"{a / b:0.###} fps";
        return string.IsNullOrWhiteSpace(value) ? "—" : value;
    }
    private static string FormatBitrate(string value) => long.TryParse(value, out var b) && b > 0 ? $"{b / 1_000_000d:0.##} Mbit/s" : "—";
}
