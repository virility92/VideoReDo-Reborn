namespace VideoReDoReborn.Models;

public sealed class MediaInfo
{
    public string FileName { get; init; } = "";
    public string Format { get; init; } = "Unknown";
    public string VideoCodec { get; init; } = "No video stream";
    public string Resolution { get; init; } = "—";
    public string FrameRate { get; init; } = "—";
    public string VideoBitrate { get; init; } = "—";
    public string AudioSummary { get; init; } = "No audio stream";
    public double DurationSeconds { get; init; }
    public string DurationText => TimeSpan.FromSeconds(Math.Max(0, DurationSeconds)).ToString(@"hh\:mm\:ss\.fff");
}
