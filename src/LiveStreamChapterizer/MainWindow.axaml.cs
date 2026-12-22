using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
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
        IncludeRaceIdBox.IsChecked = _settings.IncludeRaceId;
        var zoneIndex = _timeZones.FindIndex(z => z.Id == _settings.TimeZoneId);
        if (zoneIndex < 0) zoneIndex = _timeZones.FindIndex(z => z.Id == TimeZoneInfo.Local.Id);
        TimeZoneBox.SelectedIndex = zoneIndex;

        Closing += (_, _) => SaveSettings();
    }

    private void SaveSettings()
    {
        _settings.VideoUrl = VideoUrlBox.Text ?? "";
        _settings.ApiKey = ApiKeyBox.Text ?? "";
        _settings.ResultsFolder = ResultsFolderBox.Text ?? "";
        _settings.OutputFile = OutputFileBox.Text ?? "";
        _settings.LeadInSeconds = (int)(LeadInBox.Value ?? 0);
        _settings.IncludeRaceId = IncludeRaceIdBox.IsChecked == true;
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
        if (apiKey.Length == 0) { ShowError("Enter a YouTube Data API v3 key."); return; }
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
                IncludeRaceId = IncludeRaceIdBox.IsChecked == true,
            };
            var result = ChapterBuilder.Build(stream.ActualStartUtc, races, options);
            var text = ChapterBuilder.Format(result.Chapters);

            await File.WriteAllTextAsync(output, text, new UTF8Encoding(false));
            PreviewBox.Text = text;
            CopyButton.IsEnabled = true;

            var localStart = TimeZoneInfo.ConvertTime(stream.ActualStartUtc, options.MeetTimeZone);
            var status = new StringBuilder()
                .Append($"\"{stream.Title}\" went live {localStart:yyyy-MM-dd HH:mm:ss} ({(options.MeetTimeZone.IsDaylightSavingTime(localStart) ? options.MeetTimeZone.DaylightName : options.MeetTimeZone.StandardName)}). ")
                .Append($"Wrote {result.Chapters.Count} chapters from {races.Count} races to {output}.");
            foreach (var s in skipped) status.Append("\nSkipped ").Append(s);
            foreach (var w in result.Warnings) status.Append('\n').Append(w);
            ShowStatus(status.ToString(), skipped.Count + result.Warnings.Count > 0 ? Brushes.DarkOrange : Brushes.DarkGreen);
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

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is { } clipboard && !string.IsNullOrEmpty(PreviewBox.Text))
        {
            await clipboard.SetTextAsync(PreviewBox.Text);
            ShowStatus("Chapters copied to the clipboard; paste them into the video description.", Brushes.DarkGreen);
        }
    }

    private void ShowStatus(string message, IBrush? brush = null)
    {
        StatusText.Text = message;
        StatusText.Foreground = brush ?? Brushes.Black;
    }

    private void ShowError(string message) => ShowStatus(message, Brushes.Firebrick);
}
