using System.Windows;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Services;

namespace Xaplix.ViewModels;

/// <summary>One line in the history list.</summary>
public sealed record HistoryRow(DateTime Time, string Kind, string Details, string Amount, bool IsDiskSpace)
{
    public string TimeText => Time.ToString("d MMM yyyy, HH:mm");
}

public sealed class HistoryViewModel : ObservableObject, IActivatable
{
    private bool _dirty = true;
    private string _freedMonth = "0 B";
    private string _freedYear = "0 B";
    private string _freedTotal = "0 B";
    private string _actionCount = "0";

    public HistoryViewModel()
    {
        HistoryService.Changed += () => _dirty = true;
        ClearCommand = new RelayCommand(() =>
        {
            if (MessageBox.Show("Clear the history? The totals on the dashboard are kept.", "Xaplix",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                HistoryService.Clear();
                Load();
            }
        }, () => Rows.Count > 0);
    }

    public BulkObservableCollection<HistoryRow> Rows { get; } = new();
    public ICommand ClearCommand { get; }

    public string FreedMonth { get => _freedMonth; private set => SetProperty(ref _freedMonth, value); }
    public string FreedYear { get => _freedYear; private set => SetProperty(ref _freedYear, value); }
    public string FreedTotal { get => _freedTotal; private set => SetProperty(ref _freedTotal, value); }
    public string ActionCount { get => _actionCount; private set => SetProperty(ref _actionCount, value); }

    public void OnActivated()
    {
        if (_dirty)
        {
            Load();
        }
    }

    private void Load()
    {
        _dirty = false;
        var entries = HistoryService.Load();
        var now = DateTime.Now;
        long Sum(Func<HistoryEntry, bool> filter) => entries.Where(e => e.IsDiskSpace && filter(e)).Sum(e => e.Bytes);

        FreedMonth = ByteFormatter.Format(Sum(e => e.Time.Year == now.Year && e.Time.Month == now.Month));
        FreedYear = ByteFormatter.Format(Sum(e => e.Time.Year == now.Year));
        FreedTotal = ByteFormatter.Format(Sum(_ => true));
        ActionCount = entries.Count.ToString("N0");

        Rows.ReplaceAll(entries
            .OrderByDescending(e => e.Time)
            .Select(e => new HistoryRow(e.Time, e.Kind, e.Details,
                e.Bytes > 0 ? (e.IsDiskSpace ? "" : "RAM ") + ByteFormatter.Format(e.Bytes) : string.Empty, e.IsDiskSpace)));
    }
}
