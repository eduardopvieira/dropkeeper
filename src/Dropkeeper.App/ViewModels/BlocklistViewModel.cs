using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dropkeeper.App.Resources;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Storage;

namespace Dropkeeper.App.ViewModels;

/// <summary>A blocked game; the name comes from the latest snapshot when known.</summary>
public sealed record BlockedGame(uint AppId, string Name);

/// <summary>The blocked games, read from the settings, each with "Desbloquear".</summary>
public sealed partial class BlocklistViewModel : ObservableObject
{
    private readonly Farmer _farmer;

    public BlocklistViewModel(SettingsStore store, Farmer farmer)
    {
        _farmer = farmer;
        HashSet<uint> blocked;
        try { blocked = store.Load().Blocked ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            blocked = [];
            ErrorText = Strings.ErrorSettingsBusy;
        }

        var names = farmer.Current.Games.ToDictionary(g => g.AppId, g => g.Name);
        Games = new(blocked
            .Select(id => new BlockedGame(id, names.GetValueOrDefault(id)
                ?? string.Format(CultureInfo.InvariantCulture, Strings.BlockedAppFallback, id)))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase));
    }

    public ObservableCollection<BlockedGame> Games { get; }

    [ObservableProperty]
    public partial string? ErrorText { get; private set; }

    [RelayCommand]
    private void Unblock(uint appId)
    {
        try
        {
            _farmer.Unblock(appId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorText = Strings.ErrorSettingsBusy;
            return;
        }
        ErrorText = null;
        if (Games.FirstOrDefault(g => g.AppId == appId) is { } game) Games.Remove(game);
    }
}
