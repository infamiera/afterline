// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Afterline.Models;

/// <summary>
/// Replaces a large collection with one reset notification instead of issuing
/// thousands of per-item UI updates.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        Items.Clear();
        foreach (T item in items)
            Items.Add(item);

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
