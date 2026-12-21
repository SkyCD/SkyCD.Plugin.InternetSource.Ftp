using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemoteListingNotSupportedException(string path, string stage, string scheme) : NotSupportedException($"The {scheme.ToUpperInvariant()} server did not return a directory listing for '{path}'."), IExceptionTranslationArguments
{
    public string Path { get; } = path;
    public string Stage { get; } = stage;
    public IReadOnlyList<object> TranslationArguments => [scheme.ToUpperInvariant(), path];
}
