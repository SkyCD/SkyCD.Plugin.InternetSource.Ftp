using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemoteTlsDataProtectionException(string target, Exception? innerException = null) : RemoteTlsException(target, $"The server {target} rejected the protected data channel (PROT P).", innerException), IExceptionTranslationArguments
{
    public IReadOnlyList<object> TranslationArguments => [target];
}
