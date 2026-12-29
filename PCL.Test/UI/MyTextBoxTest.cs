using System.Threading.Tasks;
using Avalonia.Threading;
using FluentValidation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI.Controls;

namespace PCL.Test.UI;

[TestClass]
public sealed class MyTextBoxTest
{
    [TestMethod]
    public async Task LaterRulesCannotOverrideAnEarlierFailure()
    {
        await Dispatcher.UIThread.InvokeAsync(VerifyFirstFailure);
    }

    private static void VerifyFirstFailure()
    {
        var required = new InlineValidator<string>();
        required.RuleFor(value => value).NotEmpty().WithMessage("required");
        var length = new InlineValidator<string>();
        length.RuleFor(value => value).MaximumLength(3).WithMessage("too long");
        var input = new MyTextBox
        {
            ValidateRules = [required, length]
        };
        Assert.AreEqual("required", input.ValidateResult);
        Assert.IsFalse(input.IsValidated);

        input.Text = "abcd";
        input.Validate();
        Assert.AreEqual("too long", input.ValidateResult);

        input.Text = "abc";
        input.Validate();
        Assert.IsTrue(input.IsValidated);
    }

    [TestMethod]
    public async Task TextValidatorAndPreparedRuleAreBothApplied()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var rule = new InlineValidator<string>();
            rule.RuleFor(value => value).MaximumLength(2).WithMessage("too long");
            var input = new MyTextBox
            {
                TextValidator = text => text.Contains('!') ? "invalid" : null,
                ValidateRules = [rule]
            };

            input.Text = "!";
            input.ApplyValidation("!", rule, rule.Validate("!"));
            Assert.AreEqual("invalid", input.ValidateResult);

            input.Text = "abc";
            input.Validate();
            Assert.AreEqual("too long", input.ValidateResult);

            input.Text = "ab";
            input.Validate();
            Assert.IsTrue(input.IsValidated);
        });
    }

    [TestMethod]
    public async Task BackgroundResultCannotValidateNewTextOrReplaceAnotherRule()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var rule = new InlineValidator<string>();
            rule.RuleFor(value => value).MaximumLength(3).WithMessage("too long");
            var input = new MyTextBox
            {
                Text = "abcd",
                ValidateRules = [rule]
            };
            var valid = rule.Validate("abc");
            input.ApplyValidation("abc", rule, valid);
            Assert.AreEqual("too long", input.ValidateResult);

            var replacement = new InlineValidator<string>();
            replacement.RuleFor(value => value).MaximumLength(2).WithMessage("shorter");
            input.Text = "abc";
            input.ValidateRules = [replacement];
            input.ApplyValidation("abc", rule, valid);
            Assert.AreEqual("shorter", input.ValidateResult);
            Assert.IsFalse(input.IsValidated);
        });
    }
}