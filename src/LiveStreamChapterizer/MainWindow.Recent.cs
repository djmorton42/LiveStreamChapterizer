using System;
using System.Linq;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using LiveStreamChapterizer.Controls;
using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer;

/// <summary>The recent-videos menu on the video link: every video worked on, to open again with its settings.</summary>
public partial class MainWindow
{
    private Flyout _recentFlyout = null!;
    private TextBox _recentFilter = null!;
    private StackPanel _recentList = null!;
    private TextBlock _recentEmpty = null!;
    // The video whose settings the form shows, so a link to the same video doesn't refill them.
    private string? _shownVideoId;

    private void SetUpRecentVideos()
    {
        RecentVideoList.AddMissing(_settings.RecentVideos, _settings.Corrections.Keys);

        _recentFilter = new TextBox { PlaceholderText = "Filter by title, date or folder" };
        _recentFilter.TextChanged += (_, _) => ShowRecentVideos();
        _recentList = new StackPanel { Spacing = 2 };
        _recentEmpty = new TextBlock { Margin = new Thickness(8, 4), TextWrapping = TextWrapping.Wrap };
        _recentEmpty.Classes.Add("hint");

        var panel = new StackPanel { Width = 560, Spacing = 8 };
        panel.Children.Add(_recentFilter);
        panel.Children.Add(new ScrollViewer { MaxHeight = 380, Content = _recentList });
        panel.Children.Add(_recentEmpty);

        _recentFlyout = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedRight };
        _recentFlyout.FlyoutPresenterClasses.Add("recentVideos");
        _recentFlyout.Opening += (_, _) =>
        {
            _recentFilter.Text = "";
            ShowRecentVideos();
        };
        _recentFlyout.Opened += (_, _) => _recentFilter.Focus();
        RecentButton.Flyout = _recentFlyout;
    }

    private void ShowRecentVideos()
    {
        var entries = RecentVideoList.Newest(_settings.RecentVideos, _recentFilter.Text);
        _recentList.Children.Clear();
        foreach (var video in entries)
            _recentList.Children.Add(RecentRow(video));

        _recentFilter.IsVisible = _settings.RecentVideos.Count > 0;
        _recentEmpty.IsVisible = entries.Count == 0;
        _recentEmpty.Text = _settings.RecentVideos.Count == 0
            ? "Videos you create chapters for are listed here, to open again with their results folder and corrections."
            : "No recent video matches the filter.";
    }

    private Control RecentRow(RecentVideo video)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Classes.Add("linkRow");

        var corrections = _settings.Corrections.TryGetValue(video.VideoId, out var saved) ? saved.Count : 0;
        var details = string.Join(" · ", new[]
        {
            video.WentLiveDay(),
            video.FolderName(),
            corrections switch { 0 => "", 1 => "1 correction", _ => $"{corrections} corrections" },
        }.Where(part => part.Length > 0));
        if (video.ResultsFolder.Length == 0)
            details = string.Join(" · ", new[] { details, "open it to choose its results folder" }.Where(part => part.Length > 0));

        var title = new TextBlock
        {
            Text = DisplayName(video),
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var subtitle = new TextBlock { Text = details, TextTrimming = TextTrimming.CharacterEllipsis };
        subtitle.Classes.Add("hint");

        var text = new StackPanel { Margin = new Thickness(8, 6), Spacing = 2, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
        text.Children.Add(title);
        text.Children.Add(subtitle);
        if (video.ResultsFolder.Length > 0)
            ToolTip.SetTip(text, video.ResultsFolder);
        text.Tapped += (_, _) => OpenRecent(video);
        row.Children.Add(text);

        // Removing also drops the video's corrections, so it takes a second click.
        var remove = new Button
        {
            Content = new StrokeIcon { Data = (Geometry?)this.FindResource("IconClose"), Width = 14, Height = 14 },
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
        };
        remove.Classes.Add("iconOnly");
        ToolTip.SetTip(remove, "Remove from the list");
        remove.Click += (_, _) =>
        {
            if (remove.Tag is null)
            {
                remove.Tag = "confirm";
                remove.Content = "Remove";
                remove.Width = double.NaN;
                remove.Padding = new Thickness(10, 0);
                remove.Foreground = (IBrush?)this.FindResource("DangerTextBrush");
                ToolTip.SetTip(remove, corrections > 0
                    ? $"Click again to remove it and its timing corrections ({corrections})."
                    : "Click again to remove it.");
            }
            else
            {
                RemoveRecent(video);
            }
        };
        Grid.SetColumn(remove, 1);
        row.Children.Add(remove);
        return row;
    }

    /// <summary>
    /// When the link is changed to a video worked on before, fills in the results folder, time zone and lead-in used
    /// for it. Create chapters is left for the user to click.
    /// </summary>
    private void FillInRememberedSettings()
    {
        var id = YouTubeClient.ExtractVideoId(VideoUrlBox.Text ?? "");
        if (id is null || id == _shownVideoId)
            return;
        _shownVideoId = id;
        if (RecentVideoList.Find(_settings.RecentVideos, id) is not { ResultsFolder.Length: > 0 } video)
            return;

        ClearResults();
        ApplyRemembered(video);
        ShowStatus($"Filled in the results folder, time zone and lead-in used for {DisplayName(video)}. Click Create chapters.");
    }

    private void ApplyRemembered(RecentVideo video)
    {
        ResultsFolderBox.Text = video.ResultsFolder;
        var zoneIndex = _timeZones.FindIndex(z => z.Id == video.TimeZoneId);
        if (zoneIndex >= 0)
            TimeZoneBox.SelectedIndex = zoneIndex;
        LeadInBox.Value = video.LeadInSeconds;
    }

    private static string DisplayName(RecentVideo video) => video.Title.Length > 0 ? video.Title : video.VideoId;

    private async void OpenRecent(RecentVideo video)
    {
        _recentFlyout.Hide();
        ClearResults();
        _shownVideoId = video.VideoId;
        VideoUrlBox.Text = $"https://www.youtube.com/watch?v={video.VideoId}";

        if (video.ResultsFolder.Length == 0)
        {
            ShowStatus("Choose this video's results folder, then click Create chapters.");
            return;
        }
        ApplyRemembered(video);

        if (!Directory.Exists(video.ResultsFolder))
        {
            ShowError($"This video's results folder was not found: {video.ResultsFolder}. Browse to where it is now, then click Create chapters.");
            return;
        }
        await CreateChaptersAsync(video.SavedStream());
    }

    private void RemoveRecent(RecentVideo video)
    {
        _settings.RecentVideos.Remove(video);
        _settings.Corrections.Remove(video.VideoId);
        if (_correctionsVideoId == video.VideoId)
        {
            LoadCorrections(video.VideoId);
            Recompute();
        }
        _settings.Save();
        ShowRecentVideos();
    }

    /// <summary>Empties the chapters, links and band, so a video that fails to open does not show the last one's.</summary>
    private void ClearResults()
    {
        _stream = null;
        PreviewBox.Text = "";
        ShowLinks([], "");
        CopyButton.IsEnabled = false;
        DescriptionLengthText.IsVisible = false;
        ChapterCountText.Text = "–";
        BandTitleText.Text = "Live Stream Chapterizer";
        BandSubtitleText.Text = "YouTube chapters from FinishLynx race start times";
    }
}
