using Renci.SshNet.Common;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class SftpReadLinkVersionUnsupportedException()
    : SshException("The symbolic link channel requires SFTP v3.");
