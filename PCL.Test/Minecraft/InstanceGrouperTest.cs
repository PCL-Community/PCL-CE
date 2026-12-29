using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.InstanceCategories;

namespace PCL.Test.Minecraft;

[TestClass]
public sealed class InstanceGrouperTest
{
    [TestMethod]
    public void ManualAndAutomaticPlacementsShareDisplayOrderAfterCategoryDeletion()
    {
        var store = new TestStore();
        var grouper = new InstanceGrouper(new InstanceCategoryService(store));
        var automatic = CreateInstance("automatic");
        var manual = CreateInstance("manual");
        var moved = CreateInstance("moved");
        var hidden = CreateInstance("hidden");
        store.SetPlacement(manual.PathInstance, BuiltInInstanceGroup.AprilFools.Key);
        store.SetPlacement(moved.PathInstance, "removed");
        store.SetPlacement(hidden.PathInstance, InstancePlacement.Hidden);
        McInstance[] instances = [automatic, hidden, manual, moved];

        store.SaveCategories(
            [new InstanceCategory("empty", "Empty"), new InstanceCategory("removed", "Removed")]);
        var before = grouper.Group(instances, false);
        Assert.IsEmpty(before[0].Instances);
        Assert.AreSame(moved, before[1].Instances.Single());
        store.SaveCategories([new InstanceCategory("empty", "Empty")]);

        var after = grouper.Group(instances, false);
        Assert.HasCount(2, after);
        Assert.AreEqual("empty", after[0].Key);
        Assert.AreEqual(BuiltInInstanceGroup.AprilFools.Key, after[1].Key);
        CollectionAssert.AreEqual(
            new[]
            {
                automatic,
                manual,
                moved
            },
            after[1].Instances.ToArray());
        Assert.AreSame(hidden, grouper.Group(instances, true).Single().Instances.Single());
    }

    private static McInstance CreateInstance(string name)
    {
        return new McInstance(Path.Combine(Path.GetTempPath(), name))
        {
            state = McInstanceState.Fool
        };
    }

    private sealed class TestStore : IInstanceCategoryStore
    {
        private readonly Dictionary<string, string> _placements = [];
        private IReadOnlyList<InstanceCategory> _categories = [];

        public IReadOnlyList<InstanceCategory> LoadCategories()
        {
            return _categories;
        }

        public void SaveCategories(IReadOnlyList<InstanceCategory> categories)
        {
            _categories = categories;
        }

        public string GetPlacement(string instancePath)
        {
            return _placements.GetValueOrDefault(instancePath, InstancePlacement.Auto);
        }

        public void SetPlacement(string instancePath, string placement)
        {
            _placements[instancePath] = placement;
        }

        public bool IsFavorite(string instancePath)
        {
            return false;
        }

        public void SetFavorite(string instancePath, bool isFavorite)
        {
            throw new NotSupportedException();
        }
    }
}