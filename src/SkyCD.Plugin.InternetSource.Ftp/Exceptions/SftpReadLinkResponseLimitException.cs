using Renci.SshNet.Common;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class SftpReadLinkResponseLimitException()
    : SshException("The SFTP symbolic link response is too large.");
