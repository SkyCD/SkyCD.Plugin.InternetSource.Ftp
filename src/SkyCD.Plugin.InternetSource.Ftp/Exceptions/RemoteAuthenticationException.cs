using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemoteAuthenticationException(string scheme) : UnauthorizedAccessException($"{scheme.ToUpperInvariant()} authentication failed. Check the user name and password."), IExceptionTranslationArguments
{
    public IReadOnlyList<object> TranslationArguments => [scheme.ToUpperInvariant()];
}
