using System.Net;
using Fcg.Users.Api.Presentation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fcg.Users.UnitTests;

/// <summary>
/// Exercita o ForwardedHeadersMiddleware REAL com a nossa configuração: a pergunta é "qual IP o rate limiting vai
/// enxergar?", e não "a opção X foi setada?".
/// </summary>
public sealed class ForwardedHeadersTests
{
    private const string KongPodIp = "10.244.0.17";
    private static readonly ForwardedHeadersSettings ClusterNetwork = new() { KnownNetworks = ["10.0.0.0/8"] };

    [Fact]
    public async Task RequisicaoVindaDoGateway_UsaIpRealDoCliente()
    {
        var ip = await RemoteIpAfterMiddlewareAsync(ClusterNetwork, KongPodIp, "203.0.113.7");

        Assert.Equal(IPAddress.Parse("203.0.113.7"), ip);
    }

    [Fact]
    public async Task ClienteForjandoXForwardedFor_NaoEscapaDoLimite()
    {
        // O cliente mandou "X-Forwarded-For: 1.2.3.4" e o Kong ACRESCENTOU o IP real no fim.
        var ip = await RemoteIpAfterMiddlewareAsync(ClusterNetwork, KongPodIp, "1.2.3.4, 203.0.113.7");

        Assert.Equal(IPAddress.Parse("203.0.113.7"), ip);
    }

    [Fact]
    public async Task ConexaoDeRedeNaoConfiavel_IgnoraOCabecalho()
    {
        var ip = await RemoteIpAfterMiddlewareAsync(ClusterNetwork, "198.51.100.20", "203.0.113.7");

        Assert.Equal(IPAddress.Parse("198.51.100.20"), ip);
    }

    [Fact]
    public async Task SemRedesConfiguradas_NaoConfiaNoPodDoGateway()
    {
        var ip = await RemoteIpAfterMiddlewareAsync(new ForwardedHeadersSettings(), KongPodIp, "203.0.113.7");

        Assert.Equal(IPAddress.Parse(KongPodIp), ip);
    }

    [Fact]
    public void CidrInvalido_FalhaNaPartida()
    {
        var settings = new ForwardedHeadersSettings { KnownNetworks = ["10.0.0.0/99"] };

        Assert.Throws<InvalidOperationException>(() =>
            GatewayForwardedHeadersExtensions.Configure(new ForwardedHeadersOptions(), settings));
    }

    private static async Task<IPAddress?> RemoteIpAfterMiddlewareAsync(
        ForwardedHeadersSettings settings, string connectionIp, string xForwardedFor)
    {
        var options = new ForwardedHeadersOptions();
        GatewayForwardedHeadersExtensions.Configure(options, settings);

        IPAddress? seen = null;
        var middleware = new ForwardedHeadersMiddleware(
            context => { seen = context.Connection.RemoteIpAddress; return Task.CompletedTask; },
            NullLoggerFactory.Instance,
            Options.Create(options));

        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(connectionIp);
        http.Request.Headers["X-Forwarded-For"] = xForwardedFor;

        await middleware.Invoke(http);
        return seen;
    }
}
