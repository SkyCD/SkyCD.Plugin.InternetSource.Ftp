using Renci.SshNet.Common;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class SftpReadLinkInvalidTargetLengthException()
    : SshException("Invalid SFTP symbolic link target length.");
