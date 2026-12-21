using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemoteTlsHandshakeException(string target, Exception? innerException = null) : RemoteTlsException(target, $"The TLS handshake with {target} failed.", innerException), IExceptionTranslationArguments
{
    public IReadOnlyList<object> TranslationArguments => [target];
}
