using PCL.Core.App;

namespace PCL.InstanceCategories;

public sealed record InstanceListPreference(string SortStrategyId, bool SortDescending, bool ShowEmptyCategories);

public interface IInstanceListPreferenceStore
{
    InstanceListPreference Load();

    void Save(InstanceListPreference preference);
}

public sealed class StatesInstanceListPreferenceStore : IInstanceListPreferenceStore
{
    public InstanceListPreference Load() =>
        new(
            States.UI.InstanceSortStrategy,
            States.UI.InstanceSortDescending,
            States.UI.InstanceShowEmptyCategories);

    public void Save(InstanceListPreference preference)
    {
        States.UI.InstanceSortStrategy = preference.SortStrategyId;
        States.UI.InstanceSortDescending = preference.SortDescending;
        States.UI.InstanceShowEmptyCategories = preference.ShowEmptyCategories;
    }
}
