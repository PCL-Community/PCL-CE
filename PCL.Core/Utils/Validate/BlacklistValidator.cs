using System.Collections.Generic;
using FluentValidation;
using PCL.Core.App.Localization;

namespace PCL.Core.Utils.Validate;

public class BlacklistValidator : AbstractValidator<string>
{
    public BlacklistValidator() : this([])
    {
    }

    public List<string> Blacklist { get; set; }

    public BlacklistValidator(List<string> contains)
    {
        Blacklist = contains;

        RuleFor(x => x)
            .Custom((input, context) =>
            {
                foreach (var item in Blacklist)
                    if (_GetError(input, item) is { } error)
                        context.AddFailure(error);
            });
    }

    public static string? GetFirstError(string text, IReadOnlyList<string> blacklist)
    {
        foreach (var t in blacklist)
            if (_GetError(text, t) is { } error)
                return error;
        return null;
    }

    private static string? _GetError(string text, string item)
    {
        return text.Contains(item) ? Lang.Text("Common.Validate.Blacklisted", item) : null;
    }
}