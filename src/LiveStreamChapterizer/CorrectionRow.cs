using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using LiveStreamChapterizer.Controls;
using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer;

/// <summary>One row of the Timing corrections tab: a race, where its gun is in the video, and the effect.</summary>
internal sealed class CorrectionRow
{
    public Grid Root { get; }
    public ComboBox RaceBox { get; }
    public TextBox TimeBox { get; }
    private readonly TextBlock _effect;
    private readonly MainWindow _owner;

    public CorrectionRow(MainWindow owner)
    {
        _owner = owner;
        Root = new Grid { ColumnDefinitions = new ColumnDefinitions("140,220,*,32"), ColumnSpacing = 10 };

        RaceBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Race" };
        RaceBox.SelectionChanged += (_, _) => _owner.CorrectionChanged();
        Root.Children.Add(RaceBox);

        TimeBox = new TextBox { PlaceholderText = "1:23:45 or a YouTube link" };
        TimeBox.Classes.Add("mono");
        TimeBox.LostFocus += (_, _) => _owner.CorrectionChanged();
        TimeBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _owner.CorrectionChanged();
            }
        };
        Grid.SetColumn(TimeBox, 1);
        Root.Children.Add(TimeBox);

        _effect = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _effect.Classes.Add("hint");
        Grid.SetColumn(_effect, 2);
        Root.Children.Add(_effect);

        var remove = new Button { Content = new StrokeIcon { Data = (Geometry?)owner.FindResource("IconClose"), Width = 14, Height = 14 } };
        remove.Classes.Add("iconOnly");
        ToolTip.SetTip(remove, "Remove this correction");
        remove.Click += (_, _) => _owner.RemoveCorrectionRow(this);
        Grid.SetColumn(remove, 3);
        Root.Children.Add(remove);
    }

    public string? RaceId => RaceBox.SelectedItem as string;

    /// <summary>Sets the races to choose from, keeping the chosen one.</summary>
    public void SetRaces(IEnumerable<string> raceIds)
    {
        var chosen = RaceId;
        var list = raceIds.Distinct().ToList();
        if (chosen is not null && !list.Contains(chosen))
            list.Insert(0, chosen);
        RaceBox.ItemsSource = list;
        RaceBox.SelectedItem = chosen;
    }

    public TimingCorrection? TryGetCorrection() =>
        RaceId is { } id && ChapterBuilder.TryParseVideoTime(TimeBox.Text, out var gun) ? new TimingCorrection(id, gun) : null;

    public void ShowEffect(string text, bool isError)
    {
        _effect.Text = text;
        _effect.Foreground = (IBrush?)_owner.FindResource(isError ? "ErrorTextBrush" : "TextMutedBrush");
    }
}
