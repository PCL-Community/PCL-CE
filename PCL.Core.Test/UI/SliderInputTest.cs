using System.Collections.Generic;
using Avalonia.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI.Controls;

namespace PCL.Core.Test.UI;

[TestClass]
public sealed class SliderInputTest
{
    [TestMethod]
    public void KeyboardInputTriggersUserChangeButReloadDoesNot()
    {
        var slider = new MySlider
        {
            MaxValue = 20
        };
        var edits = new List<int>();
        slider.Change += (_, user) =>
        {
            if (user) edits.Add(slider.Value);
        };

        slider.Value = 8;
        slider.RaiseEvent(
            new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Right
            });
        slider.Value = 4;

        Assert.AreSequenceEqual(
            [
                9
            ],
            edits);
    }
}