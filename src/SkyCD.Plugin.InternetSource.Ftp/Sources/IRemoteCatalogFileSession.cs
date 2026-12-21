using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>A connected source that can transfer file contents as well as list directories.</summary>
public interface IRemoteCatalogFileSession : IRemoteCatalogSession
{
    /// <summary>Copies an absolute source path to a caller-owned writable stream.</summary>
    /// <param name="path">Absolute file path inside the remote server.</param>
    /// <param name="destination">Writable stream owned by the caller.</param>
    /// <param name="cancellationToken">Cancels the transfer.</param>
    /// <returns>A task that completes when the file has been copied.</returns>
    Task CopyFileToAsync(string path, Stream destination, CancellationToken cancellationToken);
}
