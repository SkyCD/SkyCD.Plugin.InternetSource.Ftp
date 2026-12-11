using Renci.SshNet.Common;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class SftpReadLinkChannelRefusedException()
    : SshException("The server refused the SFTP symbolic link channel.");
