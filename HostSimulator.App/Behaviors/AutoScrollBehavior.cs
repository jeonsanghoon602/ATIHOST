using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace HostSimulator.App.Behaviors
{
    /// <summary>
    /// Attached behavior that keeps a <see cref="ListBox"/> scrolled to the newest item as rows are
    /// added, without the view model touching the view. Set AutoScrollBehavior.Enabled="True".
    /// Each source collection is mapped to its own list box, so several lists can use the behavior.
    /// </summary>
    public static class AutoScrollBehavior
    {
        private static readonly ConditionalWeakTable<INotifyCollectionChanged, ListBox> Owners =
            new ConditionalWeakTable<INotifyCollectionChanged, ListBox>();

        public static readonly DependencyProperty EnabledProperty =
            DependencyProperty.RegisterAttached(
                "Enabled", typeof(bool), typeof(AutoScrollBehavior),
                new PropertyMetadata(false, OnEnabledChanged));

        public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);
        public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);

        private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is ListBox listBox))
                return;

            if ((bool)e.NewValue)
            {
                listBox.Loaded += OnLoaded;
                Hook(listBox);
            }
            else
            {
                listBox.Loaded -= OnLoaded;
                Unhook(listBox);
            }
        }

        private static void OnLoaded(object sender, RoutedEventArgs e) => Hook((ListBox)sender);

        private static void Hook(ListBox listBox)
        {
            if (!(listBox.ItemsSource is INotifyCollectionChanged incc))
                return;
            incc.CollectionChanged -= OnCollectionChanged;
            incc.CollectionChanged += OnCollectionChanged;
            Owners.Remove(incc);
            Owners.Add(incc, listBox);
        }

        private static void Unhook(ListBox listBox)
        {
            if (!(listBox.ItemsSource is INotifyCollectionChanged incc))
                return;
            incc.CollectionChanged -= OnCollectionChanged;
            Owners.Remove(incc);
        }

        private static void OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Add)
                return;
            if (!(sender is INotifyCollectionChanged incc) || !Owners.TryGetValue(incc, out var listBox))
                return;
            var count = listBox.Items.Count;
            if (count > 0)
                listBox.ScrollIntoView(listBox.Items[count - 1]);
        }
    }
}
