using System;
using System.Collections.Generic;

namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>One directory entry returned by a remote catalog session.</summary>
/// <param name="Name">Entry name without its parent path.</param>
/// <param name="FullName">Absolute path of the entry on the remote server.</param>
/// <param name="DirectoryPath">Absolute path of the directory that contains the entry.</param>
/// <param name="IsDirectory">True when the entry is a directory or a resolved directory link.</param>
/// <param name="Size">Entry size in bytes; zero for directories.</param>
/// <param name="Permission">Raw permission text reported by the server, or null.</param>
/// <param name="ModifiedUtc">Last modification time in UTC, or null when the server does not report one.</param>
/// <param name="VisitedIdentity">Resolved target identity for links, used by the shared cycle logic; otherwise null.</param>
public sealed record RemoteEntry(
    string Name,
    string FullName,
    string DirectoryPath,
    bool IsDirectory,
    long Size,
    string? Permission,
    DateTime? ModifiedUtc,
    string? VisitedIdentity = null)
{
    /// <summary>Additional public catalog properties supplied by the source for this entry.</summary>
    public IReadOnlyDictionary<string, object?>? Properties { get; init; }
}
