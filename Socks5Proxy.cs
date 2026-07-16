namespace ProxyNet;

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

internal static class Socks5Proxy {
  private const byte Version = 0x05;
  private const byte NoAuthentication = 0x00;

  public static async Task ConnectAsync(
      Stream stream,
      string targetHost,
      int targetPort,
      CancellationToken cancellationToken) {
    await stream.WriteAsync(
        new byte[] { Version, 0x01, NoAuthentication },
        cancellationToken);

    var methodResponse = new byte[2];
    await stream.ReadExactlyAsync(methodResponse, cancellationToken);

    if (methodResponse[0] != Version) {
      throw new IOException($"Invalid SOCKS version in method response: {methodResponse[0]}.");
    }

    if (methodResponse[1] != NoAuthentication) {
      var method = methodResponse[1] == 0xff
          ? "no acceptable authentication method"
          : $"unsupported authentication method 0x{methodResponse[1]:x2}";
      throw new IOException($"SOCKS5 proxy rejected the connection: {method}.");
    }

    var connectRequest = CreateConnectRequest(targetHost, targetPort);
    await stream.WriteAsync(connectRequest, cancellationToken);

    var connectResponse = new byte[4];
    await stream.ReadExactlyAsync(connectResponse, cancellationToken);

    if (connectResponse[0] != Version) {
      throw new IOException($"Invalid SOCKS version in CONNECT response: {connectResponse[0]}.");
    }

    if (connectResponse[1] != 0x00) {
      throw new IOException(
          $"SOCKS5 proxy CONNECT failed: {GetReplyDescription(connectResponse[1])} " +
          $"(0x{connectResponse[1]:x2}).");
    }

    if (connectResponse[2] != 0x00) {
      throw new IOException("Invalid reserved byte in SOCKS5 CONNECT response.");
    }

    await ReadBoundAddressAsync(stream, connectResponse[3], cancellationToken);
  }

  private static byte[] CreateConnectRequest(string targetHost, int targetPort) {
    byte addressType;
    byte[] address;
    var hasDomainLength = false;

    if (IPAddress.TryParse(targetHost, out var ipAddress)) {
      addressType = ipAddress.AddressFamily switch {
        AddressFamily.InterNetwork => 0x01,
        AddressFamily.InterNetworkV6 => 0x04,
        _ => throw new ArgumentException(
            $"Unsupported target address family: {ipAddress.AddressFamily}.",
            nameof(targetHost)),
      };
      address = ipAddress.GetAddressBytes();
    } else {
      string asciiHost;
      try {
        asciiHost = new IdnMapping().GetAscii(targetHost);
      } catch (ArgumentException exception) {
        throw new ArgumentException("Target host is not a valid DNS name.", nameof(targetHost), exception);
      }

      address = Encoding.ASCII.GetBytes(asciiHost);
      if (address.Length is 0 or > byte.MaxValue) {
        throw new ArgumentException(
            "SOCKS5 target host must contain between 1 and 255 ASCII bytes.",
            nameof(targetHost));
      }

      addressType = 0x03;
      hasDomainLength = true;
    }

    var addressOffset = hasDomainLength ? 5 : 4;
    var request = new byte[addressOffset + address.Length + sizeof(ushort)];
    request[0] = Version;
    request[1] = 0x01;
    request[2] = 0x00;
    request[3] = addressType;

    if (hasDomainLength) {
      request[4] = checked((byte)address.Length);
    }

    address.CopyTo(request, addressOffset);
    BinaryPrimitives.WriteUInt16BigEndian(
        request.AsSpan(addressOffset + address.Length),
        checked((ushort)targetPort));
    return request;
  }

  private static async Task ReadBoundAddressAsync(
      Stream stream,
      byte addressType,
      CancellationToken cancellationToken) {
    var addressLength = addressType switch {
      0x01 => 4,
      0x04 => 16,
      0x03 => await ReadDomainLengthAsync(stream, cancellationToken),
      _ => throw new IOException($"Unsupported SOCKS5 bound address type: 0x{addressType:x2}."),
    };

    var addressAndPort = new byte[addressLength + sizeof(ushort)];
    await stream.ReadExactlyAsync(addressAndPort, cancellationToken);
  }

  private static async Task<int> ReadDomainLengthAsync(
      Stream stream,
      CancellationToken cancellationToken) {
    var length = new byte[1];
    await stream.ReadExactlyAsync(length, cancellationToken);
    return length[0];
  }

  private static string GetReplyDescription(byte reply) {
    return reply switch {
      0x01 => "general failure",
      0x02 => "connection not allowed by ruleset",
      0x03 => "network unreachable",
      0x04 => "host unreachable",
      0x05 => "connection refused",
      0x06 => "TTL expired",
      0x07 => "command not supported",
      0x08 => "address type not supported",
      _ => "unknown error",
    };
  }
}
