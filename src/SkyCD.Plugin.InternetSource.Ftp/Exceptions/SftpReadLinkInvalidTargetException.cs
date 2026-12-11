using Renci.SshNet.Common;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class SftpReadLinkInvalidTargetException()
    : SshException("Invalid SFTP symbolic link target.");
