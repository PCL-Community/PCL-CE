using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Localization;
using PCL.Core.Utils.Validate;

namespace PCL.Test.Validate;

[TestClass]
public sealed class ValidationMessageTest
{
    [TestMethod]
    public void InvalidInputsReturnNonEmptyMessages()
    {
        AssertNonEmpty(new BlacklistValidator(["test"]).Validate("test"));
        AssertNonEmpty(new FileNameValidator().Validate("?foo."));
        AssertNonEmpty(new FolderNameValidator().Validate("LPT4"));
        AssertNonEmpty(new FolderPathValidator().Validate(@"C:\CON\AUX"));
    }

    [TestMethod]
    public void ReusingValidatorsDoesNotDuplicateErrors()
    {
        AssertSingleFailureOnReuse(new BlacklistValidator(["test"]), "test");
        AssertSingleFailureOnReuse(new FileNameValidator(), "a?");
        AssertSingleFailureOnReuse(new FolderNameValidator(), "a?");
        AssertSingleFailureOnReuse(new FolderPathValidator(), @"C:\folder\a?");
        AssertSingleFailureOnReuse(new HttpAndUncValidator(), "x");
        AssertSingleFailureOnReuse(new HttpValidator(), "x");
        AssertSingleFailureOnReuse(new IntValidator(10), "11");
        AssertSingleFailureOnReuse(new RegexValidator("^a$"), "x");
        AssertSingleFailureOnReuse(new StringLengthValidator(1), "");
    }

    [TestMethod]
    public void ReusedRegexValidatorReadsCurrentPatternAndMessage()
    {
        var validator = new RegexValidator
        {
            Pattern = "^a$",
            ErrorMessage = "expected a"
        };
        Assert.AreEqual("expected a", validator.Validate("b").Errors.Single().ErrorMessage);

        validator.Pattern = "^b$";
        validator.ErrorKey = "Common.Validate.InvalidUrl";
        Assert.IsTrue(validator.Validate("b").IsValid);
        Assert.AreEqual(
            Lang.Text("Common.Validate.InvalidUrl"),
            validator.Validate("a").Errors.Single().ErrorMessage);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow("readme.md")]
    [DataRow(@"C:\folder\CON")]
    [DataRow(@"C:\folder\test ")]
    [DataRow("abc!;d")]
    [DataRow("LPT2")]
    [DataRow("bad<|>.")]
    [DataRow("https://example.com")]
    [DataRow(@"\\server\share")]
    public void DownloadValidationKeepsFirstError(string input)
    {
        Assert.AreEqual(
            new FileNameValidator().Validate(input).Errors.FirstOrDefault()?.ErrorMessage,
            FileNameValidator.GetFirstError(input));
        Assert.AreEqual(
            new FolderPathValidator().Validate(input).Errors.FirstOrDefault()?.ErrorMessage,
            FolderPathValidator.GetFirstError(input));
        Assert.AreEqual(
            new HttpAndUncValidator().Validate(input).Errors.FirstOrDefault()?.ErrorMessage,
            HttpAndUncValidator.GetFirstError(input));
    }

    private static void AssertSingleFailureOnReuse(IValidator<string> validator, string input)
    {
        for (var i = 0; i < 3; i++)
            Assert.HasCount(1, validator.Validate(input).Errors, validator.GetType().Name);
    }

    private static void AssertNonEmpty(ValidationResult result)
    {
        Assert.IsFalse(result.IsValid);
        Assert.IsNotEmpty(result.Errors);
        Assert.IsTrue(
            result.Errors.All(error => !string.IsNullOrWhiteSpace(error.ErrorMessage)),
            "校验失败时必须提供非空错误消息");
    }
}