using System.IO;
using System.Threading;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>
/// Parses a mod jar into a tree of the Jar-in-Jar (JiJ) dependencies it embeds.
/// </summary>
/// <remarks>Implementations are stateless and safe to use concurrently.</remarks>
public interface IJarParser
{
    /// <summary>Parses the jar file at <paramref name="path"/>.</summary>
    /// <remarks>
    /// The file is opened with <see cref="FileShare.ReadWrite"/> | <see cref="FileShare.Delete"/> and is closed
    /// before this method returns, so other processes can read, overwrite, rename or delete it meanwhile.
    /// </remarks>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="InvalidDataException">The file is not a readable zip/jar archive.</exception>
    JarNode Parse(string path, CancellationToken cancellationToken = default);

    /// <summary>Parses a jar read from <paramref name="stream"/>, which is left open.</summary>
    /// <param name="stream">A readable stream. Seekable streams are read in place; others are buffered first.</param>
    /// <param name="name">The name reported as <see cref="JarNode.Path"/> of the returned root.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="InvalidDataException">The stream is not a readable zip/jar archive.</exception>
    JarNode Parse(Stream stream, string? name = null, CancellationToken cancellationToken = default);
}
