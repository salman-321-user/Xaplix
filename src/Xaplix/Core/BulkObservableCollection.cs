using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Xaplix.Core;

/// <summary>
/// An <see cref="ObservableCollection{T}"/> that can swap all its items with one change
/// notification, so a list of hundreds of rows is sorted and redrawn once, not once per row.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
