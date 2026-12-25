using System.Collections.ObjectModel;
using System.Globalization;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using VideoReDoReborn.Models;
using VideoReDoReborn.Services;

namespace VideoReDoReborn;

public partial class MainWindow : Window
{
    private readonly MediaProbeService _probe = new();
    private readonly ObservableCollection<EditSegment> _segments = new();
    private readonly DispatcherTimer _playbackTimer;
    private LibVLC? _libVlc;
    private MediaPlayer? _mediaPlayer;
    private string? _currentFile;
    private double _frameRate = 25.0;
    private long? _markInMs;
    private long? _markOutMs;
    private bool _isDraggingSlider;
    private bool _isSkippingCut;

    public MainWindow()
    {
        InitializeComponent();
        SegmentList.ItemsSource = _segments;

        Core.Initialize();
        _libVlc = new LibVLC("--no-video-title-show", "--quiet");
        _mediaPlayer = new MediaPlayer(_libVlc);
        VideoPlayer.MediaPlayer = _mediaPlayer;
        _mediaPlayer.Volume = (int)VolumeSlider.Value;

        _playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _playbackTimer.Tick += PlaybackTimer_Tick;
        _playbackTimer.Start();
    }

    private async Task OpenFileAsync(string path)
    {
        if (!File.Exists(path)) return;
        StatusText.Text = "Reading media information…";
        try
        {
            var info = await _probe.ProbeAsync(path);
            _mediaPlayer?.Stop();
            _currentFile = path;
            _frameRate = ParseFrameRate(info.FrameRate);

            InfoFile.Text = info.FileName;
            InfoFormat.Text = info.Format;
            InfoCodec.Text = info.VideoCodec;
            InfoResolution.Text = info.Resolution;
            InfoFrameRate.Text = info.FrameRate;
            InfoBitrate.Text = info.VideoBitrate;
            InfoDuration.Text = info.DurationText;
            InfoAudio.Text = info.AudioSummary;
            PreviewFileName.Text = path;
            TotalTimeText.Text = info.DurationText;
            SeekSlider.Maximum = Math.Max(0.001, info.DurationSeconds);
            SeekSlider.Value = 0;
            SeekSlider.IsEnabled = info.DurationSeconds > 0;
            _markInMs = null;
            _markOutMs = null;
            _segments.Clear();
            UpdateMarks();
            UpdateCutSummary();

            using var media = new Media(_libVlc!, new Uri(path));
            if (!_mediaPlayer!.Play(media))
                throw new InvalidOperationException("LibVLC kunde inte starta uppspelningen av filen.");

            PreviewPlaceholder.Visibility = Visibility.Collapsed;
            PlaybackStatus.Text = "Playing";
            StatusText.Text = $"Loaded: {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open media.";
            PreviewPlaceholder.Text = "Playback unavailable";
            PreviewPlaceholder.Visibility = Visibility.Visible;
            MessageBox.Show(this, ex.Message, "VideoReDo Reborn — Open", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PlaybackTimer_Tick(object? sender, EventArgs e)
    {
        if (_mediaPlayer is null || string.IsNullOrEmpty(_currentFile)) return;

        var time = Math.Max(0, _mediaPlayer.Time);
        if (_mediaPlayer.IsPlaying && PreviewCutsCheck.IsChecked == true && !_isSkippingCut)
        {
            var cut = _segments.FirstOrDefault(x => time >= x.InMs && time < x.OutMs);
            if (cut is not null)
            {
                _isSkippingCut = true;
                _mediaPlayer.Time = cut.OutMs + 1;
                _isSkippingCut = false;
                time = _mediaPlayer.Time;
            }
        }

        if (!_isDraggingSlider)
        {
            var seconds = time / 1000d;
            if (seconds <= SeekSlider.Maximum) SeekSlider.Value = seconds;
        }
        CurrentTimeText.Text = FormatTime(time);
        PositionStatus.Text = CurrentTimeText.Text;
        PlaybackStatus.Text = _mediaPlayer.IsPlaying ? "Playing" : "Paused";
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open video",
            Filter = "Video files|*.ts;*.mts;*.m2ts;*.mpg;*.mpeg;*.vob;*.mp4;*.mkv;*.avi;*.mov;*.mxf;*.m4v;*.webm;*.wmv;*.flv;*.3gp|All files|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) _ = OpenFileAsync(dialog.FileName);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentFile) || !File.Exists(_currentFile))
        {
            MessageBox.Show(this, "Open a video before exporting.", "Nothing to export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var ffmpeg = ToolLocator.Find("ffmpeg.exe") ?? ToolLocator.Find("ffmpeg");
        if (ffmpeg is null)
        {
            MessageBox.Show(this, "FFmpeg hittades inte. Lägg ffmpeg.exe i tools\\ffmpeg\\bin eller installera FFmpeg och lägg det i PATH.",
                "FFmpeg missing", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export edited video",
            Filter = "MP4 video (*.mp4)|*.mp4|Matroska video (*.mkv)|*.mkv|All files (*.*)|*.*",
            DefaultExt = ".mp4",
            AddExtension = true,
            FileName = Path.GetFileNameWithoutExtension(_currentFile) + "_edited.mp4",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;

        var wasPlaying = _mediaPlayer?.IsPlaying == true;
        _mediaPlayer?.Pause();
        ExportButton.IsEnabled = false;
        StatusText.Text = "Exporting video…";
        PlaybackStatus.Text = "Exporting";

        try
        {
            if (string.Equals(Path.GetFullPath(_currentFile), Path.GetFullPath(dialog.FileName), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Välj en annan utdatafil än originalfilen. Originalvideon skrivs aldrig över.");

            var info = await _probe.ProbeAsync(_currentFile);
            var durationMs = (long)Math.Round(info.DurationSeconds * 1000d);
            var cuts = _segments
                .Select(x => (In: Math.Clamp(x.InMs, 0, durationMs), Out: Math.Clamp(x.OutMs, 0, durationMs)))
                .Where(x => x.Out > x.In)
                .OrderBy(x => x.In)
                .ToList();

            var keep = new List<(long Start, long End)>();
            long cursor = 0;
            foreach (var cut in cuts)
            {
                if (cut.In > cursor) keep.Add((cursor, cut.In));
                cursor = Math.Max(cursor, cut.Out);
            }
            if (cursor < durationMs) keep.Add((cursor, durationMs));
            if (keep.Count == 0)
                throw new InvalidOperationException("Alla delar av videon är markerade för borttagning. Det finns inget kvar att exportera.");

            var keptDurationMs = keep.Sum(x => x.End - x.Start);
            var hasAudio = !string.Equals(info.AudioSummary, "No audio stream", StringComparison.OrdinalIgnoreCase);
            var filter = new StringBuilder();
            for (var i = 0; i < keep.Count; i++)
            {
                var start = (keep[i].Start / 1000d).ToString("0.###", CultureInfo.InvariantCulture);
                var end = (keep[i].End / 1000d).ToString("0.###", CultureInfo.InvariantCulture);
                filter.Append($"[0:v:0]trim=start={start}:end={end},setpts=PTS-STARTPTS[v{i}];");
                if (hasAudio)
                    filter.Append($"[0:a:0]atrim=start={start}:end={end},asetpts=PTS-STARTPTS[a{i}];");
            }
            for (var i = 0; i < keep.Count; i++)
            {
                filter.Append($"[v{i}]");
                if (hasAudio) filter.Append($"[a{i}]");
            }
            filter.Append($"concat=n={keep.Count}:v=1:a={(hasAudio ? 1 : 0)}[vout]");
            if (hasAudio) filter.Append("[aout]");

            var startInfo = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            void Add(string value) => startInfo.ArgumentList.Add(value);
            Add("-hide_banner"); Add("-y"); Add("-i"); Add(_currentFile);
            Add("-filter_complex"); Add(filter.ToString());
            Add("-map"); Add("[vout]");
            if (hasAudio) { Add("-map"); Add("[aout]"); }
            Add("-c:v"); Add("libx264"); Add("-preset"); Add("medium"); Add("-crf"); Add("18");
            if (hasAudio) { Add("-c:a"); Add("aac"); Add("-b:a"); Add("192k"); }
            Add("-pix_fmt"); Add("yuv420p"); Add("-movflags"); Add("+faststart");
            Add("-progress"); Add("pipe:1"); Add("-nostats"); Add(dialog.FileName);

            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Kunde inte starta FFmpeg.");
            var stderrTask = process.StandardError.ReadToEndAsync();
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync()) is not null)
            {
                if (line.StartsWith("out_time_ms=", StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan("out_time_ms=".Length), out var outTime))
                {
                    var percent = keptDurationMs > 0 ? Math.Clamp(outTime / 1000d / keptDurationMs * 100d, 0, 100) : 0;
                    StatusText.Text = $"Exporting… {percent:0}%";
                }
            }
            await process.WaitForExitAsync();
            var error = await stderrTask;
            if (process.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "FFmpeg-exporten misslyckades." : error.Trim());
            if (!File.Exists(dialog.FileName) || new FileInfo(dialog.FileName).Length == 0)
                throw new InvalidOperationException("FFmpeg rapporterade att exporten lyckades, men utdatafilen saknas eller är tom.");

            StatusText.Text = $"Export complete: {Path.GetFileName(dialog.FileName)}";
            MessageBox.Show(this, $"The edited video was exported successfully:\n\n{dialog.FileName}",
                "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Export failed.";
            MessageBox.Show(this, ex.Message, "Export error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ExportButton.IsEnabled = true;
            PlaybackStatus.Text = _mediaPlayer?.IsPlaying == true ? "Playing" : "Paused";
            if (wasPlaying) _mediaPlayer?.Play();
        }
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer is null || _currentFile is null) return;
        if (_mediaPlayer.IsPlaying)
        {
            _mediaPlayer.Pause();
            PlaybackStatus.Text = "Paused";
        }
        else
        {
            if (_mediaPlayer.Time >= _mediaPlayer.Length - 100) _mediaPlayer.Time = 0;
            _mediaPlayer.Play();
            PlaybackStatus.Text = "Playing";
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _mediaPlayer?.Stop();
        PlaybackStatus.Text = "Stopped";
    }

    private void NextFrame_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer is null || _currentFile is null) return;
        if (_mediaPlayer.IsPlaying) _mediaPlayer.Pause();
        _mediaPlayer.NextFrame();
        PlaybackStatus.Text = "Frame step";
    }

    private void PreviousFrame_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer is null || _currentFile is null) return;
        if (_mediaPlayer.IsPlaying) _mediaPlayer.Pause();
        var frameMs = Math.Max(1, 1000d / Math.Max(1, _frameRate));
        var target = Math.Max(0, _mediaPlayer.Time - (long)Math.Ceiling(frameMs) - 2);
        _mediaPlayer.Time = target;
        PlaybackStatus.Text = "Frame step";
    }

    private void SeekSlider_MouseDown(object sender, MouseButtonEventArgs e) => _isDraggingSlider = true;

    private void SeekSlider_Released(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = false;
        SeekToSlider();
    }

    private void SeekSlider_KeyUp(object sender, KeyEventArgs e)
    {
        _isDraggingSlider = false;
        SeekToSlider();
    }

    private void SeekToSlider()
    {
        if (_mediaPlayer is null || _currentFile is null) return;
        _mediaPlayer.Time = (long)Math.Round(SeekSlider.Value * 1000d);
        CurrentTimeText.Text = FormatTime(_mediaPlayer.Time);
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CurrentTimeText is null || SeekSlider is null) return;
        if (_isDraggingSlider)
        {
            CurrentTimeText.Text = FormatTime((long)Math.Round(SeekSlider.Value * 1000d));
            PositionStatus.Text = CurrentTimeText.Text;
        }
    }

    private void MarkIn_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer is null || _currentFile is null) return;
        _markInMs = Math.Max(0, _mediaPlayer.Time);
        if (_markOutMs.HasValue && _markOutMs.Value <= _markInMs.Value) _markOutMs = null;
        UpdateMarks();
    }

    private void MarkOut_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer is null || _currentFile is null) return;
        var current = Math.Max(0, _mediaPlayer.Time);
        if (!_markInMs.HasValue)
        {
            MessageBox.Show(this, "Set Mark In before Mark Out.", "No IN point", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (current <= _markInMs.Value)
        {
            MessageBox.Show(this, "The OUT point must be after the IN point.", "Invalid cut range", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _markOutMs = current;
        var mergedIn = _markInMs.Value;
        var mergedOut = _markOutMs.Value;
        var overlaps = _segments.Where(x => x.InMs <= mergedOut && x.OutMs >= mergedIn).ToList();
        foreach (var existing in overlaps)
        {
            mergedIn = Math.Min(mergedIn, existing.InMs);
            mergedOut = Math.Max(mergedOut, existing.OutMs);
            _segments.Remove(existing);
        }
        var segment = new EditSegment(1, mergedIn, mergedOut);
        var insertAt = _segments.ToList().FindIndex(x => x.InMs > segment.InMs);
        if (insertAt < 0) _segments.Add(segment);
        else _segments.Insert(insertAt, segment);
        RenumberSegments();
        _markInMs = null;
        _markOutMs = null;
        UpdateMarks();
        UpdateCutSummary();
        StatusText.Text = "Cut segment added to the edit decision list.";
    }

    private void RemoveCut_Click(object sender, RoutedEventArgs e)
    {
        if (SegmentList.SelectedItem is not EditSegment selected) return;
        _segments.Remove(selected);
        RenumberSegments();
        UpdateCutSummary();
    }

    private void ClearCuts_Click(object sender, RoutedEventArgs e)
    {
        _segments.Clear();
        RenumberSegments();
        UpdateCutSummary();
    }

    private void UpdateMarks()
    {
        MarkSummary.Text = _markInMs.HasValue
            ? $"IN: {FormatTime(_markInMs.Value)} — move to the end of the unwanted section and press Mark Out."
            : "No active IN point";
        if (_markOutMs.HasValue) MarkSummary.Text += $"   OUT: {FormatTime(_markOutMs.Value)}";
    }

    private void UpdateCutSummary()
    {
        var total = _segments.Sum(x => x.OutMs - x.InMs);
        CutSummary.Text = $"{_segments.Count} cuts · {FormatTime(total)} removed";
    }

    private void RenumberSegments()
    {
        for (var i = 0; i < _segments.Count; i++) _segments[i] = _segments[i] with { Number = i + 1 };
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_mediaPlayer is not null) _mediaPlayer.Volume = (int)VolumeSlider.Value;
    }

    private void Window_DragOver(object sender, DragEventArgs e) =>
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            _ = OpenFileAsync(files[0]);
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void About_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        "VideoReDo Reborn 0.3.0\nIndependent VideoReDo TVSuite-inspired editor.\nPlayback powered by LibVLC; media analysis and export powered by FFmpeg/FFprobe.\nNot affiliated with the original VideoReDo developers.",
        "About", MessageBoxButton.OK, MessageBoxImage.Information);

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _playbackTimer.Stop();
        VideoPlayer.MediaPlayer = null;
        _mediaPlayer?.Stop();
        _mediaPlayer?.Dispose();
        _libVlc?.Dispose();
    }

    private static double ParseFrameRate(string value)
    {
        var token = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "25";
        return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) && fps > 0 ? fps : 25.0;
    }

    private static string FormatTime(long milliseconds) =>
        TimeSpan.FromMilliseconds(Math.Max(0, milliseconds)).ToString(@"hh\:mm\:ss\.fff");

    public sealed record EditSegment(int Number, long InMs, long OutMs)
    {
        public string InText => FormatTime(InMs);
        public string OutText => FormatTime(OutMs);
        public string DurationText => FormatTime(OutMs - InMs);
    }
}
