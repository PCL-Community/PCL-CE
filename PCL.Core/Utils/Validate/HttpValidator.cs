using FluentValidation;
using PCL.Core.App.Localization;
using PCL.Core.Utils.Exts;

namespace PCL.Core.Utils.Validate;

public class HttpValidator : AbstractValidator<string>
{
    public HttpValidator() : this(false)
    {
    }

    public HttpValidator(bool allowNullOrEmpty)
    {
        AllowsNullOrEmpty = allowNullOrEmpty;

        RuleFor(x => x)
            .Must(input => _IsValidUrl(input, AllowsNullOrEmpty))
            .WithMessage(_ => Lang.Text("Common.Validate.InvalidUrl"));
    }

    public bool AllowsNullOrEmpty { get; set; }

    public static string? GetFirstError(string text, bool allowNullOrEmpty = false)
    {
        return _IsValidUrl(text, allowNullOrEmpty) ? null : Lang.Text("Common.Validate.InvalidUrl");
    }

    private static bool _IsValidUrl(string input, bool allowNullOrEmpty)
    {
        return (allowNullOrEmpty && string.IsNullOrEmpty(input))
            || input.IsMatch(RegexPatterns.HttpUri);
    }
}