using System.Diagnostics;
using System.Globalization;

namespace VideoReDoReborn.Services;

public sealed class PreviewService
{
    public async Task<byte[]> ExtractFrameAsync(string filePath, double seconds, CancellationToken cancellationToken = default)
    {
        var ffmpeg = ToolLocator.Find("ffmpeg.exe") ?? ToolLocator.Find("ffmpeg");
        if (ffmpeg is null)
            throw new FileNotFoundException("FFmpeg hittades inte. Lägg ffmpeg.exe i tools\\ffmpeg\\bin eller installera FFmpeg och lägg det i PATH.");

        var start = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-hide_banner"); start.ArgumentList.Add("-loglevel"); start.ArgumentList.Add("error");
        start.ArgumentList.Add("-ss"); start.ArgumentList.Add(Math.Max(0, seconds).ToString("0.###", CultureInfo.InvariantCulture));
        start.ArgumentList.Add("-i"); start.ArgumentList.Add(filePath);
        start.ArgumentList.Add("-frames:v"); start.ArgumentList.Add("1");
        start.ArgumentList.Add("-vf"); start.ArgumentList.Add("scale='min(1280,iw)':-2");
        start.ArgumentList.Add("-f"); start.ArgumentList.Add("image2pipe"); start.ArgumentList.Add("-vcodec"); start.ArgumentList.Add("mjpeg"); start.ArgumentList.Add("pipe:1");

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Kunde inte starta FFmpeg.");
        using var memory = new MemoryStream();
        var copyTask = process.StandardOutput.BaseStream.CopyToAsync(memory, cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        await copyTask;
        var error = await errorTask;
        if (process.ExitCode != 0 || memory.Length == 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "Kunde inte skapa videoförhandsvisning vid den här positionen." : error.Trim());
        return memory.ToArray();
    }
}
