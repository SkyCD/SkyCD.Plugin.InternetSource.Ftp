using System;
using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>Sends SFTP v3 READLINK requests, which SSH.NET does not expose.</summary>
internal sealed class SftpReadLinkChannel : IDisposable
{
    private const byte Init = 1;
    private const byte Version = 2;
    private const byte ReadLink = 19;
    private const byte Status = 101;
    private const byte Name = 104;
    private const int MaxPacketLength = 256 * 1024;

    private readonly IDisposable channel;
    private readonly Action<byte[]> send;
    private readonly PropertyInfo channelData;
    private readonly TimeSpan timeout;
    private readonly Encoding encoding;
    private readonly object receiveLock = new();
    private readonly MemoryStream received = new();
    private TaskCompletionSource<byte[]>? pending;
    private uint requestId;

    public SftpReadLinkChannel(SftpClient client, CancellationToken cancellationToken)
    {
        // SSH.NET has no public API for opening a subsystem on its authenticated session.
        // Keep the pinned-version binding here and use the standard SFTP wire format below.
        var sessionProperty = typeof(BaseClient).GetProperty("Session", BindingFlags.Instance | BindingFlags.NonPublic);
        var session = sessionProperty?.GetValue(client);
        var createChannel = sessionProperty?.PropertyType.GetMethod("CreateChannelSession");
        channel = createChannel?.Invoke(session, null) as IDisposable
            ?? throw new NotSupportedException("SSH.NET could not open a channel for SFTP symbolic links.");

        timeout = client.OperationTimeout;
        encoding = client.ConnectionInfo.Encoding;
        try
        {
            var type = channel.GetType();
            send = type.GetMethod("SendData", [typeof(byte[])])!.CreateDelegate<Action<byte[]>>(channel);
            var dataEvent = type.GetEvent("DataReceived")!;
            channelData = dataEvent.EventHandlerType!.GenericTypeArguments[0].GetProperty("Data")!;
            Subscribe(dataEvent, OnData);
            Subscribe(type.GetEvent("Closed")!, OnClosed);
            type.GetMethod("Open")!.CreateDelegate<Action>(channel)();
            var openSubsystem = type.GetMethod("SendSubsystemRequest")!.CreateDelegate<Func<string, bool>>(channel);
            if (!openSubsystem("sftp"))
            {
                throw new SshException("The server refused the SFTP symbolic link channel.");
            }

            var response = Exchange([0, 0, 0, 5, Init, 0, 0, 0, 3], cancellationToken);
            if (response.Length < 5 || response[0] != Version || ReadUInt32(response, 1) != 3)
            {
                throw new SshException("The symbolic link channel requires SFTP v3.");
            }
        }
        catch
        {
            channel.Dispose();
            throw;
        }
    }

    public string? GetTarget(string path, CancellationToken cancellationToken)
    {
        var pathBytes = encoding.GetBytes(path);
        var request = new byte[13 + pathBytes.Length];
        BinaryPrimitives.WriteInt32BigEndian(request, request.Length - 4);
        request[4] = ReadLink;
        BinaryPrimitives.WriteUInt32BigEndian(request.AsSpan(5), ++requestId);
        BinaryPrimitives.WriteInt32BigEndian(request.AsSpan(9), pathBytes.Length);
        pathBytes.CopyTo(request, 13);

        var response = Exchange(request, cancellationToken);
        if (response.Length < 9 || ReadUInt32(response, 1) != requestId)
        {
            throw new SshException("Invalid SFTP symbolic link response.");
        }

        if (response[0] == Status)
        {
            return null;
        }

        if (response[0] != Name || ReadUInt32(response, 5) != 1 || response.Length < 13)
        {
            throw new SshException("Invalid SFTP symbolic link target.");
        }

        var length = ReadUInt32(response, 9);
        if (length == 0 || length > response.Length - 13)
        {
            throw new SshException("Invalid SFTP symbolic link target length.");
        }

        return encoding.GetString(response, 13, (int)length);
    }

    public void Dispose()
    {
        channel.Dispose();
        lock (receiveLock)
        {
            received.Dispose();
        }
    }

    private byte[] Exchange(byte[] packet, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (receiveLock)
        {
            received.SetLength(0);
            pending = completion;
        }

        try
        {
            send(packet);
            return completion.Task.WaitAsync(timeout, cancellationToken).GetAwaiter().GetResult();
        }
        finally
        {
            lock (receiveLock)
            {
                pending = null;
            }
        }
    }

    private void Subscribe(EventInfo channelEvent, EventHandler handler) =>
        channelEvent.AddEventHandler(channel, handler.Method.CreateDelegate(channelEvent.EventHandlerType!, this));

    private void OnData(object? sender, EventArgs args)
    {
        lock (receiveLock)
        {
            if (pending is null || pending.Task.IsCompleted)
            {
                return;
            }

            var data = (ArraySegment<byte>)channelData.GetValue(args)!;
            if (received.Length + data.Count > MaxPacketLength + 4)
            {
                pending.TrySetException(new SshException("The SFTP symbolic link response is too large."));
                return;
            }

            received.Write(data.AsSpan());
            if (received.Length < 4)
            {
                return;
            }

            var buffer = received.GetBuffer();
            var length = ReadUInt32(buffer, 0);
            if (length == 0 || length > MaxPacketLength || received.Length > length + 4)
            {
                pending.TrySetException(new SshException("Invalid SFTP symbolic link packet length."));
            }
            else if (received.Length == length + 4)
            {
                pending.TrySetResult(buffer.AsSpan(4, (int)length).ToArray());
            }
        }
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        lock (receiveLock)
        {
            pending?.TrySetException(new SshConnectionException("The SFTP symbolic link channel closed."));
        }
    }

    private static uint ReadUInt32(byte[] buffer, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(offset));
}
