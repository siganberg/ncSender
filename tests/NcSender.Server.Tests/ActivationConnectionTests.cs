using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NcSender.Server.Accessories;

namespace NcSender.Server.Tests;

public class ActivationConnectionTests
{
    [Fact]
    public async Task NotYetValidCertificate_TellsUserToCheckTheClock()
    {
        using var key = RSA.Create(2048);
        var csr = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var created = csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(8), DateTimeOffset.UtcNow.AddDays(30));
        using var cert = X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx, "test"), "test", X509KeyStorageFlags.Exportable);

        var (url, server) = Listen(async stream =>
        {
            using var ssl = new SslStream(stream);
            await ssl.AuthenticateAsServerAsync(cert);
            await ssl.ReadAsync(new byte[1]);
        });

        using var http = new HttpClient();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ActivationConnection.PostAsync(http, url, new StringContent("{}")));
        Assert.Equal(ActivationConnection.CheckClockMessage, ex.Message);
        await server;
    }

    [Fact]
    public async Task ConnectionDroppedDuringHandshake_IsANetworkFailure()
    {
        var (url, server) = Listen(_ => Task.CompletedTask);

        using var http = new HttpClient();
        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => ActivationConnection.PostAsync(http, url, new StringContent("{}")));
        Assert.False(ActivationConnection.IsCertificateError(ex));
        await server;
    }

    private static (string Url, Task Server) Listen(Func<NetworkStream, Task> handle)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                await handle(client.GetStream());
            }
            catch { /* the client rejecting the connection is the point */ }
            finally { listener.Stop(); }
        });
        return ($"https://localhost:{port}/", server);
    }
}
