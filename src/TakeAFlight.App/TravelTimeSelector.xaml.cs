using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TakeAFlight.App;

public partial class TravelTimeSelector : UserControl
{
    public TravelTimeSelector()
    {
        InitializeComponent();
    }

    private void SelectorButton_Click(object sender, RoutedEventArgs e)
    {
        TimePopup.IsOpen = true;
        Dispatcher.BeginInvoke(() =>
        {
            HoursList.ScrollIntoView(HoursList.SelectedItem);
            MinutesList.ScrollIntoView(MinutesList.SelectedItem);
        });
    }

    private void WheelList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ListBox list || list.SelectedItem is null)
            return;
        var index = list.Items.IndexOf(list.SelectedItem) + (e.Delta > 0 ? -1 : 1);
        list.SelectedIndex = Math.Clamp(index, 0, list.Items.Count - 1);
        list.ScrollIntoView(list.SelectedItem);
        e.Handled = true;
    }
}
