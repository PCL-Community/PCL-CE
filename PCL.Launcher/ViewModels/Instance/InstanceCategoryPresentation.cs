using FluentValidation;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI;
using PCL.Core.UI.Dialogs;
using PCL.Core.Utils.Validate;
using PCL.Core.ViewModel;
using PCL.InstanceCategories;

namespace PCL;

public sealed class InstanceSortOption(IInstanceSortStrategy strategy) : LocalizedObservableObject
{
    public IInstanceSortStrategy Strategy => strategy;

    public string Title => Lang.Text(strategy.TitleKey);
}

public sealed class InstancePlacementOption(string placement, Func<string> title, Func<string>? toolTip = null)
    : LocalizedObservableObject
{
    public string Placement => placement;

    public string Title => title();

    public string? ToolTip => toolTip?.Invoke();

    /// <summary>保持旧版选项顺序，自定义分类追加在后。</summary>
    public static IReadOnlyList<InstancePlacementOption> All(IInstanceCategoryService categories) =>
    [
        new(InstancePlacement.Auto, () => Lang.Text("Common.Option.Auto")),
        new(
            InstancePlacement.Hidden,
            () => Lang.Text("Instance.Overall.Category.Hidden"),
            () => Lang.Text("Instance.Overall.Category.Hidden.ToolTip")),
        .. BuiltInInstanceGroup.All
            .Where(group => group.IsAssignable)
            .Select(group => new InstancePlacementOption(group.Key, () => Lang.Text(group.OptionTitleKey!))),
        .. categories.Categories.Select(category => new InstancePlacementOption(category.Id, () => category.Name))
    ];
}

public static class InstanceCategoryDialogs
{
    private const int MaxNameLength = 32;

    /// <summary>取消或未修改时返回 null。</summary>
    public static async Task<string?> AskCategoryNameAsync(
        this IDialogService dialog,
        string title,
        IEnumerable<InstanceCategory> existing,
        string currentName = "")
    {
        var taken = existing
            .Select(category => category.Name)
            .Where(name => name != currentName)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var result = await dialog.ShowAsync(
            new InputDialogRequest
            {
                Title = title,
                DefaultValue = currentName,
                HintText = Lang.Text("Select.Instance.Category.NameHint"),
                Buttons = DialogButtons.OkCancel,
                HighLight = false,
                ValidateRules =
                [
                    new NullOrWhiteSpaceValidator(),
                    new StringLengthValidator(max: MaxNameLength),
                    new InlineValidator<string>
                    {
                        rules => rules
                            .RuleFor(name => name)
                            .Must(name => !taken.Contains(name.Trim()))
                            .WithMessage(_ => Lang.Text("Select.Instance.Category.NameTaken"))
                    }
                ]
            });
        var name = result.IsConfirmed ? result.InputText?.Trim() : null;
        return string.IsNullOrEmpty(name) || name == currentName ? null : name;
    }

    /// <summary>只在首次隐藏时提示。</summary>
    public static async Task<bool> ConfirmHideInstanceAsync(this IDialogService dialog)
    {
        if (States.Hint.HideGameInstance)
            return true;

        var result = await dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Instance.Overall.Hide.ConfirmTitle"),
                Content = Lang.Text("Instance.Overall.Hide.ConfirmMessage"),
                Buttons = DialogButtons.OkCancel,
                IsWarn = true
            });
        if (!result.IsConfirmed)
            return false;

        States.Hint.HideGameInstance = true;
        return true;
    }

    public static async Task<bool> ConfirmDeleteCategoryAsync(
        this IDialogService dialog,
        InstanceCategory category,
        int instanceCount)
    {
        var result = await dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Select.Instance.Category.Delete"),
                Content = Lang.Text(
                    "Select.Instance.Category.Delete.Confirm",
                    category.Name,
                    Lang.Number(instanceCount, "N0")),
                Buttons = DialogButtons.OkCancel,
                IsWarn = true
            });
        return result.IsConfirmed;
    }
}
