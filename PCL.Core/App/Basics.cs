using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PCL.Core.Utils;

namespace PCL.Core.App;

/// <summary>基础工具集。</summary>
public static class Basics
{
    #region 线程操作

    /// <summary>在新的工作线程运行指定委托。</summary>
    /// <param name="action">要运行的委托</param>
    /// <param name="name">线程名，默认为 <c>WorkerThread@[ThreadId]</c></param>
    /// <param name="priority">线程优先级</param>
    /// <returns>新创建的线程实例</returns>
    public static Thread RunInNewThread(
        Action action,
        string? name = null,
        ThreadPriority priority = ThreadPriority.Normal)
    {
        var threadName = new AtomicVariable<string>(name);
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (ThreadInterruptedException)
            {
                LogWrapper.Trace("Thread", $"{threadName.Value}: 已中止");
            }
            catch (Exception ex)
            {
                LogWrapper.Error(ex, "Thread", $"{threadName.Value}: 抛出异常");
            }
        })
        {
            Priority = priority,
            IsBackground = true
        };
        threadName.Value ??= $"Worker#{thread.ManagedThreadId}";
        thread.Name = threadName.Value;
        thread.Start();
        return thread;
    }

    #endregion

    #region 基本信息

    /// <summary>启动器元数据。资源由入口程序集打包；测试宿主等场景回退到已加载程序集查找。</summary>
    public static MetadataModel Metadata { get; } = _LoadMetadata();

    private static MetadataModel _LoadMetadata()
    {
        const string resourceName = "PCL.metadata.json";
        var stream = Assembly.GetEntryAssembly()?.GetManifestResourceStream(resourceName)
            ?? typeof(Basics).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                stream = assembly.GetManifestResourceStream(resourceName);
                if (stream is not null) break;
            }

        if (stream is null) throw new InvalidOperationException($"未找到启动器元数据资源：{resourceName}");
        using (stream)
        {
            var context =
                new MetadataJsonContext(new JsonSerializerOptions(JsonCompat.SerializerOptions));
            return JsonSerializer.Deserialize(stream, context.MetadataModel)!;
        }
    }

    /// <summary>版本名称。</summary>
    public static string VersionName => Metadata.Version.BaseName;

    /// <summary>版本内部代号。</summary>
    public static int VersionCode => Metadata.Version.Code;

    /// <summary>版本分支名。</summary>
    public static string VersionBranch => Metadata.Version.BranchName;

    /// <summary>当前日期是否为愚人节。</summary>
    public static bool IsAprilFool => DateTime.Now is { Month: 4, Day: 1 };

    #endregion

    #region 程序路径信息

    /// <summary>当前进程实例。</summary>
    public static Process CurrentProcess { get; } = Process.GetCurrentProcess();

    /// <summary>当前进程 ID。</summary>
    public static int CurrentProcessId { get; } = CurrentProcess.Id;

    /// <summary>当前进程可执行文件的绝对路径。</summary>
    public static string ExecutablePath { get; } = Environment.ProcessPath!;

    /// <summary>当前进程可执行文件所在的目录。若有需求，请使用 <see cref="Path.Combine(string[])" /> 而不是自行拼接路径。</summary>
    public static string ExecutableDirectory { get; } = IsDotnetHost(ExecutablePath)
        ? Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)
        : GetParentPath(ExecutablePath) ?? CurrentDirectory;

    internal static bool IsDotnetHost(string? path)
    {
        var name = Path.GetFileName(path?.Replace('\\', '/'));
        return string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "dotnet.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>当前进程可执行文件的名称，含扩展名。</summary>
    public static string ExecutableName { get; } = Path.GetFileName(ExecutablePath);

    /// <summary>当前进程可执行文件的名称，不含扩展名。</summary>
    public static string ExecutableNameWithoutExtension { get; } =
        Path.GetFileNameWithoutExtension(ExecutablePath);

    /// <summary>当前进程包括第一个参数（文件名）的完整命令行参数。</summary>
    public static string[] FullCommandLineArguments { get; } = Environment.GetCommandLineArgs();

    /// <summary>当前进程不包括第一个参数（文件名）的命令行参数。</summary>
    public static string[] CommandLineArguments { get; } = FullCommandLineArguments[1..];

    /// <summary>实时获取的当前目录。若要在可执行文件目录中存放文件等内容，请使用更准确的 <see cref="ExecutableDirectory" /> 而不是这个目录。</summary>
    public static string CurrentDirectory => Environment.CurrentDirectory;

    #endregion

    #region 路径操作

    /// <summary>获取某个路径的父路径/目录。</summary>
    /// <param name="path">路径文本</param>
    /// <returns>父路径文本，可能为 <c>null</c></returns>
    public static string? GetParentPath(string path)
    {
        return Path.GetDirectoryName(path) ?? Path.GetPathRoot(path);
    }

    /// <summary>获取某个路径的父路径/目录。</summary>
    /// <param name="path">路径文本</param>
    /// <returns>父路径文本，或空白</returns>
    public static string GetParentPathOrEmpty(string path)
    {
        return GetParentPath(path) ?? string.Empty;
    }

    /// <summary>获取某个路径的父路径/目录。</summary>
    /// <param name="path">路径文本</param>
    /// <returns>父路径文本，或默认 (<see cref="CurrentDirectory" />)</returns>
    public static string GetParentPathOrDefault(string path)
    {
        return GetParentPath(path) ?? CurrentDirectory;
    }

    /// <summary>以默认方式打开一个路径 (文件或目录)</summary>
    /// <param name="path">路径文本</param>
    /// <param name="workingDirectory">执行工作目录</param>
    public static void OpenPath(string path, string? workingDirectory = null)
    {
        ApplicationRuntime.Current.Platform.Shell.OpenPath(path, workingDirectory);
    }

    public static Stream? GetResourceStream(string path)
    {
        return ApplicationRuntime.GetService<IResourceStore>()?.GetResourceStream(path);
    }

    /// <summary>获取程序内嵌图片的根 URI，具体 URI 方案由 UI 层注册的资源访问实现决定。</summary>
    /// <returns>图片根 URI（以 <c>/</c> 结尾）；未注册资源访问实现时为空字符串</returns>
    public static string GetAppImageRootUri()
    {
        return ApplicationRuntime.GetService<IResourceStore>()?.GetImageRootUri() ?? string.Empty;
    }

    /// <summary>获取程序内嵌图片的 URI。</summary>
    /// <param name="imageName">相对于图片根目录的图片路径，例如 "Icons/NoIcon.png"</param>
    /// <returns>图片 URI；未注册资源访问实现时原样返回 <paramref name="imageName" /></returns>
    public static string GetAppImagePath(string imageName)
    {
        return ApplicationRuntime.GetService<IResourceStore>()?.GetImageUri(imageName) ?? imageName;
    }

    #endregion
}