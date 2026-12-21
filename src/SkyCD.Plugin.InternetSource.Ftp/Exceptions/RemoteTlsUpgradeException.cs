using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemoteTlsUpgradeException(string target, Exception? innerException = null) : RemoteTlsException(target, $"The server {target} rejected the TLS upgrade (AUTH TLS).", innerException), IExceptionTranslationArguments
{
    public IReadOnlyList<object> TranslationArguments => [Target];
}
