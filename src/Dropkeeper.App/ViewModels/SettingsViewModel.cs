using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dropkeeper.App.Resources;
using Dropkeeper.App.Services;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Storage;

namespace Dropkeeper.App.ViewModels;

/// <summary>
/// The farm settings. Values are clamped as they are set; saving writes the settings file and asks the
/// Farmer to read everything again, which replans with the new settings.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly Farmer _farmer;

    public SettingsViewModel(SettingsStore store, Farmer farmer)
    {
        _store = store;
        _farmer = farmer;
        Settings s;
        try { s = store.Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { s = new Settings(); }
        HoursUntilCardDrops = s.HoursUntilCardDrops;
        IdleRecheckHours = s.IdleRecheckHours;
        MaxConcurrentGames = s.MaxConcurrentGames;
        SoloHoursPerGame = s.SoloHoursPerGame;
        CheckForUpdates = s.CheckForUpdates;
        NotifyCardDrops = s.NotifyCardDrops;
        var language = Localization.Normalize(s.Language);
        LanguageIndex = Math.Max(0, Localization.Languages.ToList().FindIndex(l => l.Code == language));
    }

    /// <summary>The names shown in the language box, in <see cref="Localization.Languages"/> order.</summary>
    public IReadOnlyList<string> LanguageNames { get; } = Localization.Languages.Select(l => l.Name).ToList();

    /// <summary>Index into <see cref="LanguageNames"/>; out-of-range values fall back to English.</summary>
    public int LanguageIndex
    {
        get;
        set => SetProperty(ref field, value >= 0 && value < Localization.Languages.Count ? value : 0);
    }

    /// <summary>Raised after a successful save, so the window closes.</summary>
    public event Action? Saved;

    /// <summary>0 to 10 in steps of 0.5.</summary>
    public double HoursUntilCardDrops
    {
        get;
        set => SetProperty(ref field, double.IsNaN(value) ? 3 : Math.Clamp(Math.Round(value * 2, MidpointRounding.AwayFromZero) / 2, 0, 10));
    }

    /// <summary>1 to 48.</summary>
    public int IdleRecheckHours
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 1, 48));
    }

    /// <summary>1 to 32 (Steam's limit).</summary>
    public int MaxConcurrentGames
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 1, 32));
    }

    /// <summary>1 to 24.</summary>
    public int SoloHoursPerGame
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 1, 24));
    }

    [ObservableProperty]
    public partial bool CheckForUpdates { get; set; }

    [ObservableProperty]
    public partial bool NotifyCardDrops { get; set; }

    [ObservableProperty]
    public partial string? ErrorText { get; private set; }

    [RelayCommand]
    private void Save()
    {
        try
        {
            var s = _store.Load();
            s.HoursUntilCardDrops = HoursUntilCardDrops;
            s.IdleRecheckHours = IdleRecheckHours;
            s.MaxConcurrentGames = MaxConcurrentGames;
            s.SoloHoursPerGame = SoloHoursPerGame;
            s.Language = Localization.Languages[LanguageIndex].Code;
            s.CheckForUpdates = CheckForUpdates;
            s.NotifyCardDrops = NotifyCardDrops;
            _store.Save(s);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorText = Strings.ErrorSettingsBusy;
            return;
        }
        ErrorText = null;
        _ = _farmer.ApplySettingsAsync(); // reloads them, and drops any "Rodar agora"
        Saved?.Invoke();
    }
}
