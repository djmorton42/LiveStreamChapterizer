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

    public MainWindow()
    {
        InitializeComponent();

        TimeZoneBox.ItemsSource = _timeZones.Select(z => z.DisplayName).ToList();

        VideoUrlBox.Text = _settings.VideoUrl;
        ApiKeyBox.Text = string.IsNullOrEmpty(_settings.ApiKey)
            ? Environment.GetEnvironmentVariable("YOUTUBE_API_KEY") ?? ""
            : _settings.ApiKey;
        ResultsFolderBox.Text = _settings.ResultsFolder;
        OutputFileBox.Text = _settings.OutputFile;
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
            DescriptionLengthText.IsVisible = PreviewTabs.SelectedIndex == 0 && !string.IsNullOrEmpty(PreviewBox.Text);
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
        _settings.OutputFile = OutputFileBox.Text ?? "";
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

    private async void BrowseOutput_Click(object? sender, RoutedEventArgs e)
    {
        var current = OutputFileBox.Text;
        var start = await TryGetFolder(string.IsNullOrWhiteSpace(current) ? ResultsFolderBox.Text : Path.GetDirectoryName(current));
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save YouTube chapter file",
            SuggestedFileName = string.IsNullOrWhiteSpace(current) ? "chapters.txt" : Path.GetFileName(current),
            SuggestedStartLocation = start,
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType("Text file") { Patterns = ["*.txt"] }],
        });
        if (file?.TryGetLocalPath() is { } path)
            OutputFileBox.Text = path;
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
        var output = OutputFileBox.Text?.Trim() ?? "";

        if (videoUrl.Length == 0) { ShowError("Enter the YouTube video link."); return; }
        if (!Directory.Exists(folder)) { ShowError("The results folder does not exist."); return; }
        if (output.Length == 0) { ShowError("Choose an output file."); return; }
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

            var options = new ChapterOptions
            {
                MeetTimeZone = _timeZones[TimeZoneBox.SelectedIndex],
                LeadIn = TimeSpan.FromSeconds((double)(LeadInBox.Value ?? 0)),
            };
            var result = ChapterBuilder.Build(stream.ActualStartUtc, stream.ActualEndUtc, races, options);
            var text = ChapterBuilder.Format(result.Chapters);

            var linksFile = ChapterBuilder.LinksFilePath(output);
            await File.WriteAllTextAsync(output, text, new UTF8Encoding(false));
            var links = ChapterBuilder.FormatLinks(result.Chapters, stream.VideoId);
            await File.WriteAllTextAsync(linksFile, links, new UTF8Encoding(false));
            LinksBox.Text = links;
            PreviewBox.Text = text;
            CopyButton.IsEnabled = true;
            ShowDescriptionLength(text);

            var zone = options.MeetTimeZone;
            var localStart = TimeZoneInfo.ConvertTime(stream.ActualStartUtc, zone);
            var zoneName = zone.IsDaylightSavingTime(localStart) ? zone.DaylightName : zone.StandardName;
            ChapterCountText.Text = result.Chapters.Count.ToString();
            BandTitleText.Text = string.IsNullOrWhiteSpace(stream.Title) ? stream.VideoId : stream.Title;
            BandSubtitleText.Text = $"Went live {localStart:dddd d MMMM yyyy, HH:mm:ss} ({zoneName})";

            var status = new StringBuilder($"Wrote {result.Chapters.Count} chapters from {races.Count} races to {output}, and links to each chapter to {linksFile}.");
            var descriptionWarnings = ChapterBuilder.DescriptionWarnings(text);
            var warn = skipped.Count + result.Warnings.Count + descriptionWarnings.Count > 0;
            if (stream.Source == StartTimeSource.YouTubeApi)
                status.Append(" Start time from the YouTube API.");
            else if (stream.ApiError is null)
                status.Append(" Start time from the video's public page (no API key).");
            else
            {
                status.Append(" Start time from the video's public page, because the YouTube API failed: ").Append(stream.ApiError);
                warn = true;
            }
            foreach (var s in skipped) status.Append("\nSkipped ").Append(s);
            foreach (var w in result.Warnings.Concat(descriptionWarnings)) status.Append('\n').Append(w);
            ShowStatus(status.ToString(), warn ? MessageKind.Warning : MessageKind.Success);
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
