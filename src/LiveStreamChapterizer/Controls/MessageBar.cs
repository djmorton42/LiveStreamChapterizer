using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace LiveStreamChapterizer.Controls;

public enum MessageKind { Info, Success, Warning, Error }

/// <summary>
/// A message with an icon and a colour for its kind, as in GcpvLynx. The look is in <c>Styles/Controls.axaml</c>.
/// </summary>
public class MessageBar : TemplatedControl
{
    public static readonly StyledProperty<MessageKind> KindProperty =
        AvaloniaProperty.Register<MessageBar, MessageKind>(nameof(Kind));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<MessageBar, string?>(nameof(Text));

    public MessageKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public MessageBar() => SetKindClasses(Kind);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty)
            SetKindClasses(change.GetNewValue<MessageKind>());
    }

    private void SetKindClasses(MessageKind kind)
    {
        PseudoClasses.Set(":info", kind == MessageKind.Info);
        PseudoClasses.Set(":success", kind == MessageKind.Success);
        PseudoClasses.Set(":warning", kind == MessageKind.Warning);
        PseudoClasses.Set(":error", kind == MessageKind.Error);
    }
}
