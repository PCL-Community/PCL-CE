using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using FluentValidation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI.Controls;

namespace PCL.Test.UI;

[TestClass]
public sealed class MyComboBoxTest
{
    [TestMethod]
    public async Task SwitchingEditModePreservesTextAndValidation()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var rule = new InlineValidator<string>();
            rule.RuleFor(value => value).MaximumLength(3).WithMessage("too long");
            var combo = new MyComboBox
            {
                ValidateRules = [rule],
                Template = CreateTemplate()
            };
            combo.ApplyTemplate();
            Assert.IsNull(combo.EditableTextBox);

            combo.IsEditable = true;
            combo.Text = "abcd";
            var editor = combo.EditableTextBox;
            Assert.IsNotNull(editor);
            Assert.AreEqual("abcd", editor.Text);
            combo.Validate();
            Assert.AreEqual("too long", combo.ValidateResult);

            combo.IsEditable = false;
            Assert.IsFalse(editor.IsVisible);
            Assert.IsTrue(combo.IsValidated);
            combo.IsEditable = true;
            Assert.IsTrue(editor.IsVisible);
            editor.SetCurrentValue(TextBox.TextProperty, "ab");
            Assert.AreEqual("ab", combo.Text);
            combo.Validate();
            Assert.IsTrue(combo.IsValidated);
        });
    }

    [TestMethod]
    public async Task ReapplyingTemplateDisconnectsOldEditor()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var combo = new MyComboBox
            {
                IsEditable = true,
                Text = "first",
                Template = CreateTemplate()
            };
            combo.ApplyTemplate();
            var oldEditor = combo.EditableTextBox;
            Assert.IsNotNull(oldEditor);
            Assert.AreEqual("first", oldEditor.Text);

            combo.Template = CreateTemplate();
            combo.ApplyTemplate();
            var current = combo.EditableTextBox;
            Assert.IsNotNull(current);
            oldEditor.SetCurrentValue(TextBox.TextProperty, "obsolete");
            Assert.AreEqual("first", combo.Text);
            combo.Text = "second";
            Assert.AreEqual("second", current.Text);
        });
    }

    private static FuncControlTemplate<MyComboBox> CreateTemplate()
    {
        return new FuncControlTemplate<MyComboBox>((_, scope) =>
        {
            var popup = new Popup();
            var panel = new Grid
            {
                Children =
                {
                    popup
                }
            };
            scope.Register("PART_EditorPanel", panel);
            scope.Register("PART_Popup", popup);
            return panel;
        });
    }
}