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
        DelayCommand = new RelayCommand(ToggleDelay, p => p is StartupItem { CanDelay: true });
        OpenLocationCommand = new RelayCommand(p =>
        {
            if (p is StartupItem item)
            {
                ShellHelper.ShowInExplorer(item.FilePath);
            }
        });
    }

    public BulkObservableCollection<StartupItem> Items { get; } = new();

    public AsyncRelayCommand RefreshCommand { get; }
    public ICommand ToggleCommand { get; }
    public ICommand DelayCommand { get; }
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
            var items = await Task.Run(() =>
            {
                var all = StartupService.GetItems();
                all.AddRange(ScheduledTasksService.GetItems());

                // Items the user delayed are turned off in Windows and started by Xaplix instead.
                var delayed = SettingsService.Load().DelayedStartups;
                foreach (var item in all)
                {
                    item.IsDelayed = delayed.Any(d => d.Name == item.Name && d.Command == item.Command);
                }

                return all;
            });
            Items.ReplaceAll(items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase));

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
            if (item.IsDelayed)
            {
                // Switching a delayed app on or off: it goes back to being a normal startup app.
                RemoveDelay(item);
            }

            if (item.TaskPath is { } task)
            {
                ScheduledTasksService.SetEnabled(task, enable);
            }
            else
            {
                StartupService.SetEnabled(item, enable);
            }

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

    private void ToggleDelay(object? parameter)
    {
        if (parameter is not StartupItem item)
        {
            return;
        }

        try
        {
            if (item.IsDelayed)
            {
                RemoveDelay(item);
                StartupService.SetEnabled(item, true);
                item.IsEnabled = true;
            }
            else
            {
                var answer = MessageBox.Show(
                    $"Start \"{item.Name}\" one minute after you sign in, instead of straight away?\n\nYour PC is ready to use sooner. Xaplix starts the app for you, so Xaplix will start with Windows too.",
                    "Xaplix · Delay startup app", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }

                StartupService.SetEnabled(item, false);
                item.IsEnabled = false;
                SettingsService.Update(s => s.DelayedStartups.Add(new DelayedStartup { Name = item.Name, Command = item.Command }));
                item.IsDelayed = true;
                if (!InstallService.StartsWithWindows)
                {
                    InstallService.SetStartWithWindows(true);
                }
            }

            UpdateSummary();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            MessageBox.Show(
                $"\"{item.Name}\" starts for all users, so changing it needs administrator rights.\n\nUse \"Run as administrator\" in the sidebar and try again.",
                "Xaplix", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private static void RemoveDelay(StartupItem item)
    {
        SettingsService.Update(s => s.DelayedStartups.RemoveAll(d => d.Name == item.Name && d.Command == item.Command));
        item.IsDelayed = false;
    }

    private void UpdateSummary()
    {
        int enabled = Items.Count(i => i.IsEnabled);
        int delayed = Items.Count(i => i.IsDelayed);
        Summary = Items.Count == 0
            ? "No startup apps found."
            : $"{Items.Count} startup apps · {enabled} enabled · {delayed} delayed · {Items.Count - enabled - delayed} disabled";
    }
}
