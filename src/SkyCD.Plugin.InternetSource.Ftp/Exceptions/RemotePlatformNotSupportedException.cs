using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemotePlatformNotSupportedException(string scheme) : NotSupportedException($"{scheme.ToUpperInvariant()} sources are only supported on Windows."), IExceptionTranslationArguments
{
    public IReadOnlyList<object> TranslationArguments => [scheme.ToUpperInvariant()];
}
