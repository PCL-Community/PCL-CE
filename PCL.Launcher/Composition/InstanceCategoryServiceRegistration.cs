using Microsoft.Extensions.DependencyInjection;
using PCL.InstanceCategories;

namespace PCL.Composition;

public static class InstanceCategoryServiceRegistration
{
    public static IServiceCollection AddInstanceCategories(this IServiceCollection services)
    {
        services.AddSingleton<IInstanceCategoryStore, StatesInstanceCategoryStore>();
        services.AddSingleton<IInstanceCategoryService, InstanceCategoryService>();
        services.AddSingleton<IInstanceGrouper, InstanceGrouper>();
        services.AddSingleton<IInstanceListPreferenceStore, StatesInstanceListPreferenceStore>();
        foreach (var strategy in InstanceSortStrategy.BuiltIn)
            services.AddSingleton(strategy);
        return services;
    }
}
