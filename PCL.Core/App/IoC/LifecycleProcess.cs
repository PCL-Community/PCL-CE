using System.Diagnostics;

namespace PCL.Core.App.IoC;

partial class Lifecycle
{
    private static void _RunCurrentExecutable(string? arguments)
    {
        var fileName = Basics.ExecutablePath;
        if (Basics.IsDotnetHost(fileName))
        {
            var entry = Basics.FullCommandLineArguments[0].Replace("\"", "\\\"");
            arguments = $"\"{entry}\" {arguments}";
        }

        if (arguments is null) Process.Start(fileName);
        else Process.Start(fileName, arguments);
    }

    private static void _KillCurrentProcess()
    {
        Process.GetCurrentProcess().Kill(true);
    }
}