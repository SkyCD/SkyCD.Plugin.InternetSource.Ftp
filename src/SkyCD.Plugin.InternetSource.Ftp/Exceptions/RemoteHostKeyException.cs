using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class RemoteHostKeyException(string target, string fingerprint, bool changed) : AuthenticationException(changed ? $"The SSH host key of {target} has changed. Fingerprint: {fingerprint}. Confirm or replace the host key entry before connecting." : $"The SSH host key of {target} is unknown. Fingerprint: {fingerprint}. Confirm the host key before connecting."), IExceptionTranslationArguments
{
    public string Target { get; } = target;
    public string Fingerprint { get; } = fingerprint;
    public bool Changed { get; } = changed;
    public IReadOnlyList<object> TranslationArguments => [target, fingerprint];
}
