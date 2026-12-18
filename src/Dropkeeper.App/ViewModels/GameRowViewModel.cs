using CommunityToolkit.Mvvm.ComponentModel;
using Dropkeeper.App.Resources;
using Dropkeeper.Core.Farming;

namespace Dropkeeper.App.ViewModels;

/// <summary>
/// One game of the main list. Kept across snapshots (updated in place by <see cref="AppId"/>) so the list
/// keeps its scroll position. The cover is a file path; the view turns it into a bitmap.
/// </summary>
public sealed partial class GameRowViewModel : ObservableObject
{
    public GameRowViewModel(GameRow row)
    {
        AppId = row.AppId;
        Update(row);
    }

    public uint AppId { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial int CardsRemaining { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateLabel), nameof(StateBrushKey), nameof(ShowProgress))]
    public partial GameRowState State { get; private set; }

    /// <summary>Picked by the user with "Rodar agora"; its ▶ turns into "back to automatic".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateLabel), nameof(RunNowGlyph), nameof(RunNowTip))]
    public partial bool IsRunNow { get; private set; }

    public string RunNowGlyph => IsRunNow ? Strings.GlyphRunNowCancel : Strings.GlyphRunNow;

    public string RunNowTip => IsRunNow ? Strings.RunNowCancelTip : Strings.RunNowTip;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoursText))]
    public partial double HoursPlayed { get; private set; }

    /// <summary>"12.3 h played", in the UI language's number format.</summary>
    public string HoursText => string.Format(Strings.HoursPlayedFormat, HoursPlayed);

    /// <summary>0..1: hours played toward the threshold.</summary>
    [ObservableProperty]
    public partial double HoursProgress { get; private set; }

    [ObservableProperty]
    public partial string? CoverPath { get; set; }

    public string StateLabel => IsRunNow && State == GameRowState.Dropping ? Strings.StateRunNow : State switch
    {
        GameRowState.Dropping => Strings.StateDropping,
        GameRowState.Accumulating => Strings.StateAccumulating,
        _ => Strings.StateQueued,
    };

    /// <summary>Theme key of the state color; the pill background is the same key with "Soft".</summary>
    public string StateBrushKey => State switch
    {
        GameRowState.Dropping => "Accent",
        GameRowState.Accumulating => "AccentAccum",
        _ => "Neutral",
    };

    public bool ShowProgress => State == GameRowState.Accumulating;

    internal void Update(GameRow row)
    {
        Name = row.Name;
        CardsRemaining = row.CardsRemaining;
        State = row.State;
        IsRunNow = row.IsRunNow;
        HoursProgress = row.HoursProgress;
        HoursPlayed = row.HoursPlayed;
    }
}
