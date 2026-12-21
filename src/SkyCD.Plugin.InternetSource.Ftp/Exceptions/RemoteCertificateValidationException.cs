using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemoteCertificateValidationException(string target, Exception? innerException = null) : RemoteTlsException(target, $"The TLS certificate of {target} could not be validated.", innerException), IExceptionTranslationArguments
{
    public IReadOnlyList<object> TranslationArguments => [target];
}
