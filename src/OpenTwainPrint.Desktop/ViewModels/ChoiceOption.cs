namespace OpenTwainPrint.Desktop.ViewModels;

/// <summary>UI label for a wire capability value (color, feeder, tray, dpi).</summary>
public sealed class ChoiceOption
{
    public ChoiceOption(string value, string label)
    {
        Value = value;
        Label = label;
    }

    public string Value { get; }
    public string Label { get; }
    public override string ToString() => Label;
}
