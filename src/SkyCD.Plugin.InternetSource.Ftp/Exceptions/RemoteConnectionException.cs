using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemoteConnectionException(string scheme, string target, Exception? innerException = null, string? detail = null) : IOException($"Could not connect to the {scheme.ToUpperInvariant()} server {target}." + detail, innerException), IExceptionTranslationArguments
{
    public IReadOnlyList<object> TranslationArguments => [scheme.ToUpperInvariant(), target];
}
