using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Utils.Validate;

namespace PCL.Core.Test.Validate;

[TestClass]
public class FolderNameValidatorTest
{
    public TestContext TestContext { get; set; }
    
    [TestMethod]
    [DataRow(" 测试 ", false)]
    [DataRow("Folder.", false)]
    [DataRow("LPT4", false)]
    [DataRow("给我一首歌的~1", false)]
    [DataRow("1|1|4|5|1|4", false)]
    [DataRow("不懂爱恨情仇煎熬的我们", true)]
    [DataRow("关注洛天依LuoTianyi0712谢谢喵!!!", true)]
    [DataRow("关注初音未来初音ミクHatsuneMiku0831谢谢喵!!!", true)]
    public void TestFolderNameValidate(string folderPath, bool expected)
    {
        var validator = new FolderNameValidator();
        var result = validator.Validate(folderPath);
        if (!result.IsValid)
        {
            foreach (var error in result.Errors)
            {
                TestContext.WriteLine(error.ErrorMessage);
            }
        }
        Assert.AreEqual(expected, result.IsValid);
    }

    [TestMethod]
    public void TestFolderNameValidateIgnoreCaseFalse()
    {
        var folder = Path.Combine(Path.GetTempPath(), "PCLValidate" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "exists"));
        try
        {
            var validator = new FolderNameValidator(folder, ignoreCase: false);
            Assert.IsFalse(validator.Validate("exists").IsValid);
            Assert.IsTrue(validator.Validate("EXISTS").IsValid);
            Assert.IsTrue(validator.Validate("other").IsValid);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}