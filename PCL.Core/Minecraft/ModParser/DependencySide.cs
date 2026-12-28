namespace PCL.Core.Minecraft.ModParser;

/// <summary>The physical side on which a dependency applies.</summary>
public enum DependencySide
{
    /// <summary>Applies to both client and dedicated server (the default when undeclared).</summary>
    Both,

    /// <summary>Applies only to the client (<c>side = "CLIENT"</c>).</summary>
    Client,

    /// <summary>Applies only to the dedicated server (<c>side = "SERVER"</c>).</summary>
    Server,
}
