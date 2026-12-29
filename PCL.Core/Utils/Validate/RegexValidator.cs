using System.Text.RegularExpressions;
using FluentValidation;
using PCL.Core.App.Localization;

namespace PCL.Core.Utils.Validate;

public class RegexValidator : AbstractValidator<string>
{
    public RegexValidator() : this(string.Empty)
    {
    }

    public RegexValidator(string pattern = "", string? errorMessage = null)
    {
        Pattern = pattern;
        ErrorMessage = errorMessage;

        RuleFor(x => x)
            .Must(x => Regex.IsMatch(x, Pattern))
            .WithMessage(_ => string.IsNullOrEmpty(ErrorKey)
                ? ErrorMessage ?? Lang.Text("Common.Validate.RegexFailed")
                : Lang.Text(ErrorKey));
    }

    public string Pattern { get; set; }
    public string? ErrorMessage { get; set; }
    public string ErrorKey { get; set; } = "";
}