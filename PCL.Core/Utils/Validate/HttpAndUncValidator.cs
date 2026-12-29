using FluentValidation;
using PCL.Core.App.Localization;
using PCL.Core.Utils.Exts;

namespace PCL.Core.Utils.Validate;

public class HttpAndUncValidator : AbstractValidator<string>
{
    public HttpAndUncValidator() : this(false)
    {
    }

    public HttpAndUncValidator(bool allowNullOrEmpty)
    {
        AllowsNullOrEmpty = allowNullOrEmpty;

        RuleFor(x => x)
            .Must(x => _IsValid(x, AllowsNullOrEmpty))
            .WithMessage(_ => Lang.Text("Common.Validate.InvalidUrl"));
    }

    public bool AllowsNullOrEmpty { get; set; }

    public static string? GetFirstError(string input)
    {
        return _IsValid(input, false) ? null : Lang.Text("Common.Validate.InvalidUrl");
    }

    private static bool _IsValid(string input, bool allowNullOrEmpty)
    {
        return (allowNullOrEmpty && string.IsNullOrEmpty(input))
            || input.IsMatch(RegexPatterns.HttpUri)
            || input.IsMatch(RegexPatterns.UncPath);
    }
}