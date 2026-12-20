using Avalonia.Controls;

namespace PCL.UI.Controls.Common;

internal sealed class RadioGroupPanel : StackPanel
{
    internal void SelectItem(Control selected)
    {
        foreach (var child in Children.Where(child => !ReferenceEquals(child, selected)))
            switch (child)
            {
                case MyRadioBox { Checked: true } radio:
                    radio.Checked = false;
                    break;
                case MyListItem { Type: MyListItem.CheckType.RadioBox, Checked: true } item:
                    item.Checked = false;
                    break;
            }
    }
}