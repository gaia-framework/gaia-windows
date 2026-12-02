using System.Collections;
using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Xaml.Interactivity;

namespace GaiaDesktop.WinUI.Common.Behaviors
{
    public sealed class GridViewSelectedItemsBehavior : Behavior<GridView>
    {
        private bool _isUpdating;

        public static readonly DependencyProperty SelectedItemsProperty = DependencyProperty.Register(
            nameof(SelectedItems),
            typeof(IList),
            typeof(GridViewSelectedItemsBehavior),
            new PropertyMetadata(null, OnSelectedItemsChanged));

        public IList? SelectedItems
        {
            get => (IList?)GetValue(SelectedItemsProperty);
            set => SetValue(SelectedItemsProperty, value);
        }

        protected override void OnAttached()
        {
            base.OnAttached();
            AssociatedObject.SelectionChanged += OnSelectionChanged;
            SynchronizeGridFromSource();
        }

        protected override void OnDetaching()
        {
            AssociatedObject.SelectionChanged -= OnSelectionChanged;
            if (SelectedItems is INotifyCollectionChanged collection)
            {
                collection.CollectionChanged -= OnSourceCollectionChanged;
            }
            base.OnDetaching();
        }

        private static void OnSelectedItemsChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
        {
            if (dependencyObject is not GridViewSelectedItemsBehavior behavior)
            {
                return;
            }

            if (args.OldValue is INotifyCollectionChanged oldCollection)
            {
                oldCollection.CollectionChanged -= behavior.OnSourceCollectionChanged;
            }
            if (args.NewValue is INotifyCollectionChanged newCollection)
            {
                newCollection.CollectionChanged += behavior.OnSourceCollectionChanged;
            }
            behavior.SynchronizeGridFromSource();
        }

        private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (_isUpdating || AssociatedObject == null)
            {
                return;
            }

            AssociatedObject.DispatcherQueue.TryEnqueue(SynchronizeGridFromSource);
        }

        private void SynchronizeGridFromSource()
        {
            if (_isUpdating || AssociatedObject == null || SelectedItems == null)
            {
                return;
            }

            _isUpdating = true;
            try
            {
                AssociatedObject.SelectedItems.Clear();
                foreach (var item in SelectedItems)
                {
                    if (AssociatedObject.Items.Contains(item))
                    {
                        AssociatedObject.SelectedItems.Add(item);
                    }
                }
            }
            finally
            {
                _isUpdating = false;
            }
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            if (_isUpdating || SelectedItems == null)
            {
                return;
            }

            _isUpdating = true;
            try
            {
                foreach (var item in args.RemovedItems)
                {
                    SelectedItems.Remove(item);
                }
                foreach (var item in args.AddedItems)
                {
                    if (!SelectedItems.Contains(item))
                    {
                        SelectedItems.Add(item);
                    }
                }
            }
            finally
            {
                _isUpdating = false;
            }
        }
    }
}
