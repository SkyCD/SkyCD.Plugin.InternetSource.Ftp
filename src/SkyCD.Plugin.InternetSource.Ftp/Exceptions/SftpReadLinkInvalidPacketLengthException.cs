using Renci.SshNet.Common;

namespace SkyCD.Plugin.InternetSource.Ftp.Exceptions;

public sealed class SftpReadLinkInvalidPacketLengthException()
    : SshException("Invalid SFTP symbolic link packet length.");
