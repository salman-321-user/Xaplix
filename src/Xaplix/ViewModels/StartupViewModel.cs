using System.Collections.ObjectModel;
using System.Security;
using System.Windows;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;
using Xaplix.Services;

namespace Xaplix.ViewModels;

public sealed class StartupViewModel : ObservableObject, IActivatable
{
    private bool _loaded;
    private bool _isBusy;
    private string _summary = "Loading startup apps…";

    public StartupViewModel()
    {
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        ToggleCommand = new RelayCommand(Toggle);
        OpenLocationCommand = new RelayCommand(p =>
        {
            if (p is StartupItem item)
            {
                ShellHelper.ShowInExplorer(item.FilePath);
            }
        });
    }

    public ObservableCollection<StartupItem> Items { get; } = new();

    public AsyncRelayCommand RefreshCommand { get; }
    public ICommand ToggleCommand { get; }
    public ICommand OpenLocationCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public void OnActivated()
    {
        if (!_loaded)
        {
            RefreshCommand.Execute(null);
        }
    }

    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var items = await Task.Run(StartupService.GetItems);
            Items.Clear();
            foreach (var item in items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Items.Add(item);
            }

            _loaded = true;
            UpdateSummary();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Toggle(object? parameter)
    {
        if (parameter is not StartupItem item)
        {
            return;
        }

        // The switch has already flipped visually; the model still holds the old value.
        bool enable = !item.IsEnabled;
        try
        {
            StartupService.SetEnabled(item, enable);
            item.IsEnabled = enable;
            UpdateSummary();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            item.Refresh();
            MessageBox.Show(
                $"\"{item.Name}\" starts for all users, so changing it needs administrator rights.\n\nUse \"Run as administrator\" in the sidebar and try again.",
                "Xaplix", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            item.Refresh();
            MessageBox.Show($"Could not change \"{item.Name}\".\n\n{ex.Message}", "Xaplix",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void UpdateSummary()
    {
        int enabled = Items.Count(i => i.IsEnabled);
        Summary = Items.Count == 0
            ? "No startup apps found."
            : $"{Items.Count} startup apps · {enabled} enabled · {Items.Count - enabled} disabled";
    }
}
