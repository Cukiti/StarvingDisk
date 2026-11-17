using CommunityToolkit.Mvvm.ComponentModel;

namespace StarvingDisk.ViewModels;

public partial class SummaryCardViewModel : ObservableObject
{
    public SummaryCardViewModel(string title, string value, string subtitle, string accentHex)
    {
        Title = title;
        Value = value;
        Subtitle = subtitle;
        AccentHex = accentHex;
    }

    public string Title { get; }
    public string Value { get; }
    public string Subtitle { get; }
    public string AccentHex { get; }
}
