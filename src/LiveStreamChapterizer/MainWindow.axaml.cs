using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using LiveStreamChapterizer.Controls;
using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer;

public partial class MainWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly List<TimeZoneInfo> _timeZones = TimeZoneInfo.GetSystemTimeZones().ToList();

    // The last stream and races read by Create chapters. Corrections and the lead-in recompute the chapters from these
    // without going back to YouTube or the results folder.
    private LiveStreamInfo? _stream;
    private List<RaceStart> _races = [];
    private List<string> _skipped = [];
    private List<string> _streamRaceIds = [];
    private readonly List<CorrectionRow> _correctionRows = [];
    private string? _correctionsVideoId;
    private bool _loadingCorrections;

    public MainWindow()
    {
        InitializeComponent();

        TimeZoneBox.ItemsSource = _timeZones.Select(z => z.DisplayName).ToList();

        VideoUrlBox.Text = _settings.VideoUrl;
        ApiKeyBox.Text = string.IsNullOrEmpty(_settings.ApiKey)
            ? Environment.GetEnvironmentVariable("YOUTUBE_API_KEY") ?? ""
            : _settings.ApiKey;
        ResultsFolderBox.Text = _settings.ResultsFolder;
        LeadInBox.Value = _settings.LeadInSeconds;
        var zoneIndex = _timeZones.FindIndex(z => z.Id == _settings.TimeZoneId);
        if (zoneIndex < 0) zoneIndex = _timeZones.FindIndex(z => z.Id == LocalTimeZoneId());
        // Last resort: any zone with the same offsets and daylight saving rules.
        if (zoneIndex < 0) zoneIndex = _timeZones.FindIndex(z => z.HasSameRules(TimeZoneInfo.Local));
        TimeZoneBox.SelectedIndex = zoneIndex;

        Closing += (_, _) => SaveSettings();
        KeyDown += MainWindow_KeyDown;
        // The description length is about the chapter list, so it shows only on that tab.
        PreviewTabs.SelectionChanged += (_, _) =>
        {
            DescriptionLengthText.IsVisible = PreviewTabs.SelectedIndex == 0 && !string.IsNullOrEmpty(PreviewBox.Text);
            CopyButton.IsVisible = PreviewTabs.SelectedIndex != 2;
        };
        LeadInBox.ValueChanged += (_, _) => Recompute();
        TimeZoneBox.SelectionChanged += (_, _) => Recompute();
        ToolTip.SetTip(ExitButton, OperatingSystem.IsMacOS() ? "Exit (⌘Q)" : "Exit (Ctrl+Q)");
    }

    /// <summary>
    /// The IANA id of this computer's time zone. On macOS, .NET can report the wrong id: /usr/share/zoneinfo is a link
    /// to /var/db/timezone/zoneinfo, so .NET fails to read the name from the /etc/localtime link and instead picks the
    /// first zone file with the same bytes (e.g. America/Nipigon for America/Toronto), which may not be in the zone list.
    /// Reading the link target ourselves gives the zone that is actually set.
    /// </summary>
    private static string LocalTimeZoneId()
    {
        // An explicit TZ variable is what .NET (and every other program) honours first.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TZ")) && !OperatingSystem.IsWindows())
        {
            try
            {
                var target = new FileInfo("/etc/localtime").LinkTarget;
                const string marker = "/zoneinfo/";
                var at = target?.LastIndexOf(marker, StringComparison.Ordinal) ?? -1;
                if (at >= 0)
                    return target![(at + marker.Length)..];
            }
            catch (IOException)
            {
                // Not a link, or unreadable: use what .NET reports.
            }
        }
        return TimeZoneInfo.Local.Id;
    }

    private void SaveSettings()
    {
        _settings.VideoUrl = VideoUrlBox.Text ?? "";
        _settings.ApiKey = ApiKeyBox.Text ?? "";
        _settings.ResultsFolder = ResultsFolderBox.Text ?? "";
        _settings.LeadInSeconds = (int)(LeadInBox.Value ?? 0);
        if (TimeZoneBox.SelectedIndex >= 0)
            _settings.TimeZoneId = _timeZones[TimeZoneBox.SelectedIndex].Id;
        _settings.Save();
    }

    private async void BrowseResults_Click(object? sender, RoutedEventArgs e)
    {
        var start = await TryGetFolder(ResultsFolderBox.Text);
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select the folder containing the .lif result files",
            SuggestedStartLocation = start,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            ResultsFolderBox.Text = path;
    }

    private async Task<IStorageFolder?> TryGetFolder(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Directory.Exists(path)
            ? await StorageProvider.TryGetFolderFromPathAsync(path)
            : null;

    private async void Generate_Click(object? sender, RoutedEventArgs e)
    {
        var videoUrl = VideoUrlBox.Text?.Trim() ?? "";
        var apiKey = ApiKeyBox.Text?.Trim() ?? "";
        var folder = ResultsFolderBox.Text?.Trim() ?? "";

        if (videoUrl.Length == 0) { ShowError("Enter the YouTube video link."); return; }
        if (!Directory.Exists(folder)) { ShowError("The results folder does not exist."); return; }
        if (TimeZoneBox.SelectedIndex < 0) { ShowError("Choose the meet's time zone."); return; }

        SaveSettings();
        GenerateButton.IsEnabled = false;
        CopyButton.IsEnabled = false;
        ShowStatus("Looking up the livestream start time…");
        try
        {
            var stream = await new YouTubeClient(Http).GetLiveStreamStartAsync(videoUrl, apiKey);

            var skipped = new List<string>();
            var races = await Task.Run(() => LifReader.ReadFolder(folder, skipped));
            if (races.Count == 0)
            {
                ShowError($"No .lif files with start times were found in {folder}.");
                return;
            }

            _stream = stream;
            _races = races;
            _skipped = skipped;
            // The races in this stream, in start order, for the corrections' race lists.
            _streamRaceIds = ChapterBuilder.Build(stream.ActualStartUtc, stream.ActualEndUtc, races,
                    new ChapterOptions { MeetTimeZone = _timeZones[TimeZoneBox.SelectedIndex] })
                .Races.Select(r => r.RaceId).ToList();
            foreach (var row in _correctionRows)
                row.SetRaces(_streamRaceIds);
            AddCorrectionButton.IsEnabled = true;
            ToolTip.SetTip(AddCorrectionButton, null);
            if (_correctionsVideoId != stream.VideoId)
                LoadCorrections(stream.VideoId);
            Recompute();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            GenerateButton.IsEnabled = true;
        }
    }

    /// <summary>Builds the chapters from the last stream and races with the current lead-in, time zone and corrections.</summary>
    private void Recompute()
    {
        if (_stream is not { } stream || _loadingCorrections || TimeZoneBox.SelectedIndex < 0)
            return;

        var options = new ChapterOptions
        {
            MeetTimeZone = _timeZones[TimeZoneBox.SelectedIndex],
            LeadIn = TimeSpan.FromSeconds((double)(LeadInBox.Value ?? 0)),
            Corrections = _correctionRows
                .Select(r => r.TryGetCorrection())
                .OfType<TimingCorrection>()
                .ToList(),
        };
        var result = ChapterBuilder.Build(stream.ActualStartUtc, stream.ActualEndUtc, _races, options);
        var text = ChapterBuilder.Format(result.Chapters);

        PreviewBox.Text = text;
        LinksBox.Text = ChapterBuilder.FormatLinks(result.Chapters, stream.VideoId);
        CopyButton.IsEnabled = true;
        ShowDescriptionLength(text);
        UpdateCorrectionRows(result);
        SaveCorrections();

        var zone = options.MeetTimeZone;
        var localStart = TimeZoneInfo.ConvertTime(stream.ActualStartUtc, zone);
        var zoneName = zone.IsDaylightSavingTime(localStart) ? zone.DaylightName : zone.StandardName;
        ChapterCountText.Text = result.Chapters.Count.ToString();
        BandTitleText.Text = string.IsNullOrWhiteSpace(stream.Title) ? stream.VideoId : stream.Title;
        BandSubtitleText.Text = $"Went live {localStart:dddd d MMMM yyyy, HH:mm:ss} ({zoneName})";

        var status = new StringBuilder($"Created {result.Chapters.Count} chapters from {result.Races.Count} races. Copy them into the video description.");
        var descriptionWarnings = ChapterBuilder.DescriptionWarnings(text);
        var warn = _skipped.Count + result.Warnings.Count + descriptionWarnings.Count > 0;
        if (stream.Source == StartTimeSource.YouTubeApi)
            status.Append(" Start time from the YouTube API.");
        else if (stream.ApiError is null)
            status.Append(" Start time from the video's public page (no API key).");
        else
        {
            status.Append(" Start time from the video's public page, because the YouTube API failed: ").Append(stream.ApiError);
            warn = true;
        }

        // A recording shorter than the time the stream was live lost that time (a dropout): later races are late.
        if (stream.LostTime is { } lost && lost > LostTimeThreshold)
        {
            var corrected = result.Races.Count > 0 ? -result.Races[^1].Shift : TimeSpan.Zero;
            if (options.Corrections.Count == 0)
            {
                status.Append($"\nThe recording is {FormatDuration(lost)} shorter than the stream was live, so part of it was cut out " +
                              "(usually a dropout and reconnect). Races after that point will be late: add a correction on the " +
                              "Timing corrections tab for the first race after each dropout.");
                warn = true;
            }
            else
            {
                status.Append($"\nThe recording lost {FormatDuration(lost)}; your corrections move the last races by {FormatDuration(corrected)}.");
            }
        }

        foreach (var s in _skipped) status.Append("\nSkipped ").Append(s);
        foreach (var w in result.Warnings.Concat(descriptionWarnings)) status.Append('\n').Append(w);
        ShowStatus(status.ToString(), warn ? MessageKind.Warning : MessageKind.Success);
    }

    /// <summary>Less than this between the live time and the recording's length is normal (the encoder stopping).</summary>
    private static readonly TimeSpan LostTimeThreshold = TimeSpan.FromSeconds(10);

    private static string FormatDuration(TimeSpan t)
    {
        var seconds = (int)Math.Round(Math.Abs(t.TotalSeconds));
        return seconds >= 60 ? $"{seconds / 60} min {seconds % 60} s" : $"{seconds} s";
    }

    // ===== Timing corrections =====

    private void AddCorrection_Click(object? sender, RoutedEventArgs e)
    {
        var row = AddCorrectionRow(null, "");
        row.RaceBox.Focus();
    }

    private CorrectionRow AddCorrectionRow(string? raceId, string gunAt)
    {
        var row = new CorrectionRow(this);
        row.SetRaces(_streamRaceIds);
        row.RaceBox.SelectedItem = raceId;
        row.TimeBox.Text = gunAt;
        _correctionRows.Add(row);
        CorrectionRows.Children.Add(row.Root);
        return row;
    }

    internal void RemoveCorrectionRow(CorrectionRow row)
    {
        _correctionRows.Remove(row);
        CorrectionRows.Children.Remove(row.Root);
        Recompute();
    }

    internal void CorrectionChanged() => Recompute();

    private void LoadCorrections(string videoId)
    {
        _loadingCorrections = true;
        try
        {
            _correctionRows.Clear();
            CorrectionRows.Children.Clear();
            if (_settings.Corrections.TryGetValue(videoId, out var saved))
                foreach (var c in saved)
                    AddCorrectionRow(c.RaceId, c.GunAt);
            _correctionsVideoId = videoId;
        }
        finally
        {
            _loadingCorrections = false;
        }
    }

    private void SaveCorrections()
    {
        if (_correctionsVideoId is null)
            return;
        var saved = _correctionRows
            .Where(r => r.RaceId is not null || !string.IsNullOrWhiteSpace(r.TimeBox.Text))
            .Select(r => new SavedCorrection { RaceId = r.RaceId ?? "", GunAt = r.TimeBox.Text?.Trim() ?? "" })
            .ToList();
        if (saved.Count > 0)
            _settings.Corrections[_correctionsVideoId] = saved;
        else
            _settings.Corrections.Remove(_correctionsVideoId);
        _settings.Save();
    }

    private void UpdateCorrectionRows(ChapterResult result)
    {
        var placed = result.Races.ToDictionary(r => r.RaceId, StringComparer.OrdinalIgnoreCase);
        foreach (var row in _correctionRows)
        {
            if (row.RaceId is null)
                row.ShowEffect("Choose the first race after a dropout.", isError: false);
            else if (!ChapterBuilder.TryParseVideoTime(row.TimeBox.Text, out _))
                row.ShowEffect(string.IsNullOrWhiteSpace(row.TimeBox.Text)
                    ? $"Find {row.RaceId}'s starting gun in the video and enter the time."
                    : "Enter the time as H:MM:SS, or paste a YouTube link with t=.", isError: !string.IsNullOrWhiteSpace(row.TimeBox.Text));
            else if (!placed.TryGetValue(row.RaceId, out var race))
                row.ShowEffect($"Race {row.RaceId} is not in this stream.", isError: true);
            else
                row.ShowEffect($"Expected at {ChapterBuilder.FormatOffset(race.PredictedGun)}; this and later races move {ChapterBuilder.FormatShift(race.Shift)}.", isError: false);
        }
    }

    private void ShowDescriptionLength(string chapterText)
    {
        var length = ChapterBuilder.DescriptionLength(chapterText);
        DescriptionLengthText.Text = $"{length:N0} / {ChapterBuilder.YouTubeDescriptionLimit:N0} characters";
        DescriptionLengthText.Foreground = length > ChapterBuilder.YouTubeDescriptionLimit
            ? (IBrush)this.FindResource("ErrorTextBrush")!
            : length > ChapterBuilder.DescriptionNearLimit
                ? (IBrush)this.FindResource("WarningTextBrush")!
                : (IBrush)this.FindResource("TextMutedBrush")!;
        DescriptionLengthText.FontWeight = length > ChapterBuilder.DescriptionNearLimit ? FontWeight.SemiBold : FontWeight.Normal;
        DescriptionLengthText.IsVisible = PreviewTabs.SelectedIndex == 0;
    }

    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    /// <summary>Ctrl+Q exits on Windows and Linux. macOS gets ⌘Q from its standard app menu.</summary>
    private void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!OperatingSystem.IsMacOS() && e.Key == Key.Q && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            Close();
        }
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        // Copy whatever the selected tab shows: the chapter list or the links.
        var showingLinks = PreviewTabs.SelectedIndex == 1;
        var text = showingLinks ? LinksBox.Text : PreviewBox.Text;
        if (Clipboard is { } clipboard && !string.IsNullOrEmpty(text))
        {
            await clipboard.SetTextAsync(text);
            ShowStatus(showingLinks
                ? "Chapter links copied to the clipboard."
                : "Chapters copied to the clipboard. Paste them into the video description.", MessageKind.Success);
        }
    }

    private void ShowStatus(string message, MessageKind kind = MessageKind.Info)
    {
        StatusBar.Text = message;
        StatusBar.Kind = kind;
        StatusBar.IsVisible = true;
    }

    private void ShowError(string message) => ShowStatus(message, MessageKind.Error);
}
