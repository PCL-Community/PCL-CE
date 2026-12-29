using FluentValidation;
using PCL.Core.App.Localization;

namespace PCL.Core.Utils.Validate;

public class StringLengthValidator : AbstractValidator<string>
{
    public StringLengthValidator() : this(0)
    {
    }

    public StringLengthValidator(int min = 0, int max = int.MaxValue)
    {
        Min = min;
        Max = max;

        RuleFor(x => x)
            .Cascade(CascadeMode.Stop)
            .Must(x => Max != Min || x.Length == Max)
            .WithMessage(_ => Lang.Text("Common.Validate.Length.Exact", Max))
            .Must(x => x.Length >= Min)
            .WithMessage(_ => Lang.Text("Common.Validate.Length.Min", Min))
            .Must(x => x.Length <= Max)
            .WithMessage(_ => Lang.Text("Common.Validate.Length.Max", Max));
    }

    public int Min { get; set; }
    public int Max { get; set; }
}